using System.Data;
using System.Globalization;
using Api.Extentions;
using Application;
using Domain.Aggregates.Identity;
using Infrastructure;
using Infrastructure.Persistance;
using Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Common.Startup;

internal static class ProvisioningCommands
{
    private const string Migrate = "--migrate";
    private const string Bootstrap = "--bootstrap";
    private const string BootstrapAdmin = "--bootstrap-admin";

    public static bool IsCommand(string[] args) =>
        args.FirstOrDefault() is Migrate or Bootstrap or BootstrapAdmin;

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Use one provisioning command without additional arguments. Supply configuration through the environment or Development User Secrets.");
            return 1;
        }

        var command = args[0];
        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();

            var identity = StartupSettings.ReadProvisioning(builder.Configuration, command != Migrate);
            var admin = command == BootstrapAdmin ? ReadAdmin(builder.Configuration) : null;
            builder.Services.AddInfrastructurePersistence(builder.Configuration.GetConnectionString("SqlServer"));
            builder.Services.AddApiCurrentUser();
            builder.Services.AddApplicationDomainEvents();
            if (identity is not null)
            {
                var (permissionCache, permissionRedis) = StartupSettings.ReadPermissionCache(builder.Configuration, redis: null);
                builder.Services.AddInfrastructurePermissionCache(permissionCache, permissionRedis, builder.Environment);
                builder.Services.AddInfrastructureIdentity(identity);
                builder.Services.AddInfrastructureSeeding();
            }

            await using var app = builder.Build();
            await using var scope = app.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var context = services.GetRequiredService<ApplicationDbContext>();
            var database = context.Database;

            if (command == Migrate)
            {
                await database.MigrateAsync();
                Console.WriteLine("Database migrations are up to date.");
                return 0;
            }

            if ((await database.GetPendingMigrationsAsync()).Any())
                throw new DataInitializationException("Apply database migrations with --migrate before running bootstrap.");

            await context.ExecuteInTransactionAsync(async () =>
            {
                await services.GetRequiredService<RoleDataInitializer>().InitializeDataAsync();
                if (admin is { } input)
                    await services.GetRequiredService<UserDataInitializer>().InitializeDataAsync(input.User, input.Password);
                return true;
            }, success => success, CancellationToken.None, IsolationLevel.Serializable);

            Console.WriteLine(admin is null ? "Required roles are present." : "Required roles and the requested admin are present.");
            return 0;
        }
        catch (OptionsValidationException exception)
        {
            foreach (var failure in exception.Failures)
                Console.Error.WriteLine(failure);
        }
        catch (DataInitializationException exception)
        {
            Console.Error.WriteLine(exception.Message);
        }
        catch (Exception exception)
        {
            // Database and configuration exceptions can contain supplied values.
            Console.Error.WriteLine($"Provisioning failed ({exception.GetType().Name}). Check the database target, connectivity and permissions.");
        }

        return 1;
    }

    private static (User User, string Password)? ReadAdmin(IConfiguration configuration)
    {
        var section = configuration.GetSection("BootstrapAdmin");
        var fields = new[] { "Username", "Password", "Email", "PhoneNumber", "Gender", "FirstName", "LastName", "BirthDate" };
        var missing = fields.Where(field => string.IsNullOrWhiteSpace(section[field])).ToArray();
        if (missing.Length != 0)
            throw new DataInitializationException("Missing required settings: " +
                string.Join(", ", missing.Select(field => $"BootstrapAdmin:{field}")) + ".");

        if (!int.TryParse(section["Gender"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gender) ||
            gender is not (0 or 1))
            throw new DataInitializationException("BootstrapAdmin:Gender must be 0 or 1.");
        if (!DateTime.TryParseExact(section["BirthDate"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var birthDate))
            throw new DataInitializationException("BootstrapAdmin:BirthDate must use the yyyy-MM-dd format.");

        var password = section["Password"]!;
        var candidate = UserDataInitializer.CreateCandidate(section["Username"], password, section["Email"],
            section["PhoneNumber"], gender, section["FirstName"], section["LastName"], birthDate);
        return (candidate, password);
    }
}

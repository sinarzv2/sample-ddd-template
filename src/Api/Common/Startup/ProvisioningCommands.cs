using System.Data;
using System.Globalization;
using System.Text;
using Api.Extensions;
using Application;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Infrastructure;
using Infrastructure.Configuration;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Outbox;
using Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Common.Startup;

internal static class ProvisioningCommands
{
    private const string Migrate = "--migrate";
    private const string Bootstrap = "--bootstrap";
    private const string BootstrapAdmin = "--bootstrap-admin";
    private const string ReplayOutbox = "--replay-outbox";

    public static bool IsCommand(string[] args) =>
        args.FirstOrDefault() is Migrate or Bootstrap or BootstrapAdmin or ReplayOutbox;

    public static async Task<int> RunAsync(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var command = args[0];
        var replay = command == ReplayOutbox;
        var messageId = Guid.Empty;
        if (replay ? args.Length != 2 || !Guid.TryParse(args[1], out messageId) || messageId == Guid.Empty
                   : args.Length != 1)
        {
            Console.Error.WriteLine(replay ? Diagnostics.OutboxReplayArgumentsInvalid : Diagnostics.ProvisioningArgumentsInvalid);
            return 1;
        }

        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();

            IdentitySettings? identity;
            (User User, string Password)? admin;
            (PermissionCacheSettings Cache, RedisSettings? Redis)? permission = null;
            try
            {
                identity = StartupSettings.ReadProvisioning(builder.Configuration, command is Bootstrap or BootstrapAdmin);
                admin = command == BootstrapAdmin ? ReadAdmin(builder.Configuration) : null;
                if (identity is not null)
                    permission = StartupSettings.ReadPermissionCache(builder.Configuration, redis: null);
            }
            catch (OptionsValidationException exception)
            {
                foreach (var failure in exception.Failures)
                    Console.Error.WriteLine(failure);
                return 1;
            }

            builder.Services.AddInfrastructurePersistence(builder.Configuration.GetConnectionString("SqlServer"));
            builder.Services.AddApiCurrentUser();
            builder.Services.AddApplicationDomainEvents();
            if (identity is not null)
            {
                var (permissionCache, permissionRedis) = permission!.Value;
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
            {
                Console.Error.WriteLine(Diagnostics.ProvisioningMigrationsRequired);
                return 1;
            }

            if (replay)
            {
                var queued = await services.GetRequiredService<IOutboxReplay>()
                    .ReplayAsync(messageId, app.Lifetime.ApplicationStopping);
                if (queued)
                {
                    Console.WriteLine(Diagnostics.OutboxReplayQueued);
                    return 0;
                }

                Console.Error.WriteLine(Diagnostics.OutboxReplayUnavailable);
                return 1;
            }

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
        catch (DataInitializationException exception) when (exception.OperatorMessage is { } message)
        {
            Console.Error.WriteLine(message);
        }
        catch (Exception)
        {
            // Database and configuration exceptions can contain supplied values.
            Console.Error.WriteLine(Diagnostics.ProvisioningFailed);
        }

        return 1;
    }

    private static (User User, string Password)? ReadAdmin(IConfiguration configuration)
    {
        var section = configuration.GetSection("BootstrapAdmin");
        var fields = new[] { "Username", "Password", "Email", "PhoneNumber", "Gender", "FirstName", "LastName", "BirthDate" };
        var missing = fields.Where(field => string.IsNullOrWhiteSpace(section[field])).ToArray();
        if (missing.Length != 0)
            throw StartupSettings.InvalidSettings([string.Format(CultureInfo.CurrentCulture,
                Diagnostics.BootstrapSettingsRequired, string.Join(", ", missing.Select(field => $"BootstrapAdmin:{field}")))]);

        if (!int.TryParse(section["Gender"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gender) ||
            gender is not (0 or 1))
            throw StartupSettings.InvalidSettings([Diagnostics.BootstrapGenderInvalid]);
        if (!DateTime.TryParseExact(section["BirthDate"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var birthDate))
            throw StartupSettings.InvalidSettings([Diagnostics.BootstrapBirthDateInvalid]);

        var password = section["Password"]!;
        var candidate = UserDataInitializer.CreateCandidate(section["Username"], password, section["Email"],
            section["PhoneNumber"], gender, section["FirstName"], section["LastName"], birthDate);
        return (candidate, password);
    }
}

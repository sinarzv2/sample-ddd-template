using Api.Common.Authentication;
using Api.Common.Middlewares;
using Api.Common.Startup;
using Api.Extensions;
using Api.Filters;
using Application;
using Autofac.Extensions.DependencyInjection;
using Infrastructure.Configuration;
using Infrastructure;

if (ProvisioningCommands.IsCommand(args))
    return await ProvisioningCommands.RunAsync(args);

var builder = WebApplication.CreateBuilder(args);
var siteSettings = StartupSettings.Read(builder.Configuration);

builder.Host.UseCustomSerilog();

builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());

builder.Services.Configure<SiteSettings>(options =>
{
    options.JwtSettings = siteSettings.JwtSettings;
    options.IdentitySettings = siteSettings.IdentitySettings;
    options.RedisSettings = siteSettings.RedisSettings;
    options.LoginUrl = siteSettings.LoginUrl;
    options.UseTokenClaim = siteSettings.UseTokenClaim;
});

builder.Services.AddApplication();
builder.Services.AddApiCurrentUser();
builder.Services.AddInfrastructurePersistence(builder.Configuration.GetConnectionString("SqlServer"));
builder.Services.AddInfrastructureIdentity(siteSettings.IdentitySettings);
builder.Services.AddInfrastructureDistributedCache(siteSettings.RedisSettings);
var (permissionCache, permissionRedis) = StartupSettings.ReadPermissionCache(builder.Configuration, siteSettings.RedisSettings);
builder.Services.AddInfrastructurePermissionCache(permissionCache, permissionRedis, builder.Environment);

builder.Services.AddSingleton(new PermissionAuthorizationOptions(siteSettings.UseTokenClaim));
builder.Services.AddScoped<PermissionAuthorizationFilter>();
builder.Services.AddControllers(options => options.Filters.AddService<PermissionAuthorizationFilter>());

builder.Services.AddEndpointsApiExplorer();

builder.Services.AddJwtAuthentication(siteSettings.JwtSettings);

builder.Services.AddSwagger(siteSettings);

builder.Services.AddApiVersioning();

var app = builder.Build();

app.UseCustomExceptionHandler();

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthentication();

app.UseAuthorization();

app.UseSwaggerAndUi();

app.MapControllers();

await app.RunAsync();
return 0;

public partial class Program { }

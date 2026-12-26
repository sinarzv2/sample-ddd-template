using Api.Common.Middlewares;
using Api.Common.Startup;
using Api.Extentions;
using Application.AccountApplication.Validators;
using Autofac.Extensions.DependencyInjection;
using Common.Models;
using FluentValidation;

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

builder.Services.AddDbContext(builder.Configuration);

builder.Services.AddCustomIdentity(siteSettings.IdentitySettings);

builder.Services.AddControllers();

builder.Services.AddEndpointsApiExplorer();

builder.Services.AddJwtAuthentication(siteSettings.JwtSettings);

builder.Services.AddSwagger(siteSettings);

builder.Services.AddApiVersioning();

builder.Services.AddMapster();

builder.Services.AddScrutor();

builder.Services.AddDistributedCache(siteSettings.RedisSettings);
builder.Services.AddPermissionCaching(builder.Configuration, builder.Environment, siteSettings.RedisSettings);

builder.Services.AddCustomMediateR();

builder.Services.AddValidatorsFromAssembly(typeof(RegisterUserValidator).Assembly);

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

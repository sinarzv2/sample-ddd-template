using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;

namespace Api.IntegrationTests;

public sealed class TestingApiFactory : WebApplicationFactory<Program>
{
    private readonly string _environment;
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["ConnectionStrings:SqlServer"] = "Server=127.0.0.1,1;Database=UnreachableIntegrationTest;Integrated Security=true;Connect Timeout=1",
        ["SiteSettings:IdentitySettings:PasswordRequiredLength"] = "8",
        ["SiteSettings:JwtSettings:SecretKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        ["SiteSettings:JwtSettings:EncryptKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)),
        ["SiteSettings:JwtSettings:Issuer"] = "integration-tests",
        ["SiteSettings:JwtSettings:Audience"] = "integration-tests",
        ["SiteSettings:JwtSettings:ExpirationMinutes"] = "60",
        ["SiteSettings:RedisSettings:IsEnabled"] = "false",
        ["SiteSettings:UseTokenClaim"] = "true",
        ["SiteSettings:LoginUrl"] = "/api/v1/Account/Login"
    };

    public TestingApiFactory() : this("Testing") { }

    internal TestingApiFactory(string environment, IReadOnlyDictionary<string, string?>? overrides = null)
    {
        _environment = environment;
        if (overrides is not null)
            foreach (var setting in overrides)
                _settings[setting.Key] = setting.Value;
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // The minimal-host entry point reads SiteSettings before building the host.
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(_settings));
        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.Sources.Clear();
            configuration.AddInMemoryCollection(_settings);
        });
    }
}

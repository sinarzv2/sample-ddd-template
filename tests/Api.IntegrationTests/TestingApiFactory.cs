using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Api.IntegrationTests;

public sealed class TestingApiFactory : WebApplicationFactory<Program>
{
    private static readonly Dictionary<string, string?> Settings = new()
    {
        ["ConnectionStrings:SqlServer"] = "",
        ["SiteSettings:IdentitySettings:PasswordRequiredLength"] = "8",
        ["SiteSettings:JwtSettings:SecretKey"] = "integration-test-only-signing-key",
        ["SiteSettings:JwtSettings:EncryptKey"] = "integration-test-only-encryptkey",
        ["SiteSettings:JwtSettings:Issuer"] = "integration-tests",
        ["SiteSettings:JwtSettings:Audience"] = "integration-tests",
        ["SiteSettings:RedisSettings:IsEnabled"] = "false",
        ["SiteSettings:UseTokenClaim"] = "true",
        ["SiteSettings:LoginUrl"] = "/api/v1/Account/Login"
    };

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // The minimal-host entry point reads SiteSettings before building the host.
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(Settings));
        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.Sources.Clear();
            configuration.AddInMemoryCollection(Settings);
        });
    }
}

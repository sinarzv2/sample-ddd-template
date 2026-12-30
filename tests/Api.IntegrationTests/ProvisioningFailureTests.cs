using System.Diagnostics;
using System.Text;
using Common.Resources.Messages;
using Xunit;

namespace Api.IntegrationTests;

public sealed class ProvisioningFailureTests
{
    private const string Connection =
        "Server=127.0.0.1,1;Database=DisposableProvisioning;User ID=sa;Password=private-provisioning-value;Connect Timeout=1;ConnectRetryCount=0";

    [Fact]
    public async Task Extra_arguments_are_rejected_without_echoing_them()
    {
        await AssertFailure(["--migrate", "private-argument"], Diagnostics.ProvisioningArgumentsInvalid);
    }

    [Fact]
    public Task Invalid_replay_id_is_rejected_without_echoing_it() =>
        AssertFailure(["--replay-outbox", "private-argument"], Diagnostics.OutboxReplayArgumentsInvalid);

    [Fact]
    public async Task Invalid_sql_options_report_the_key_without_the_value()
    {
        await AssertFailure(["--migrate"],
            string.Format(Diagnostics.SqlServerConfigurationInvalid, "ConnectionStrings:SqlServer"),
            new Dictionary<string, string> { ["ConnectionStrings__SqlServer"] = "private-malformed-option" });
    }

    [Fact]
    public async Task Missing_admin_fields_are_reported_by_configuration_key()
    {
        await AssertFailure(["--bootstrap-admin"],
            string.Format(Diagnostics.BootstrapSettingsRequired,
                "BootstrapAdmin:Username, BootstrapAdmin:Password, BootstrapAdmin:Email, BootstrapAdmin:PhoneNumber, " +
                "BootstrapAdmin:Gender, BootstrapAdmin:FirstName, BootstrapAdmin:LastName, BootstrapAdmin:BirthDate"));
    }

    [Fact]
    public async Task Rejected_admin_password_reports_the_policy_without_the_password()
    {
        await AssertFailure(["--bootstrap-admin"], Diagnostics.BootstrapPasswordInvalid, new Dictionary<string, string>
        {
            ["BootstrapAdmin__Username"] = "sample-admin",
            ["BootstrapAdmin__Password"] = "private",
            ["BootstrapAdmin__Email"] = "sample-admin@example.test",
            ["BootstrapAdmin__PhoneNumber"] = "09120000000",
            ["BootstrapAdmin__Gender"] = "1",
            ["BootstrapAdmin__FirstName"] = "Sample",
            ["BootstrapAdmin__LastName"] = "Admin",
            ["BootstrapAdmin__BirthDate"] = "1995-01-02"
        });
    }

    [Fact]
    public async Task Sql_failure_reports_only_the_provisioning_fallback()
    {
        await AssertFailure(["--migrate"], Diagnostics.ProvisioningFailed);
    }

    private static async Task AssertFailure(string[] args, string expected,
        IReadOnlyDictionary<string, string>? settings = null)
    {
        var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            ArgumentList = { typeof(Program).Assembly.Location }
        };
        foreach (var argument in args)
            startInfo.ArgumentList.Add(argument);

        foreach (var field in new[] { "Username", "Password", "Email", "PhoneNumber", "Gender", "FirstName", "LastName", "BirthDate" })
            startInfo.Environment[$"BootstrapAdmin__{field}"] = "";
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        startInfo.Environment["ConnectionStrings__SqlServer"] = Connection;
        startInfo.Environment["SiteSettings__IdentitySettings__PasswordRequiredLength"] = "8";
        if (settings is not null)
            foreach (var (key, value) in settings)
                startInfo.Environment[key] = value;

        using var process = Process.Start(startInfo)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }

        Assert.Equal(1, process.ExitCode);
        Assert.Empty(await stdout);
        Assert.Equal(expected + Environment.NewLine, await stderr);
    }
}

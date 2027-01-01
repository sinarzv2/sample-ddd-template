using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Api.EndToEndTests;

internal sealed class PublishedApi : IAsyncDisposable
{
    private const string Listening = "Now listening on: ";
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _diagnostics;
    private readonly TaskCompletionSource<Uri> _address = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public PublishedApi(string assembly, IReadOnlyDictionary<string, string> settings,
        ConcurrentQueue<string> diagnostics, string? command = null)
    {
        _diagnostics = diagnostics;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(assembly)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        string[] systemVariables = ["PATH", "SystemRoot", "WINDIR", "TEMP", "TMP", "TMPDIR", "HOME",
            "USERPROFILE", "DOTNET_ROOT", "LD_LIBRARY_PATH"];
        foreach (var key in start.Environment.Keys.Except(systemVariables, StringComparer.OrdinalIgnoreCase).ToArray())
            start.Environment.Remove(key);
        foreach (var setting in settings)
            start.Environment[setting.Key] = setting.Value;
        start.Environment["DOTNET_ENVIRONMENT"] = "Production";
        start.ArgumentList.Add(assembly);
        if (command is null)
        {
            start.ArgumentList.Add("--urls");
            start.ArgumentList.Add("http://127.0.0.1:0");
        }
        else
        {
            start.ArgumentList.Add(command);
        }

        _process = new Process { StartInfo = start, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, args) => Observe(args.Data, command is null);
        _process.ErrorDataReceived += (_, args) => Observe(args.Data, readAddress: false);
        if (command is null)
            _process.Exited += (_, _) => _address.TrySetException(new ProbeFailure("API exited before binding"));
        var started = false;
        try
        {
            started = _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }
        catch
        {
            if (started && !_process.HasExited)
                _process.Kill(entireProcessTree: true);
            _process.Dispose();
            throw;
        }
    }

    public async Task<Uri> WaitForHttp(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        var address = await _address.Task.WaitAsync(deadline.Token);
        using var client = CreateClient(address);
        while (!_process.HasExited)
        {
            try
            {
                using var response = await client.GetAsync("/api/weatherforecast", deadline.Token);
                if (response.StatusCode == HttpStatusCode.BadRequest)
                    return address;
            }
            catch (HttpRequestException exception) when (exception.InnerException is SocketException)
            {
                // Kestrel has announced its port. Retry a transient connection failure within the deadline.
            }
            await Task.Delay(200, deadline.Token);
        }
        throw new ProbeFailure("API exited before HTTP readiness");
    }

    public async Task WaitForCommand(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        await _process.WaitForExitAsync(deadline.Token);
        ProbeFailure.Check(_process.ExitCode == 0, "Provisioning command failed");
    }

    public static HttpClient CreateClient(Uri address) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    })
    {
        BaseAddress = address,
        Timeout = TimeSpan.FromSeconds(15)
    };

    private void Observe(string? line, bool readAddress)
    {
        // Raw application output can contain request or configuration details.
        // Record only stable categories and extract the assigned loopback address.
        if (line is null)
            return;
        var index = line.IndexOf(Listening, StringComparison.Ordinal);
        if (readAddress && index >= 0 &&
            Uri.TryCreate(line[(index + Listening.Length)..].Trim(), UriKind.Absolute, out var uri) &&
            uri.Scheme == "http" && uri.Host == "127.0.0.1" && uri.Port > 0)
        {
            _address.TrySetResult(uri);
        }
        if (line.Contains("[ERR]", StringComparison.Ordinal) || line.StartsWith("Unhandled exception.", StringComparison.Ordinal))
            Interlocked.Increment(ref _errorLines);
        else if (line.Contains("[WRN]", StringComparison.Ordinal))
            Interlocked.Increment(ref _warningLines);
    }

    private int _errorLines;
    private int _warningLines;

    public async ValueTask DisposeAsync()
    {
        try
        {
            var running = !_process.HasExited;
            if (running)
            {
                try { _process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (_process.HasExited) { }
            }

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await _process.WaitForExitAsync(deadline.Token);
            _diagnostics.Enqueue($"Child exit={_process.ExitCode}, stopped={running}, warnings={_warningLines}, errors={_errorLines}.");
        }
        finally
        {
            _process.Dispose();
        }
    }
}

internal sealed class ProbeFailure(string message) : Exception(message)
{
    public static void Check(bool condition, string message)
    {
        if (!condition)
            throw new ProbeFailure(message);
    }
}

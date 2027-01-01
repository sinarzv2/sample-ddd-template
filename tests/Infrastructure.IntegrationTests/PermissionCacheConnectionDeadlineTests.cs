using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Application.Abstractions;
using Infrastructure.Permissions;
using Microsoft.Extensions.Logging;
using Moq;
using StackExchange.Redis;
using Xunit;

namespace Infrastructure.IntegrationTests;

public sealed class PermissionCacheConnectionDeadlineTests(ITestOutputHelper output)
{
    [Fact]
    public Task An_unresponsive_connection_returns_null_at_the_cache_deadline() =>
        CheckStalledConnection(deadlineMs: 600, cancelCaller: false);

    [Fact]
    public Task Caller_cancellation_interrupts_an_in_flight_connection() =>
        CheckStalledConnection(deadlineMs: 5_000, cancelCaller: true);

    private async Task CheckStalledConnection(int deadlineMs, bool cancelCaller)
    {
        var testToken = TestContext.Current.CancellationToken;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var options = new ConfigurationOptions
        {
            EndPoints = { listener.LocalEndpoint },
            ConnectRetry = 0,
            ConnectTimeout = 4_000,
            AbortOnConnectFail = false
        };
        var log = new Mock<ILogger<RedisPermissionCache>>();
        await using var cache = new RedisPermissionCache(options, "deadline", "Api", "Testing",
            TimeSpan.FromMilliseconds(deadlineMs), log.Object);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        handshake.CancelAfter(TimeSpan.FromSeconds(3));
        var started = Stopwatch.StartNew();
        double? acceptedMs = null, canceledMs = null, completedMs = null;
        var refillAttempts = 0;
        var accepting = Accept();
        var pending = Read();
        int redisWarnings;
        try
        {
            using var connection = await accepting.ConfigureAwait(false);
            if (cancelCaller)
            {
                // Wait for Redis to start the handshake and hold the socket open without replying.
                var bytesRead = await connection.GetStream().ReadAsync(new byte[1], handshake.Token).ConfigureAwait(false);
                Assert.Equal(1, bytesRead);
                Assert.False(pending.IsCompleted, "The cache read must be in flight when the caller cancels.");
                canceledMs = started.Elapsed.TotalMilliseconds;
                await caller.CancelAsync();
                var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
                Assert.Equal(caller.Token, error.CancellationToken);
            }
            else
            {
                Assert.Null(await pending);
                Assert.InRange(completedMs!.Value, 500, 1800);
            }
        }
        finally
        {
            redisWarnings = log.Invocations.Count(call => call.Method.Name == nameof(ILogger.Log) &&
                call.Arguments[0] is LogLevel.Warning);
            output.WriteLine($"Elapsed ms (deadline {deadlineMs}): accept={acceptedMs:F1}, cancel={canceledMs:F1}, " +
                $"complete={completedMs:F1}. Status={pending.Status}, Redis warnings={redisWarnings}.");
        }

        Assert.Equal(0, redisWarnings);
        Assert.Equal(0, Volatile.Read(ref refillAttempts));

        async Task<TcpClient> Accept()
        {
            var connection = await listener.AcceptTcpClientAsync(handshake.Token).ConfigureAwait(false);
            acceptedMs = started.Elapsed.TotalMilliseconds;
            return connection;
        }

        async Task<PermissionSnapshot?> Read()
        {
            try
            {
                return await cache.GetAsync(Guid.NewGuid(), "permission",
                    _ =>
                    {
                        Interlocked.Increment(ref refillAttempts);
                        throw new InvalidOperationException("A stalled connection must not start a refill.");
                    }, caller.Token).ConfigureAwait(false);
            }
            finally
            {
                completedMs = started.Elapsed.TotalMilliseconds;
            }
        }
    }
}

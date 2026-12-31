using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Infrastructure.Permissions;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace Api.IntegrationTests;

public sealed class PermissionCacheConnectionDeadlineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_unresponsive_connection_honors_the_deadline_and_caller_cancellation(bool cancel)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        // Accept the connection without replying to the Redis handshake.
        var accept = listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        var options = new ConfigurationOptions
        {
            EndPoints = { listener.LocalEndpoint },
            ConnectRetry = 0,
            ConnectTimeout = 4_000,
            AbortOnConnectFail = false
        };
        await using var cache = new RedisPermissionCache(options, "deadline", "Api", "Testing",
            TimeSpan.FromMilliseconds(600), NullLogger<RedisPermissionCache>.Instance);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var started = Stopwatch.StartNew();
        var pending = cache.GetAsync(Guid.NewGuid(), "permission",
            _ => throw new InvalidOperationException("A stalled connection must not start a refill."), caller.Token);
        using var connection = await accept.AsTask().WaitAsync(TimeSpan.FromSeconds(3), caller.Token);
        if (cancel)
        {
            await caller.CancelAsync();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.Equal(caller.Token, error.CancellationToken);
        }
        else
        {
            Assert.Null(await pending);
            Assert.InRange(started.Elapsed.TotalMilliseconds, 500, 1800);
        }
    }
}

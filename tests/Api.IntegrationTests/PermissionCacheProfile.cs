using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using Infrastructure.Permissions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Api.IntegrationTests;

public sealed partial class PermissionCacheTests
{
    private async Task ProfileRetryPolicies(string outputPath, CancellationToken token)
    {
        await VerifyDisposableContainer("PERMISSION_TEST_REDIS_CONTAINER");
        const int ttlSeconds = 2;
        int[] caps = [25, 50, 75, 100, 150];
        var db = _redis.GetDatabase();
        var timeouts = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, active) =>
        {
            if (instrument.Meter.Name == RedisPermissionCache.MeterName &&
                instrument.Name == "permission_cache.timeout_fallbacks")
                active.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, count, _, _) => Interlocked.Add(ref timeouts, (int)count));
        listener.Start();

        using var output = new StreamWriter(outputPath) { AutoFlush = true };
        var policies = new List<(int Cap, RedisPermissionCache Cache, HttpClient First, HttpClient Second)>();
        try
        {
            foreach (var cap in caps)
            {
                var minimum = cap == 25 ? 25 : 15;
                var firstHost = CreateHost(ttlSeconds: ttlSeconds, retryDelayMs: cap,
                    minimumRetryDelayMs: minimum, redisAsyncTimeoutMs: 6000);
                var secondHost = CreateHost(ttlSeconds: ttlSeconds, retryDelayMs: cap,
                    minimumRetryDelayMs: minimum, redisAsyncTimeoutMs: 6000);
                var cache = firstHost.Services.GetRequiredService<RedisPermissionCache>();
                var first = CreateClient(firstHost);
                var second = CreateClient(secondHost);
                policies.Add((cap, cache, first, second));
                await Check(first, HttpStatusCode.OK);
                await Check(second, HttpStatusCode.OK);
            }

            for (var round = 0; round < 2 * caps.Length; round++)
            {
                for (var position = 0; position < caps.Length; position++)
                {
                    // Rotate forward, then rotate in reverse so each cap occupies every position twice.
                    var direction = round < caps.Length ? 1 : -1;
                    var index = (round + direction * position + caps.Length) % caps.Length;
                    var (cap, cache, first, second) = policies[index];
                    if (round % 2 != 0)
                        (first, second) = (second, first);

                    await Burst("real-25", 25, cold: true);
                    await Burst("real-100", 100, cold: true);
                    await Burst("warm-100", 100);
                    await Burst("delay-25", 25, cold: true, delayed: true);
                    await Burst("delay-100", 100, cold: true, delayed: true);
                    await Burst("stall-25", 25, cold: true, pauseMs: 2400);
                    await Burst("stall-100", 100, cold: true, pauseMs: 2400);
                    await Burst("cancel-25", 25, cold: true, pauseMs: 450, cancel: true);
                    await Burst("cancel-100", 100, cold: true, pauseMs: 450, cancel: true);

                    async Task Burst(string phase, int count, bool cold = false, bool delayed = false,
                        int pauseMs = 0, bool cancel = false)
                    {
                        if (cold)
                            Assert.True(await cache.InvalidateUsersAfterCommitAsync([_userId]));
                        var redisBefore = await RedisScriptCalls();
                        var sqlBefore = _sql.Snapshot;
                        var timeoutBefore = Volatile.Read(ref timeouts);
                        var gate = delayed ? _gate.HoldNext() : null;
                        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                        if (pauseMs > 0)
                            await db.ExecuteAsync("CLIENT", "PAUSE", pauseMs, "ALL");
                        if (cancel)
                            cancellation.CancelAfter(TimeSpan.FromMilliseconds(100));

                        var requests = new List<Task<(double Ms, bool Canceled)>>(count) { Read(first) };
                        try
                        {
                            if (gate is not null)
                                await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(2), token);
                            for (var request = 1; request < count; request++)
                                requests.Add(Read(request % 2 == 0 ? first : second));
                            if (gate is not null)
                                await Task.Delay(250, token);
                        }
                        finally
                        {
                            gate?.Resume.TrySetResult();
                            await Task.WhenAll(requests);
                        }

                        var observations = await Task.WhenAll(requests);
                        if (pauseMs > 0)
                        {
                            await db.PingAsync();
                            // Let the other Redis connections drain commands queued during the pause.
                            await Task.Delay(100, token);
                        }
                        var eval = await RedisScriptCalls() - redisBefore;
                        var sql = _sql.Snapshot;
                        var canceled = observations.Count(observation => observation.Canceled);
                        Assert.Equal(cancel ? count : 0, canceled);
                        Assert.Equal(0, sql.Other - sqlBefore.Other);

                        await output.WriteLineAsync(JsonSerializer.Serialize(new
                        {
                            round, position, cap, phase, eval, canceled,
                            sql = sql.Permission - sqlBefore.Permission,
                            timeouts = Volatile.Read(ref timeouts) - timeoutBefore,
                            ms = observations.Select(observation => observation.Ms).ToArray()
                        }));

                        async Task<(double, bool)> Read(HttpClient client)
                        {
                            var started = Stopwatch.GetTimestamp();
                            try
                            {
                                using var response = await client.GetAsync(Weather, cancellation.Token);
                                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                                return (Stopwatch.GetElapsedTime(started).TotalMilliseconds, false);
                            }
                            catch (OperationCanceledException) when (cancel && !token.IsCancellationRequested)
                            {
                                return (Stopwatch.GetElapsedTime(started).TotalMilliseconds, true);
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            foreach (var (_, _, first, second) in policies)
            {
                first.Dispose();
                second.Dispose();
            }
        }
    }
}

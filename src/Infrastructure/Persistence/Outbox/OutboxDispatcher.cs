using System.Diagnostics.Metrics;
using Common.Resources.Messages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Persistence.Outbox;

internal sealed class OutboxDispatcher(IServiceScopeFactory scopes, TimeProvider clock, OutboxPolicy policy,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    internal const string MeterName = "Infrastructure.Outbox";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Gauge<long> Backlog = Meter.CreateGauge<long>("outbox.backlog");
    private static readonly Gauge<double> OldestPendingAge = Meter.CreateGauge<double>("outbox.oldest_pending.age", "s");
    private static readonly Gauge<long> BacklogSampleTime = Meter.CreateGauge<long>("outbox.backlog.sample_time", "s");
    private static readonly Counter<long> LostLeases = Meter.CreateCounter<long>("outbox.lost_leases");
    internal static readonly Counter<long> DeadLetters = Meter.CreateCounter<long>("outbox.dead_letters");
    private static readonly Histogram<double> DeliveryDuration = Meter.CreateHistogram<double>("outbox.delivery.duration", "ms");
    private static readonly Histogram<double> DeliveryAge = Meter.CreateHistogram<double>("outbox.delivery.age", "s");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("outbox.delivery.failures");
    private static readonly Counter<long> Retries = Meter.CreateCounter<long>("outbox.delivery.retries");
    private static readonly Counter<long> DispatcherFailures = Meter.CreateCounter<long>("outbox.dispatcher.failures");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LostLeases.Add(0);
        DeadLetters.Add(0);
        var nextPrune = clock.GetUtcNow();
        var nextSample = nextPrune;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (clock.GetUtcNow() >= nextSample)
                {
                    nextSample = clock.GetUtcNow() + policy.BacklogSampleInterval;
                    await using var scope = scopes.CreateAsyncScope();
                    var backlog = await scope.ServiceProvider.GetRequiredService<IOutboxStore>().ReadBacklogAsync(stoppingToken);
                    var sampledAt = clock.GetUtcNow();
                    Backlog.Record(backlog.Count);
                    OldestPendingAge.Record(backlog.OldestCreatedAtUtc is { } oldest
                        ? Math.Max(0, (sampledAt - oldest).TotalSeconds) : 0);
                    BacklogSampleTime.Record(sampledAt.ToUnixTimeSeconds());
                }

                if (clock.GetUtcNow() >= nextPrune)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var deleted = await scope.ServiceProvider.GetRequiredService<IOutboxStore>().PruneAsync(stoppingToken);
                    if (deleted < policy.RetentionBatchSize)
                        nextPrune = clock.GetUtcNow() + policy.RetentionInterval;
                }

                OutboxClaim claim;
                await using (var scope = scopes.CreateAsyncScope())
                    claim = await scope.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(stoppingToken);

                foreach (var message in claim.Messages)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    await DispatchAsync(message, claim.Owner, stoppingToken);
                }

                if (claim.Messages.Length != 0)
                    continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // Provider exceptions may contain configuration or payload data.
                DispatcherFailures.Add(1);
                logger.LogWarning("{Diagnostic}", Diagnostics.OutboxDispatcherFailed);
            }

            await Task.Delay(policy.PollInterval, clock, stoppingToken);
        }
    }

    private async Task DispatchAsync(OutboxMessage message, Guid owner, CancellationToken stoppingToken)
    {
        await using var stateScope = scopes.CreateAsyncScope();
        var store = stateScope.ServiceProvider.GetRequiredService<IOutboxStore>();
        if (!await store.RenewAsync(message.Id, owner, stoppingToken))
        {
            LostLeases.Add(1);
            return;
        }

        stoppingToken.ThrowIfCancellationRequested();
        if (message.AttemptCount > 0)
            Retries.Add(1);

        var started = clock.GetTimestamp();
        OutboxFailureCode? failure;
        await using (var deliveryScope = scopes.CreateAsyncScope())
        {
            var handler = deliveryScope.ServiceProvider.GetKeyedService<IOutboxHandler>((message.Type, message.SchemaVersion));
            failure = handler is null
                ? OutboxFailureCode.UnknownContract
                : await DeliverAsync(handler, message, stoppingToken);
        }

        DeliveryDuration.Record(clock.GetElapsedTime(started).TotalMilliseconds);
        if (failure is { } outcome)
            Failures.Add(1, new KeyValuePair<string, object?>("failure_code", outcome.ToString()));

        // Leave an ambiguous or interrupted delivery leased until expiry.
        stoppingToken.ThrowIfCancellationRequested();
        if (!await store.CompleteAsync(message, owner, failure, stoppingToken))
        {
            LostLeases.Add(1);
            return;
        }

        if (failure is { } code)
            logger.LogWarning("{Diagnostic} {MessageId} {FailureCode}", Diagnostics.OutboxDeliveryFailed, message.Id, code);
        else
            DeliveryAge.Record(Math.Max(0, (clock.GetUtcNow() - message.CreatedAtUtc).TotalSeconds));
    }

    private async Task<OutboxFailureCode?> DeliverAsync(IOutboxHandler handler, OutboxMessage message,
        CancellationToken stoppingToken)
    {
        using var timeout = new CancellationTokenSource(policy.DeliveryTimeout, clock);
        using var delivery = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeout.Token);
        try
        {
            return await handler.HandleAsync(message, delivery.Token);
        }
        catch (Exception) when (!stoppingToken.IsCancellationRequested)
        {
            return OutboxFailureCode.DeliveryFailed;
        }
    }
}

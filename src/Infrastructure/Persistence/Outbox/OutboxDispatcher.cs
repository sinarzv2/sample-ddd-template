using Common.Resources.Messages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Persistence.Outbox;

internal sealed class OutboxDispatcher(IServiceScopeFactory scopes, TimeProvider clock, OutboxPolicy policy,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextPrune = clock.GetUtcNow();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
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
            return;

        stoppingToken.ThrowIfCancellationRequested();
        OutboxFailureCode? failure;
        await using (var deliveryScope = scopes.CreateAsyncScope())
        {
            var handler = deliveryScope.ServiceProvider.GetKeyedService<IOutboxHandler>((message.Type, message.SchemaVersion));
            failure = handler is null
                ? OutboxFailureCode.UnknownContract
                : await DeliverAsync(handler, message, stoppingToken);
        }

        // Leave an ambiguous or interrupted delivery leased until expiry.
        stoppingToken.ThrowIfCancellationRequested();
        if (await store.CompleteAsync(message, owner, failure, stoppingToken) && failure is { } code)
            logger.LogWarning("{Diagnostic} {MessageId} {FailureCode}", Diagnostics.OutboxDeliveryFailed, message.Id, code);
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

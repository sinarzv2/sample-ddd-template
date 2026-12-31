using System.Data;
using Infrastructure.Permissions;
using Infrastructure.Registration;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Persistence.Outbox;

internal interface IOutboxStore
{
    Task<OutboxClaim> ClaimAsync(CancellationToken cancellationToken);
    Task<bool> RenewAsync(Guid id, Guid owner, CancellationToken cancellationToken);
    Task<bool> CompleteAsync(OutboxMessage message, Guid owner, OutboxFailureCode? failure, CancellationToken cancellationToken);
    Task<int> PruneAsync(CancellationToken cancellationToken);
    Task<OutboxBacklog> ReadBacklogAsync(CancellationToken cancellationToken);
}

internal sealed record OutboxClaim(Guid Owner, OutboxMessage[] Messages);
internal sealed record OutboxBacklog(long Count, DateTimeOffset? OldestCreatedAtUtc);

internal sealed class OutboxStore(ApplicationDbContext db, TimeProvider clock, OutboxPolicy policy,
    RedisPermissionCache? permissionCache = null)
    : IOutboxStore, IScopedService
{
    private DbSet<OutboxMessage> Messages => db.Set<OutboxMessage>();

    public async Task<OutboxClaim> ClaimAsync(CancellationToken cancellationToken)
    {
        var owner = Guid.NewGuid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var ids = await Due(clock.GetUtcNow())
            .OrderBy(message => message.NextAttemptAtUtc).ThenBy(message => message.Id)
            .Select(message => message.Id).Take(policy.BatchSize).ToArrayAsync(cancellationToken);

        if (ids.Length == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return new(owner, []);
        }

        var now = clock.GetUtcNow();
        var expires = now + policy.LeaseDuration;
        // Another claimant may have selected the same IDs. Check eligibility again in the write.
        var count = await Due(now).Where(message => ids.Contains(message.Id))
            .ExecuteUpdateAsync(update => update
                .SetProperty(message => message.LeaseOwner, owner)
                .SetProperty(message => message.LeaseExpiresAtUtc, expires), cancellationToken);
        var claimed = count == 0 ? [] : await Messages.AsNoTracking()
            .Where(message => ids.Contains(message.Id) && message.LeaseOwner == owner)
            .OrderBy(message => message.NextAttemptAtUtc).ThenBy(message => message.Id).ToArrayAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new(owner, claimed);
    }

    public async Task<bool> RenewAsync(Guid id, Guid owner, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var expires = now + policy.LeaseDuration;
        return await Owned(id, owner, now).ExecuteUpdateAsync(update => update
            .SetProperty(message => message.LeaseExpiresAtUtc, expires), cancellationToken) == 1;
    }

    public async Task<bool> CompleteAsync(OutboxMessage message, Guid owner, OutboxFailureCode? failure,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var attempt = message.AttemptCount + 1;
        DateTimeOffset? processed = failure is null ? now : null;
        DateTimeOffset? deadLettered = failure is OutboxFailureCode.UnknownContract or OutboxFailureCode.InvalidPayload
            or OutboxFailureCode.Rejected || (failure is not null && attempt >= policy.MaxAttempts) ? now : null;
        var next = failure is not null && deadLettered is null ? now + policy.RetryDelay(attempt) : message.NextAttemptAtUtc;
        var completed = await Owned(message.Id, owner, now).ExecuteUpdateAsync(update => update
            .SetProperty(row => row.LeaseOwner, (Guid?)null)
            .SetProperty(row => row.LeaseExpiresAtUtc, (DateTimeOffset?)null)
            .SetProperty(row => row.AttemptCount, attempt)
            .SetProperty(row => row.LastFailureCode, failure)
            .SetProperty(row => row.NextAttemptAtUtc, next)
            .SetProperty(row => row.ProcessedAtUtc, processed)
            .SetProperty(row => row.DeadLetteredAtUtc, deadLettered), cancellationToken) == 1;
        if (completed && deadLettered is not null)
            OutboxDispatcher.DeadLetters.Add(1);
        return completed;
    }

    public Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow() - policy.ProcessedRetention;
        return Messages.Where(message => message.ProcessedAtUtc < cutoff)
            .OrderBy(message => message.ProcessedAtUtc).ThenBy(message => message.Id)
            .Take(policy.RetentionBatchSize).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<OutboxBacklog> ReadBacklogAsync(CancellationToken cancellationToken) =>
        await Pending().GroupBy(_ => 1)
            .Select(group => new OutboxBacklog(group.LongCount(), group.Min(message => (DateTimeOffset?)message.CreatedAtUtc)))
            .SingleOrDefaultAsync(cancellationToken) ?? new(0, null);

    private IQueryable<OutboxMessage> Pending() =>
        Messages.Where(message => message.ProcessedAtUtc == null && message.DeadLetteredAtUtc == null);

    private IQueryable<OutboxMessage> Due(DateTimeOffset now) => Pending().Where(message =>
        (permissionCache != null || message.Type != PermissionInvalidationV1.MessageType) &&
        message.NextAttemptAtUtc <= now &&
        (message.LeaseExpiresAtUtc == null || message.LeaseExpiresAtUtc <= now));

    private IQueryable<OutboxMessage> Owned(Guid id, Guid owner, DateTimeOffset now) => Messages.Where(message =>
        message.Id == id && message.LeaseOwner == owner && message.LeaseExpiresAtUtc > now);
}

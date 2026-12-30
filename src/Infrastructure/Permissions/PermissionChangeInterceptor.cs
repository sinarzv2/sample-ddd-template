using System.Data.Common;
using System.Runtime.ExceptionServices;
using System.Runtime.CompilerServices;
using System.Transactions;
using Common.Resources.Messages;
using Infrastructure.Identity.Persistence;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Permissions;

public sealed class PermissionChangeInterceptor : SaveChangesInterceptor
{
    private readonly RedisPermissionCache _cache;
    private readonly ILogger<PermissionChangeInterceptor> _logger;
    private readonly ConditionalWeakTable<DbContext, Changes> _saves = new();
    private readonly ConditionalWeakTable<DbTransaction, Changes> _transactions = new();
    private readonly ConditionalWeakTable<DbTransaction, ExceptionDispatchInfo> _failedTransactions = new();

    public PermissionChangeInterceptor(RedisPermissionCache cache, ILogger<PermissionChangeInterceptor> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } context and not ApplicationDbContext)
            Capture(context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context and not ApplicationDbContext)
            Capture(context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        SavedAsync(eventData.Context!, result).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        await SavedAsync(eventData.Context!, result);
        return result;
    }

    internal IEnumerable<OutboxMessage> Stage(ApplicationDbContext context, DateTimeOffset now)
    {
        var changes = Capture(context);
        if (!changes.AllUsers && changes.UserIds.Count == 0)
            yield break;

        if (context.Database.CurrentTransaction is null && Transaction.Current is null &&
            context.Database.GetEnlistedTransaction() is null &&
            context.Database.AutoTransactionBehavior == AutoTransactionBehavior.Never)
            throw new InvalidOperationException(Diagnostics.PermissionOutboxRequiresTransaction);

        if (changes.AllUsers)
            yield return PermissionInvalidationV1.Create(_cache.Destination, null, now);
        else
        {
            foreach (var userId in changes.UserIds)
                yield return PermissionInvalidationV1.Create(_cache.Destination, userId, now);
        }
    }

    private Changes Capture(DbContext context)
    {
        _saves.Remove(context);
        var changes = new Changes();
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                continue;

            switch (entry.Entity)
            {
                case RoleClaimRecord:
                case IdentityRoleRecord when entry.State == EntityState.Deleted:
                    changes.AllUsers = true;
                    break;
                case UserClaimRecord claim:
                    changes.UserIds.Add(claim.UserId);
                    if (entry.State == EntityState.Modified)
                        changes.UserIds.Add(entry.OriginalValues.GetValue<Guid>(nameof(UserClaimRecord.UserId)));
                    break;
                case UserRoleRecord membership:
                    changes.UserIds.Add(membership.UserId);
                    break;
                case IdentityUserRecord user when entry.State == EntityState.Deleted:
                    changes.UserIds.Add(user.Id);
                    break;
            }
        }

        if (changes.AllUsers || changes.UserIds.Count > 0)
            _saves.Add(context, changes);
        return changes;
    }

    private async Task SavedAsync(DbContext context, int written)
    {
        if (!_saves.TryGetValue(context, out var changes))
            return;

        _saves.Remove(context);
        if (written == 0)
            return;

        if (context.Database.CurrentTransaction is { } transaction)
        {
            var pending = _transactions.GetOrCreateValue(transaction.GetDbTransaction());
            pending.AllUsers |= changes.AllUsers;
            pending.UserIds.UnionWith(changes.UserIds);
        }
        else if (Transaction.Current is null && context.Database.GetEnlistedTransaction() is null)
            await InvalidateAsync(changes).ConfigureAwait(false);
        else
            _logger.LogWarning("{Message}", Diagnostics.PermissionCacheExternalCommitRequired);
    }

    internal async Task CommittedAsync(DbTransaction transaction)
    {
        if (_transactions.TryGetValue(transaction, out var changes))
        {
            _transactions.Remove(transaction);
            await InvalidateAsync(changes).ConfigureAwait(false);
        }
    }

    internal void DiscardFastPath(DbTransaction transaction) => _transactions.Remove(transaction);

    internal void RolledBack(DbTransaction transaction)
    {
        DiscardFastPath(transaction);
        _failedTransactions.Remove(transaction);
    }

    internal void RequireRollback(DbTransaction transaction, Exception exception) =>
        _failedTransactions.GetValue(transaction, _ => ExceptionDispatchInfo.Capture(exception));

    internal void VerifyCommit(DbTransaction transaction)
    {
        if (_failedTransactions.TryGetValue(transaction, out var failure))
            failure.Throw();
    }

    private Task<bool> InvalidateAsync(Changes changes) => changes.AllUsers
        ? _cache.InvalidateAllAfterCommitAsync()
        : _cache.InvalidateUsersAfterCommitAsync(changes.UserIds);

    private sealed class Changes
    {
        public bool AllUsers { get; set; }
        public HashSet<Guid> UserIds { get; } = new();
    }
}

public sealed class PermissionCommitInterceptor : DbTransactionInterceptor
{
    private readonly PermissionChangeInterceptor _changes;

    public PermissionCommitInterceptor(PermissionChangeInterceptor changes) => _changes = changes;

    public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData,
        InterceptionResult result)
    {
        _changes.VerifyCommit(transaction);
        return result;
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
        TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(TransactionCommitting(transaction, eventData, result));

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
        _changes.CommittedAsync(transaction).GetAwaiter().GetResult();

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default) => _changes.CommittedAsync(transaction);

    public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) =>
        _changes.RolledBack(transaction);

    public override Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        _changes.RolledBack(transaction);
        return Task.CompletedTask;
    }

    public override void RolledBackToSavepoint(DbTransaction transaction, TransactionEventData eventData)
    {
        // EF does not identify the savepoint in this callback. Persisted rows cover surviving earlier saves.
        _changes.DiscardFastPath(transaction);
    }

    public override Task RolledBackToSavepointAsync(DbTransaction transaction, TransactionEventData eventData,
        CancellationToken cancellationToken = default)
    {
        RolledBackToSavepoint(transaction, eventData);
        return Task.CompletedTask;
    }
}

using Common.Resources.Messages;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Transactions;
using IsolationLevel = System.Data.IsolationLevel;
using Domain.Aggregates.Cities;
using Domain.Aggregates.DiscountCoupons;
using Domain.Aggregates.Identity.Events;
using Domain.Aggregates.Provinces;
using Domain.SeedWork;
using Infrastructure.Identity.Persistence;
using Infrastructure.Permissions;
using Infrastructure.Persistence.Configuration.IdentityConfiguration;
using Infrastructure.Persistence.Outbox;
using Application.Abstractions;
using Application.Abstractions.Persistence;
using Application.Accounts.ChangePassword;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Infrastructure.Persistence;

public class ApplicationDbContext : IdentityDbContext<IdentityUserRecord, IdentityRoleRecord, Guid,
    UserClaimRecord, UserRoleRecord, UserLoginRecord, RoleClaimRecord, UserTokenRecord>, IUnitOfWork
{
    private readonly ICurrentUser _currentUser;

    private readonly IDomainEventPublisher _publisher;
    private readonly ILogger<ApplicationDbContext> _logger;
    private readonly PermissionChangeInterceptor? _permissionChanges;
    private (IDbContextTransaction Transaction, List<IDomainEvent> Events)? _transactionEvents;
    private ExceptionDispatchInfo? _outboxSaveFailureWithoutSavepoint;

    public ApplicationDbContext(DbContextOptions options, ICurrentUser currentUser, IDomainEventPublisher publisher,
        ILogger<ApplicationDbContext>? logger = null)
        : base(options)
    {
        _currentUser = currentUser;
        _publisher = publisher;
        _logger = logger ?? NullLogger<ApplicationDbContext>.Instance;
        // Use the interceptor installed on these options so staging and post-commit delivery share the same capture.
        _permissionChanges = options.FindExtension<CoreOptionsExtension>()?.Interceptors?
            .OfType<PermissionChangeInterceptor>().FirstOrDefault();
    }

    public DbSet<City> Cities { get; set; }

    public DbSet<Province> Provinces { get; set; }

    public DbSet<DiscountCoupon> DiscountCoupons { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(UserConfig).Assembly);

        var entityTypes = modelBuilder.Model.GetEntityTypes()
            .Where(entityType => typeof(IEntity).IsAssignableFrom(entityType.ClrType) ||
                                 typeof(IAuditedIdentityRecord).IsAssignableFrom(entityType.ClrType))
            .ToArray();

        foreach (var entityType in entityTypes)
        {
            modelBuilder.Entity(entityType.ClrType)
                .Property<DateTime>("CreatedDate")
                .IsRequired().HasDefaultValueSql("GETDATE()");
            modelBuilder.Entity(entityType.ClrType)
                .Property<DateTime?>("UpdatedDate")
                .IsRequired(false);
            modelBuilder.Entity(entityType.ClrType)
                .Property<string>("CreatedBy")
                .HasMaxLength(100)
                .IsRequired(false);
            modelBuilder.Entity(entityType.ClrType)
                .Property<string>("UpdatedBy")
                .IsRequired(false)
                .HasMaxLength(100);

        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var events = PrepareSave();
        var staged = new List<EntityEntry<OutboxMessage>>();
        int rows;
        try
        {
            StageOutbox(events, staged);
            rows = base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch (Exception exception)
        {
            PreventCommitAfterFailedOutboxSave(exception, staged.Count);
            RejectPartialPermissionSave(exception, staged);
            throw;
        }
        finally
        {
            DetachStagedMessages(staged);
        }
        CompleteSaveAsync(rows, events).GetAwaiter().GetResult();
        return Math.Max(0, rows - staged.Count);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        var events = PrepareSave();
        var staged = new List<EntityEntry<OutboxMessage>>();
        int rows;
        try
        {
            StageOutbox(events, staged);
            rows = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            PreventCommitAfterFailedOutboxSave(exception, staged.Count);
            RejectPartialPermissionSave(exception, staged);
            throw;
        }
        finally
        {
            DetachStagedMessages(staged);
        }
        await CompleteSaveAsync(rows, events).ConfigureAwait(false);
        return Math.Max(0, rows - staged.Count);
    }

    // Operations may save more than once (for example through the Identity stores).
    public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> operation,
        Func<TResult, bool> shouldCommit, CancellationToken cancellationToken,
        IsolationLevel isolationLevel = IsolationLevel.Unspecified)
    {
        var events = new List<IDomainEvent>();
        TResult result;

        await using (var transaction = await Database.BeginTransactionAsync(isolationLevel, cancellationToken))
        {
            _transactionEvents = (transaction, events);
            var committed = false;
            try
            {
                result = await operation();
                if (shouldCommit(result))
                {
                    _outboxSaveFailureWithoutSavepoint?.Throw();
                    await transaction.CommitAsync(cancellationToken);
                    committed = true;
                }
            }
            finally
            {
                _transactionEvents = null;
                _outboxSaveFailureWithoutSavepoint = null;
                if (!committed)
                {
                    // A save inside this transaction may already have accepted its tracked changes.
                    ChangeTracker.Clear();
                    events.Clear();
                }
            }
        }

        await PublishCommittedEventsAsync(events);
        return result;
    }

    private PendingEvent[] PrepareSave()
    {
        ChangeTracker.DetectChanges();
        var entries = ChangeTracker.Entries().ToArray();
        var events = entries.SelectMany(entry => entry.Entity switch
            {
                IdentityUserRecord { DomainEventSource: { } source } user
                    when entry.State is EntityState.Added or EntityState.Modified =>
                    source.DomainEvents.Select(domainEvent => new PendingEvent(source, domainEvent, user.Id)),
                IAggregateRoot root => root.DomainEvents.Select(domainEvent => new PendingEvent(root, domainEvent, null)),
                _ => []
            })
            .ToArray();

        if (events.Length > 0 &&
            (Transaction.Current is not null || Database.GetEnlistedTransaction() is not null ||
             (Database.CurrentTransaction is { } transaction && _transactionEvents?.Transaction != transaction)))
        {
            throw new InvalidOperationException(Diagnostics.DomainEventsRequireManagedTransaction);
        }

        var now = DateTime.Now;
        var actor = _currentUser.Name;
        foreach (var entry in entries)
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
                continue;

            if (entry.Entity is Enumeration)
            {
                entry.State = EntityState.Unchanged;
                continue;
            }

            if (entry.Entity is not (IEntity or IAuditedIdentityRecord))
                continue;

            entry.Property("UpdatedDate").CurrentValue = now;
            entry.Property("UpdatedBy").CurrentValue = actor;
            if (entry.State == EntityState.Added)
            {
                entry.Property("CreatedDate").CurrentValue = now;
                entry.Property("CreatedBy").CurrentValue = actor;
            }
            else
            {
                entry.Property("CreatedDate").IsModified = false;
                entry.Property("CreatedBy").IsModified = false;
            }
        }

        return events;
    }

    private void StageOutbox(PendingEvent[] events, List<EntityEntry<OutboxMessage>> staged)
    {
        if (_permissionChanges is not null)
        {
            foreach (var message in _permissionChanges.Stage(this, TimeProvider.System.GetUtcNow()))
                staged.Add(Set<OutboxMessage>().Add(message));
        }

        foreach (var message in CreateDomainOutboxMessages(events))
        {
            // PrepareSave has already rejected transactions outside this context's management.
            if (Database.AutoTransactionBehavior == AutoTransactionBehavior.Never &&
                Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException(Diagnostics.DurableDomainEventsRequireTransaction);
            }

            staged.Add(Set<OutboxMessage>().Add(message));
        }
    }

    private static IEnumerable<OutboxMessage> CreateDomainOutboxMessages(PendingEvent[] events)
    {
        foreach (var (_, domainEvent, userId) in events)
        {
            if (domainEvent is not UserPasswordChangedEvent changed || userId is not { } id)
                continue;

            var notification = new PasswordChangedV1(changed.EventId, new(id, changed.OccurredAtUtc));
            yield return new OutboxMessage
            {
                Id = notification.EventId,
                Type = PasswordChangedV1.MessageType,
                SchemaVersion = PasswordChangedV1.SchemaVersion,
                Payload = JsonSerializer.Serialize(notification.Payload),
                CreatedAtUtc = changed.OccurredAtUtc,
                NextAttemptAtUtc = changed.OccurredAtUtc
            };
        }
    }

    private static void DetachStagedMessages(List<EntityEntry<OutboxMessage>> staged)
    {
        // A failed save can restage the original event. A successful save with
        // acceptAllChangesOnSuccess=false leaves only the caller's changes unaccepted.
        foreach (var entry in staged)
            entry.State = EntityState.Detached;
    }

    private void PreventCommitAfterFailedOutboxSave(Exception exception, int stagedCount)
    {
        // Without a savepoint, a caller that catches the save error may leave part of its batch in the transaction.
        if (stagedCount > 0 && _transactionEvents is { } pending &&
            (!Database.AutoSavepointsEnabled || !pending.Transaction.SupportsSavepoints))
        {
            _outboxSaveFailureWithoutSavepoint ??= ExceptionDispatchInfo.Capture(exception);
        }
    }

    private void RejectPartialPermissionSave(Exception exception, List<EntityEntry<OutboxMessage>> staged)
    {
        if (Database.CurrentTransaction is { } transaction &&
            (!Database.AutoSavepointsEnabled || !transaction.SupportsSavepoints) &&
            staged.Any(entry => entry.Entity.Type == PermissionInvalidationV1.MessageType))
        {
            _permissionChanges!.RequireRollback(transaction.GetDbTransaction(), exception);
        }
    }

    private sealed record PendingEvent(IAggregateRoot Root, IDomainEvent Event, Guid? IdentityUserId);

    private Task CompleteSaveAsync(int rows, PendingEvent[] events)
    {
        if (rows == 0 || events.Length == 0)
            return Task.CompletedTask;

        foreach (var (root, domainEvent, _) in events)
            root.RemoveDomainEvent(domainEvent);

        if (_transactionEvents is { } pending)
        {
            pending.Events.AddRange(events.Select(item => item.Event));
            return Task.CompletedTask;
        }

        return PublishCommittedEventsAsync(events.Select(item => item.Event));
    }

    private async Task PublishCommittedEventsAsync(IEnumerable<IDomainEvent> events)
    {
        foreach (var domainEvent in events)
        {
            try
            {
                // Commit has succeeded. Request cancellation must not skip the publication attempt.
                await _publisher.PublishAsync(domainEvent, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                try
                {
                    _logger.LogError(exception, "Post-commit publication failed for {DomainEvent}.",
                        domainEvent.GetType().Name);
                }
                catch (Exception)
                {
                    // A failing logging provider must not turn a committed write into a failed save.
                }
            }
        }
    }
}

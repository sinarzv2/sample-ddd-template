using Common.Resources.Messages;
using System.Transactions;
using IsolationLevel = System.Data.IsolationLevel;
using Domain.Aggregates.Cities;
using Domain.Aggregates.DiscountCoupons;
using Domain.Aggregates.Provinces;
using Domain.SeedWork;
using Infrastructure.Identity.Persistence;
using Infrastructure.Persistence.Configuration.IdentityConfiguration;
using Application.Abstractions;
using Application.Abstractions.Persistence;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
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
    private (IDbContextTransaction Transaction, List<IDomainEvent> Events)? _transactionEvents;

    public ApplicationDbContext(DbContextOptions options, ICurrentUser currentUser, IDomainEventPublisher publisher,
        ILogger<ApplicationDbContext>? logger = null)
        : base(options)
    {
        _currentUser = currentUser;
        _publisher = publisher;
        _logger = logger ?? NullLogger<ApplicationDbContext>.Instance;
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
        var rows = base.SaveChanges(acceptAllChangesOnSuccess);
        CompleteSaveAsync(rows, events).GetAwaiter().GetResult();
        return rows;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        var events = PrepareSave();
        var rows = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        await CompleteSaveAsync(rows, events).ConfigureAwait(false);
        return rows;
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
                    await transaction.CommitAsync(cancellationToken);
                    committed = true;
                }
            }
            finally
            {
                _transactionEvents = null;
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

    private (IAggregateRoot Root, IDomainEvent Event)[] PrepareSave()
    {
        ChangeTracker.DetectChanges();
        var entries = ChangeTracker.Entries().ToArray();
        var events = entries.Select(entry => entry.Entity switch
            {
                IdentityUserRecord user when entry.State is EntityState.Added or EntityState.Modified =>
                    user.DomainEventSource,
                IAggregateRoot root => root,
                _ => null
            })
            .OfType<IAggregateRoot>()
            .SelectMany(root => root.DomainEvents.Select(domainEvent => (Root: root, Event: domainEvent)))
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

    private Task CompleteSaveAsync(int rows, (IAggregateRoot Root, IDomainEvent Event)[] events)
    {
        if (rows == 0 || events.Length == 0)
            return Task.CompletedTask;

        foreach (var (root, domainEvent) in events)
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

using Infrastructure.Registration;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Persistence.Outbox;

public interface IOutboxReplay
{
    Task<bool> ReplayAsync(Guid id, CancellationToken cancellationToken);
}

internal sealed class OutboxReplay(ApplicationDbContext db, TimeProvider clock) : IOutboxReplay, IScopedService
{
    public async Task<bool> ReplayAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return await db.Set<OutboxMessage>()
            .Where(message => message.Id == id && message.DeadLetteredAtUtc != null &&
                              message.ProcessedAtUtc == null && message.LeaseOwner == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(message => message.DeadLetteredAtUtc, (DateTimeOffset?)null)
                .SetProperty(message => message.LastFailureCode, (OutboxFailureCode?)null)
                .SetProperty(message => message.AttemptCount, 0)
                .SetProperty(message => message.NextAttemptAtUtc, now), cancellationToken) == 1;
    }
}

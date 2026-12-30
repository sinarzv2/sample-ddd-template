using Application.Accounts.ChangePassword;

namespace Infrastructure.Persistence.Outbox;

internal interface ILocalOutboxTransport
{
    Task<OutboxFailureCode?> DeliverAsync(PasswordChangedV1 message, CancellationToken cancellationToken);
}

internal sealed class LocalOutboxTransport : ILocalOutboxTransport
{
    private const int Capacity = 256;
    private readonly Queue<Guid> _deliveries = new(Capacity);

    public Task<OutboxFailureCode?> DeliverAsync(PasswordChangedV1 message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_deliveries)
        {
            if (_deliveries.Count == Capacity)
                _deliveries.Dequeue();
            _deliveries.Enqueue(message.EventId);
        }
        return Task.FromResult<OutboxFailureCode?>(null);
    }

    internal Guid[] Snapshot()
    {
        lock (_deliveries)
            return _deliveries.ToArray();
    }
}

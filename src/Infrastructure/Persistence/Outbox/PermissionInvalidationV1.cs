using System.Text.Json;
using System.Text.Json.Serialization;
using Infrastructure.Permissions;

namespace Infrastructure.Persistence.Outbox;

internal sealed record PermissionInvalidationV1(
    [property: JsonRequired] string Destination,
    [property: JsonRequired] Guid? UserId)
{
    internal const string MessageType = "identity.permission-cache.invalidate";
    internal const int SchemaVersion = 1;

    internal static OutboxMessage Create(string destination, Guid? userId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Type = MessageType,
        SchemaVersion = SchemaVersion,
        Payload = JsonSerializer.Serialize(new PermissionInvalidationV1(destination, userId)),
        CreatedAtUtc = now,
        NextAttemptAtUtc = now
    };
}

internal sealed class PermissionInvalidationOutboxHandler(RedisPermissionCache cache) : IOutboxHandler
{
    public async Task<OutboxFailureCode?> HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        PermissionInvalidationV1? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PermissionInvalidationV1>(message.Payload);
        }
        catch (JsonException)
        {
            return OutboxFailureCode.InvalidPayload;
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.Destination))
            return OutboxFailureCode.InvalidPayload;
        if (payload.Destination != cache.Destination)
            return OutboxFailureCode.Rejected;

        cancellationToken.ThrowIfCancellationRequested();
        // A late duplicate can evict a newer snapshot. Deleting a generation cannot restore an old one.
        var invalidation = payload.UserId is { } userId
            ? cache.InvalidateUsersAfterCommitAsync([userId])
            : cache.InvalidateAllAfterCommitAsync();
        return await invalidation.WaitAsync(cancellationToken) ? null : OutboxFailureCode.DeliveryFailed;
    }
}

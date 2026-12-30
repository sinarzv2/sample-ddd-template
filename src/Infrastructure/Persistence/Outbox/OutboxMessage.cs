namespace Infrastructure.Persistence.Outbox;

internal sealed class OutboxMessage
{
    public Guid Id { get; init; }
    public string Type { get; init; } = null!;
    public int SchemaVersion { get; init; }
    public string Payload { get; init; } = null!;
    public DateTimeOffset CreatedAtUtc { get; init; }
    public int AttemptCount { get; set; }
    public DateTimeOffset NextAttemptAtUtc { get; set; }
    public Guid? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseExpiresAtUtc { get; set; }
    public DateTimeOffset? ProcessedAtUtc { get; set; }
    public DateTimeOffset? DeadLetteredAtUtc { get; set; }
    public OutboxFailureCode? LastFailureCode { get; set; }
}

// Persist a category only. Exception messages and transport responses may contain sensitive data.
internal enum OutboxFailureCode
{
    DeliveryFailed = 1,
    UnknownContract = 2,
    InvalidPayload = 3,
    Rejected = 4
}

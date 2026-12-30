namespace Infrastructure.Persistence.Outbox;

internal sealed record OutboxPolicy
{
    public int BatchSize { get; init; } = 8;
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan DeliveryTimeout { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan BacklogSampleInterval { get; init; } = TimeSpan.FromSeconds(15);
    public int MaxAttempts { get; init; } = 6;
    public TimeSpan ProcessedRetention { get; init; } = TimeSpan.FromDays(30);
    public TimeSpan RetentionInterval { get; init; } = TimeSpan.FromHours(1);
    public int RetentionBatchSize { get; init; } = 128;

    public TimeSpan RetryDelay(int attempt)
    {
        var ceilingSeconds = Math.Min(300, 2 * Math.Pow(2, attempt - 1));
        return TimeSpan.FromSeconds(ceilingSeconds * (0.5 + 0.5 * Random.Shared.NextDouble()));
    }
}

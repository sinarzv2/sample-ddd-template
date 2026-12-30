namespace Infrastructure.Configuration;

public sealed class PermissionCacheSettings
{
    public const int MaxAbsoluteTtlSeconds = 60;
    internal const int DefaultMinRetryDelayMilliseconds = 15;
    internal const int DefaultMaxRetryDelayMilliseconds = 150;

    public bool IsEnabled { get; set; }
    public int AbsoluteTtlSeconds { get; set; } = 30;
    public int MinRetryDelayMilliseconds { get; set; } = DefaultMinRetryDelayMilliseconds;
    public int MaxRetryDelayMilliseconds { get; set; } = DefaultMaxRetryDelayMilliseconds;
}

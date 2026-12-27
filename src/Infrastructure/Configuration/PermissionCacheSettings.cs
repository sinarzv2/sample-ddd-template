namespace Infrastructure.Configuration;

public sealed class PermissionCacheSettings
{
    public bool IsEnabled { get; set; }
    public int AbsoluteTtlSeconds { get; set; } = 30;
}

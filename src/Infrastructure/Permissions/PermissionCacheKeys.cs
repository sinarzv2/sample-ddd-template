using StackExchange.Redis;

namespace Infrastructure.Permissions;

internal sealed class PermissionCacheKeys(string instance, string application, string environment)
{
    private readonly string _prefix = $"permissions:v1:{{{Uri.EscapeDataString(instance)}|{Uri.EscapeDataString(application)}|{Uri.EscapeDataString(environment)}}}";

    internal RedisKey SharedGeneration => $"{_prefix}:generation";

    internal RedisKey UserGeneration(Guid userId) => $"{UserPrefix(userId)}:generation";

    internal RedisKey[] ScriptKeys(Guid userId, string claimType)
    {
        var userPrefix = UserPrefix(userId);
        var permissionKey = $"{userPrefix}:claims:{Uri.EscapeDataString(claimType)}";

        // Lookup and publication both use this positional order.
        return [SharedGeneration, UserGeneration(userId), permissionKey, $"{permissionKey}:lease"];
    }

    private string UserPrefix(Guid userId) => $"{_prefix}:user:{userId:N}";
}

namespace Api.IntegrationTests;

public static class LegacyCacheKeys
{
    public static string ClaimsKey(string type, Guid userId) => $"ClaimsKey_{type}_{userId}";
}


using System.Text;
using Infrastructure.Configuration;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Api.Common.Startup;

internal static class StartupSettings
{
    private const string SqlServerKey = "ConnectionStrings:SqlServer";

    public static SiteSettings Read(IConfiguration configuration)
    {
        var errors = new List<string>();
        ValidateSqlServer(configuration, errors);

        var jwt = ReadSection<JwtSettings>(configuration, "SiteSettings:JwtSettings", errors);
        if (string.IsNullOrWhiteSpace(jwt.SecretKey) || Encoding.UTF8.GetByteCount(jwt.SecretKey) < 32)
            errors.Add("SiteSettings:JwtSettings:SecretKey requires a signing key of at least 32 UTF-8 bytes.");

        Span<byte> encryptionKey = stackalloc byte[16];
        if (string.IsNullOrWhiteSpace(jwt.EncryptKey) ||
            !Convert.TryFromBase64String(jwt.EncryptKey, encryptionKey, out var length) ||
            length != encryptionKey.Length)
            errors.Add("SiteSettings:JwtSettings:EncryptKey requires a Base64-encoded 16-byte encryption key.");

        if (string.IsNullOrWhiteSpace(jwt.Issuer))
            errors.Add("SiteSettings:JwtSettings:Issuer is required.");
        if (string.IsNullOrWhiteSpace(jwt.Audience))
            errors.Add("SiteSettings:JwtSettings:Audience is required.");
        if (jwt.ExpirationMinutes <= 0 || jwt.NotBeforeMinutes < 0 || jwt.NotBeforeMinutes >= jwt.ExpirationMinutes)
            errors.Add("SiteSettings:JwtSettings:ExpirationMinutes must be greater than NotBeforeMinutes, which must be nonnegative.");

        var identity = ReadIdentity(configuration, errors);
        var redis = ReadRedis(configuration, errors);

        var loginUrl = configuration["SiteSettings:LoginUrl"];
        if (string.IsNullOrWhiteSpace(loginUrl) || !Uri.TryCreate(loginUrl, UriKind.Relative, out _))
            errors.Add("SiteSettings:LoginUrl requires a relative login URL.");

        if (!bool.TryParse(configuration["SiteSettings:UseTokenClaim"] ?? "false", out var useTokenClaim))
            errors.Add("SiteSettings:UseTokenClaim must be true or false.");

        ThrowIfInvalid(errors);
        return new SiteSettings
        {
            JwtSettings = jwt,
            IdentitySettings = identity,
            RedisSettings = redis,
            LoginUrl = loginUrl!,
            UseTokenClaim = useTokenClaim
        };
    }

    public static IdentitySettings? ReadProvisioning(IConfiguration configuration, bool bootstrap)
    {
        var errors = new List<string>();
        ValidateSqlServer(configuration, errors);
        var identity = bootstrap ? ReadIdentity(configuration, errors) : null;
        ThrowIfInvalid(errors);
        return identity;
    }

    internal static (PermissionCacheSettings Cache, RedisSettings? Redis) ReadPermissionCache(
        IConfiguration configuration, RedisSettings? redis)
    {
        var errors = new List<string>();
        var cache = ReadSection<PermissionCacheSettings>(configuration, "SiteSettings:PermissionCache", errors);
        if (cache.IsEnabled)
        {
            redis ??= ReadRedis(configuration, errors);
            if (!redis.IsEnabled)
                errors.Add("Permission caching requires SiteSettings:RedisSettings:IsEnabled.");

            if (cache.AbsoluteTtlSeconds <= 0)
                errors.Add("SiteSettings:PermissionCache:AbsoluteTtlSeconds must be positive.");
        }

        ThrowIfInvalid(errors);
        return (cache, redis);
    }

    private static RedisSettings ReadRedis(IConfiguration configuration, List<string> errors)
    {
        var redis = ReadSection<RedisSettings>(configuration, "SiteSettings:RedisSettings", errors);
        if (redis.IsEnabled)
        {
            try
            {
                if (ConfigurationOptions.Parse(redis.Connection).EndPoints.Count == 0)
                    errors.Add("SiteSettings:RedisSettings:Connection requires a Redis endpoint when Redis is enabled.");
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException or InvalidOperationException)
            {
                errors.Add("SiteSettings:RedisSettings:Connection must be a valid Redis configuration when Redis is enabled.");
            }
        }

        return redis;
    }

    private static void ValidateSqlServer(IConfiguration configuration, List<string> errors)
    {
        try
        {
            var sql = new SqlConnectionStringBuilder(configuration[SqlServerKey]);
            if (!string.IsNullOrWhiteSpace(sql.DataSource) && !string.IsNullOrWhiteSpace(sql.InitialCatalog))
                return;
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or InvalidOperationException)
        {
            // Connection-string parser exceptions can contain supplied configuration.
        }

        errors.Add($"{SqlServerKey} requires a valid SQL Server connection string with an explicit server and database.");
    }

    private static IdentitySettings ReadIdentity(IConfiguration configuration, List<string> errors)
    {
        var settings = ReadSection<IdentitySettings>(configuration, "SiteSettings:IdentitySettings", errors);
        if (settings.PasswordRequiredLength <= 0)
            errors.Add("SiteSettings:IdentitySettings:PasswordRequiredLength must be positive.");
        return settings;
    }

    private static T ReadSection<T>(IConfiguration configuration, string path, List<string> errors) where T : new()
    {
        try
        {
            return configuration.GetSection(path).Get<T>() ?? new T();
        }
        catch (InvalidOperationException)
        {
            errors.Add($"{path} contains an invalid setting. Check the configured option types.");
            return new T();
        }
    }

    private static void ThrowIfInvalid(List<string> errors)
    {
        if (errors.Count != 0)
            throw new OptionsValidationException(Options.DefaultName, typeof(SiteSettings), errors);
    }
}

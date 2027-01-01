using System.Globalization;
using System.Text;
using Common.Resources.Messages;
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
            errors.Add(Diagnostics.JwtSigningKeyInvalid);

        Span<byte> encryptionKey = stackalloc byte[16];
        if (string.IsNullOrWhiteSpace(jwt.EncryptKey) ||
            !Convert.TryFromBase64String(jwt.EncryptKey, encryptionKey, out var length) ||
            length != encryptionKey.Length)
            errors.Add(Diagnostics.JwtEncryptionKeyInvalid);

        if (string.IsNullOrWhiteSpace(jwt.Issuer))
            errors.Add(Diagnostics.JwtIssuerRequired);
        if (string.IsNullOrWhiteSpace(jwt.Audience))
            errors.Add(Diagnostics.JwtAudienceRequired);
        if (jwt.ExpirationMinutes <= 0 || jwt.NotBeforeMinutes < 0 || jwt.NotBeforeMinutes >= jwt.ExpirationMinutes)
            errors.Add(Diagnostics.JwtLifetimeInvalid);

        var identity = ReadIdentity(configuration, errors);
        var redis = ReadRedis(configuration, errors);

        var loginUrl = configuration["SiteSettings:LoginUrl"];
        if (string.IsNullOrWhiteSpace(loginUrl) || !Uri.TryCreate(loginUrl, UriKind.Relative, out _))
            errors.Add(Diagnostics.LoginUrlInvalid);

        if (!bool.TryParse(configuration["SiteSettings:UseTokenClaim"] ?? "false", out var useTokenClaim))
            errors.Add(Diagnostics.UseTokenClaimInvalid);

        ThrowIfInvalid(errors);
        return new SiteSettings
        {
            JwtSettings = jwt,
            IdentitySettings = identity,
            RedisSettings = redis,
            LoginUrl = loginUrl,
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

    public static bool ReadOutboxDispatcherEnabled(IConfiguration configuration)
    {
        if (!bool.TryParse(configuration["SiteSettings:OutboxDispatcher:IsEnabled"] ?? "false", out var enabled))
            throw InvalidSettings([Diagnostics.OutboxDispatcherSettingInvalid]);

        return enabled;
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
                errors.Add(Diagnostics.PermissionCacheRedisRequired);

            if (cache.AbsoluteTtlSeconds is < 1 or > PermissionCacheSettings.MaxAbsoluteTtlSeconds)
                errors.Add(string.Format(Diagnostics.PermissionCacheTtlInvalid, PermissionCacheSettings.MaxAbsoluteTtlSeconds));

            if (cache.MinRetryDelayMilliseconds <= 0 || cache.MaxRetryDelayMilliseconds < cache.MinRetryDelayMilliseconds)
                errors.Add(Diagnostics.PermissionCacheRetryDelaysInvalid);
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
                if (ConfigurationOptions.Parse(redis.Connection ?? throw new ArgumentException(Diagnostics.RedisConfigurationInvalid)).EndPoints.Count == 0)
                    errors.Add(Diagnostics.RedisEndpointRequired);
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException or InvalidOperationException)
            {
                errors.Add(Diagnostics.RedisConfigurationInvalid);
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

        errors.Add(string.Format(CultureInfo.CurrentCulture, Diagnostics.SqlServerConfigurationInvalid, SqlServerKey));
    }

    private static IdentitySettings ReadIdentity(IConfiguration configuration, List<string> errors)
    {
        var settings = ReadSection<IdentitySettings>(configuration, "SiteSettings:IdentitySettings", errors);
        if (settings.PasswordRequiredLength <= 0)
            errors.Add(Diagnostics.IdentityPasswordLengthInvalid);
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
            errors.Add(string.Format(CultureInfo.CurrentCulture, Diagnostics.ConfigurationSectionInvalid, path));
            return new T();
        }
    }

    internal static OptionsValidationException InvalidSettings(IEnumerable<string> errors) =>
        new(Options.DefaultName, typeof(SiteSettings), errors);

    private static void ThrowIfInvalid(List<string> errors)
    {
        if (errors.Count != 0)
            throw InvalidSettings(errors);
    }
}

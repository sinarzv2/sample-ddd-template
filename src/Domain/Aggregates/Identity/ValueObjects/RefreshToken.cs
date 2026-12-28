using Common.Resources.Messages;
using Domain.SeedWork;
using System.Security.Cryptography;
using System.Text;

namespace Domain.Aggregates.Identity.ValueObjects;

public sealed class RefreshToken : ValueObject
{
    private const int TokenLength = 44;
    public const int DigestLength = 64;
    public const int ExpirationRefreshTimeDays = 7;

    public string Digest { get; }
    public DateTime ExpiresAtUtc { get; }

    private RefreshToken(string digest, DateTime expiresAtUtc)
    {
        Digest = digest;
        ExpiresAtUtc = expiresAtUtc;
    }

    public static (RefreshToken Session, string Token) Create(DateTime utcNow)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var digest = Convert.ToHexString(Hash(token));
        return (new RefreshToken(digest, utcNow.AddDays(ExpirationRefreshTimeDays)), token);
    }

    public static RefreshToken Rehydrate(string digest, DateTime expiresAtUtc)
    {
        if (digest is null || digest.Length != DigestLength || !digest.All(Uri.IsHexDigit))
            throw new ArgumentException(Diagnostics.RefreshSessionDigestInvalid, nameof(digest));

        return new RefreshToken(digest, DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc));
    }

    public bool IsValid(string? token, DateTime utcNow)
    {
        return token?.Length == TokenLength && utcNow < ExpiresAtUtc &&
            CryptographicOperations.FixedTimeEquals(Convert.FromHexString(Digest), Hash(token));
    }

    protected override IEnumerable<object?> GetEqualityComponents()
    {
        yield return Digest;
        yield return ExpiresAtUtc;
    }

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}

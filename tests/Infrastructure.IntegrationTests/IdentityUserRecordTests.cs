using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.ValueObjects;
using Infrastructure.Identity.Persistence;
using Xunit;

namespace Infrastructure.IntegrationTests;

public sealed class IdentityUserRecordTests
{
    [Theory]
    [InlineData(1919)]
    [InlineData(2021)]
    public void HistoricalIdentityRoundTripPreservesStoredValues(int birthYear)
    {
        var record = ValidRecord();
        record.UserName = "old";
        record.FirstName = "  Sample  Name  ";
        record.BirthDate = new DateTime(birthYear, 1, 2);
        record.IsActive = false;
        var now = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        var (session, token) = RefreshToken.Create(now);
        record.RefreshTokenDigest = session.Digest;
        record.RefreshTokenExpiresAtUtc = DateTime.SpecifyKind(session.ExpiresAtUtc, DateTimeKind.Unspecified);
        Assert.False(BirthDate.Create(record.BirthDate).IsSuccess);
        Assert.False(Username.Create(record.UserName).IsSuccess);

        var user = record.ToDomain();
        var roundTrip = IdentityUserRecord.FromDomain(user);

        Assert.Equal(record.Id, user.Id);
        Assert.Equal(record.Id, roundTrip.Id);
        Assert.Equal(record.UserName, roundTrip.UserName);
        Assert.Equal(record.FirstName, roundTrip.FirstName);
        Assert.Equal(record.LastName, roundTrip.LastName);
        Assert.Equal(record.GenderId, roundTrip.GenderId);
        Assert.Equal(record.BirthDate, roundTrip.BirthDate);
        Assert.Equal(record.Email, roundTrip.Email);
        Assert.Equal(record.PhoneNumber, roundTrip.PhoneNumber);
        Assert.False(roundTrip.IsActive);
        Assert.Equal(session, user.RefreshToken);
        Assert.Equal(DateTimeKind.Utc, user.RefreshToken!.ExpiresAtUtc.Kind);
        Assert.True(user.RefreshToken.IsValid(token, now));
        Assert.Empty(user.DomainEvents);
    }

    [Fact]
    public void NewAccountStaysTransientUntilTheStoreAssignsItsId()
    {
        var candidate = User.Create("sample-user", "Example_1", "sample@example.test",
            "09120000000", 1, "Sample", "Account", new DateTime(1995, 1, 2));
        Assert.True(candidate.IsSuccess);
        Assert.Equal(Guid.Empty, candidate.Data.Id);

        var record = IdentityUserRecord.FromDomain(candidate.Data);
        Assert.Equal(Guid.Empty, record.Id);
        record.Id = Guid.NewGuid();

        var restored = record.ToDomain();
        Assert.Equal(record.Id, restored.Id);
        Assert.Equal(candidate.Data.FullName, restored.FullName);
        Assert.Equal(candidate.Data.BirthDate, restored.BirthDate);
        Assert.Null(restored.RefreshToken);
        Assert.Empty(restored.DomainEvents);
    }

    [Theory]
    [InlineData("empty ID")]
    [InlineData("missing username")]
    [InlineData("blank username")]
    [InlineData("missing first name")]
    [InlineData("overlong last name")]
    [InlineData("unknown gender")]
    [InlineData("missing birth date")]
    [InlineData("missing session digest")]
    [InlineData("missing session expiry")]
    [InlineData("malformed session digest")]
    public void InvalidStoredRecordsFailWithASafeError(string fault)
    {
        var record = ValidRecord();
        const string privateValue = "private-record-data";
        switch (fault)
        {
            case "empty ID": record.Id = Guid.Empty; break;
            case "missing username": record.UserName = null; break;
            case "blank username": record.UserName = " "; break;
            case "missing first name": record.FirstName = null!; break;
            case "overlong last name": record.LastName = string.Concat(Enumerable.Repeat(privateValue, 4)); break;
            case "unknown gender": record.GenderId = 999; break;
            case "missing birth date": record.BirthDate = default; break;
            case "missing session digest": record.RefreshTokenExpiresAtUtc = DateTime.UtcNow; break;
            case "missing session expiry": record.RefreshTokenDigest = new string('A', RefreshToken.DigestLength); break;
            case "malformed session digest":
                record.RefreshTokenDigest = privateValue.PadRight(RefreshToken.DigestLength, 'X');
                record.RefreshTokenExpiresAtUtc = DateTime.UtcNow;
                break;
            default: throw new ArgumentOutOfRangeException(nameof(fault));
        }

        var error = Assert.Throws<InvalidOperationException>(() => record.ToDomain());
        Assert.Equal(Diagnostics.StoredIdentityUserInvalid, error.Message);
        Assert.IsType<ArgumentException>(error.InnerException);
        Assert.DoesNotContain(privateValue, error.ToString());
    }

    private static IdentityUserRecord ValidRecord() => new()
    {
        Id = Guid.NewGuid(),
        UserName = "sample-user",
        FirstName = "Sample",
        LastName = "Account",
        GenderId = 1,
        BirthDate = new DateTime(1995, 1, 2),
        Email = "sample@example.test",
        PhoneNumber = null,
        IsActive = true
    };
}

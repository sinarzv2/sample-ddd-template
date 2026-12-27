using Domain.Aggregates.Identity.ValueObjects;

namespace Domain.Tests.Aggregates.Identity.ValueObjects;

public class RefreshTokenTests
{
    [Fact]
    public void Create_issues_a_random_token_and_sets_UTC_expiration()
    {
        var now = new DateTime(2040, 2, 29, 12, 0, 0, DateTimeKind.Utc);
        var (session, token) = RefreshToken.Create(now);
        var (_, otherToken) = RefreshToken.Create(now);

        Assert.Equal(32, Convert.FromBase64String(token).Length);
        Assert.NotEqual(token, otherToken);
        Assert.True(session.IsValid(token, now));
        Assert.False(session.IsValid(otherToken, now));
        Assert.Equal(now.AddDays(RefreshToken.ExpirationRefreshTimeDays), session.ExpiresAtUtc);
        Assert.Equal(DateTimeKind.Utc, session.ExpiresAtUtc.Kind);
    }

    [Fact]
    public void User_revocation_clears_the_session()
    {
        var user = Domain.Aggregates.Identity.User.Create("test-user", "Disposable_1",
            "disposable@example.test", "09120000000", 1, "Test", "User", new DateTime(1995, 1, 2)).Data;
        Assert.Null(user.RefreshToken);
        var now = new DateTime(2040, 2, 29, 12, 0, 0, DateTimeKind.Utc);
        var token = user.SetNewRefreshToken(now);
        Assert.True(user.RefreshToken?.IsValid(token, now));
        Assert.True(user.RefreshToken?.IsValid(token, user.RefreshToken.ExpiresAtUtc.AddTicks(-1)));
        Assert.False(user.RefreshToken?.IsValid(token, user.RefreshToken.ExpiresAtUtc));

        user.RevokeToken();
        Assert.Null(user.RefreshToken);
    }
}

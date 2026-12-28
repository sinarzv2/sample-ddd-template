using Application.Accounts.Login;
using Application.Accounts.Refresh;
using Application.Accounts.Dtos;
using Application.Common;
using Application.Common.Exceptions;
using SharedKernel.Results;
using Xunit;

namespace Application.Tests;

public class AccountValidationTests
{
    [Fact]
    public async Task Login_with_missing_credentials_does_not_invoke_the_handler()
    {
        var behavior = new ValidateCommandBehavior<LoginCommand, FluentResult<TokenDto>>(
            new[] { new LoginValidator() });

        var exception = await Assert.ThrowsAsync<MultiplyMessageException>(() =>
            behavior.Handle(new LoginCommand(),
                _ => throw new InvalidOperationException("The handler should not run."),
                CancellationToken.None));

        Assert.Equal(2, exception.Messages.Count);
    }

    [Fact]
    public async Task Login_with_credentials_forwards_cancellation_and_returns_the_handler_result()
    {
        var behavior = new ValidateCommandBehavior<LoginCommand, FluentResult<TokenDto>>(
            new[] { new LoginValidator() });
        var expected = new FluentResult<TokenDto>();
        using var cancellation = new CancellationTokenSource();

        var result = await behavior.Handle(
            new LoginCommand { UserName = "baseline-user", Password = "Disposable1!" },
            token =>
            {
                Assert.Equal(cancellation.Token, token);
                return Task.FromResult(expected);
            }, cancellation.Token);

        Assert.Same(expected, result);
    }

    [Theory]
    [InlineData("", "refresh-token")]
    [InlineData("access-token", "")]
    public async Task Refresh_requires_both_tokens(string accessToken, string refreshToken)
    {
        var behavior = new ValidateCommandBehavior<RefreshTokenCommand, FluentResult<TokenDto>>(
            new[] { new RefreshTokenValidator() });

        var exception = await Assert.ThrowsAsync<MultiplyMessageException>(() =>
            behavior.Handle(new RefreshTokenCommand { AccessToken = accessToken, RefreshToken = refreshToken },
                _ => throw new InvalidOperationException("The handler should not run."),
                CancellationToken.None));

        Assert.Single(exception.Messages);
    }
}

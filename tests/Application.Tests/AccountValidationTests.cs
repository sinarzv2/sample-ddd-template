using Application.AccountApplication.Commands;
using Application.AccountApplication.Dtos;
using Application.AccountApplication.Validators;
using Application.Common;
using Application.Common.Exceptions;
using Common.Models;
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
                () => throw new InvalidOperationException("The handler should not run."),
                CancellationToken.None));

        Assert.Equal(2, exception.Messages.Count);
    }

    [Fact]
    public async Task Login_with_credentials_returns_the_handler_result()
    {
        var behavior = new ValidateCommandBehavior<LoginCommand, FluentResult<TokenDto>>(
            new[] { new LoginValidator() });
        var expected = new FluentResult<TokenDto>();

        var result = await behavior.Handle(
            new LoginCommand { UserName = "baseline-user", Password = "Disposable1!" },
            () => Task.FromResult(expected), CancellationToken.None);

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
                () => throw new InvalidOperationException("The handler should not run."),
                CancellationToken.None));

        Assert.Single(exception.Messages);
    }
}

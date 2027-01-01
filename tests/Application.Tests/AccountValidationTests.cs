using Application.Abstractions.Messaging;
using Application.Accounts.Login;
using Application.Accounts.ChangePassword;
using Application.Accounts.Refresh;
using Application.Accounts.Dtos;
using Application.Common;
using Application.Common.Exceptions;
using Common.Resources.Messages;
using Common.Resources;
using Domain.Aggregates.Identity.ValueObjects;
using FluentValidation;
using SharedKernel.Results;
using Xunit;

namespace Application.Tests;

public class AccountValidationTests
{
    [Fact]
    public void Password_change_formats_rule_limits_and_reports_confirmation_mismatch()
    {
        var result = new ChangePasswordValidator().Validate(new ChangePasswordCommand
        {
            CurrentPassword = "Sample_Test1",
            NewPassword = "a1",
            ConfirmNewPassword = "different"
        });

        Assert.Equal(2, result.Errors.Count);
        Assert.Equal(string.Format(Validations.MinLength, DataDictionary.NewPassword, Password.MinLength),
            Assert.Single(result.Errors, failure => failure.PropertyName == nameof(ChangePasswordCommand.NewPassword)).ErrorMessage);
        Assert.Equal(Validations.ConfirmPassword,
            Assert.Single(result.Errors, failure => failure.PropertyName == nameof(ChangePasswordCommand.ConfirmNewPassword)).ErrorMessage);
    }

    [Fact]
    public async Task Login_with_missing_credentials_does_not_invoke_the_handler()
    {
        var handler = new ValidatingCommandHandler<LoginCommand, TokenDto>(
            new TestHandler<LoginCommand>((_, _) => throw new InvalidOperationException("The handler should not run.")),
            new[] { new LoginValidator() });

        var exception = await Assert.ThrowsAsync<MultiplyMessageException>(() =>
            handler.Handle(new LoginCommand(), CancellationToken.None));

        Assert.Equal(2, exception.Messages.Count);
    }

    [Fact]
    public async Task Login_with_credentials_forwards_cancellation_and_returns_the_handler_result()
    {
        var expected = new FluentResult<TokenDto>();
        using var cancellation = new CancellationTokenSource();
        var request = new LoginCommand { UserName = "baseline-user", Password = "Disposable1!" };
        var calls = new List<string>();
        var validator = new InlineValidator<LoginCommand>();
        validator.RuleFor(command => command).MustAsync(async (command, token) =>
        {
            await Task.Yield();
            Assert.Same(request, command);
            Assert.Equal(cancellation.Token, token);
            calls.Add("validator");
            return true;
        });
        var handler = new ValidatingCommandHandler<LoginCommand, TokenDto>(
            new TestHandler<LoginCommand>((command, token) =>
            {
                Assert.Same(request, command);
                Assert.Equal(cancellation.Token, token);
                calls.Add("handler");
                return Task.FromResult(expected);
            }), [new LoginValidator(), validator]);

        var result = await handler.Handle(request, cancellation.Token);

        Assert.Equal(new[] { "validator", "handler" }, calls);
        Assert.Same(expected, result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancellation_before_or_during_validation_prevents_the_handler(bool cancelBeforeValidation)
    {
        using var cancellation = new CancellationTokenSource();
        var validatorRuns = 0;
        var validator = new InlineValidator<LoginCommand>();
        validator.RuleFor(command => command).MustAsync(async (_, token) =>
        {
            await Task.Yield();
            Assert.Equal(cancellation.Token, token);
            validatorRuns++;
            cancellation.Cancel();
            return true;
        });
        var handler = new ValidatingCommandHandler<LoginCommand, TokenDto>(
            new TestHandler<LoginCommand>((_, _) => throw new InvalidOperationException("The handler should not run.")),
            [validator]);
        if (cancelBeforeValidation)
            cancellation.Cancel();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.Handle(new LoginCommand(), cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(cancelBeforeValidation ? 0 : 1, validatorRuns);
    }

    [Fact]
    public async Task Validation_aggregates_multiple_validators_in_order_with_safe_messages()
    {
        var calls = new List<int>();
        var first = new InlineValidator<LoginCommand>();
        first.RuleFor(command => command).Must(_ =>
        {
            calls.Add(1);
            return false;
        }).WithMessage("private test detail");
        var second = new InlineValidator<LoginCommand>();
        second.RuleFor(command => command).Must(_ =>
        {
            calls.Add(2);
            return false;
        });
        var handler = new ValidatingCommandHandler<LoginCommand, TokenDto>(
            new TestHandler<LoginCommand>((_, _) => throw new InvalidOperationException("The handler should not run.")),
            [first, second]);

        var exception = await Assert.ThrowsAsync<MultiplyMessageException>(() =>
            handler.Handle(new LoginCommand(), CancellationToken.None));

        Assert.Equal(new[] { 1, 2 }, calls);
        Assert.Equal(new[] { Errors.InvalidRequest, Errors.InvalidRequest }, exception.Messages);
    }

    [Theory]
    [InlineData("", "refresh-token")]
    [InlineData("access-token", "")]
    public async Task Refresh_requires_both_tokens(string accessToken, string refreshToken)
    {
        var handler = new ValidatingCommandHandler<RefreshTokenCommand, TokenDto>(
            new TestHandler<RefreshTokenCommand>((_, _) => throw new InvalidOperationException("The handler should not run.")),
            new[] { new RefreshTokenValidator() });

        var exception = await Assert.ThrowsAsync<MultiplyMessageException>(() =>
            handler.Handle(new RefreshTokenCommand { AccessToken = accessToken, RefreshToken = refreshToken },
                CancellationToken.None));

        Assert.Single(exception.Messages);
    }

    private sealed class TestHandler<TRequest>(Func<TRequest, CancellationToken, Task<FluentResult<TokenDto>>> handle)
        : ICommandHandler<TRequest, TokenDto> where TRequest : ICommand<TokenDto>
    {
        public Task<FluentResult<TokenDto>> Handle(TRequest request, CancellationToken cancellationToken) =>
            handle(request, cancellationToken);
    }
}

using Application.Accounts.Login;
using Application.Accounts.Register;
using Application.Accounts.Refresh;
using Application.Accounts.Revoke;
using Application.Accounts.ChangePassword;
using Application.Accounts.GetClaims;
using Application.Accounts.Dtos;
using Application.Abstractions;
using SharedKernel.Results;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.Events;
using Domain.SeedWork;
using Xunit;
using Assert = Xunit.Assert;

namespace Application.Tests;

public class AccountHandlerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Login_returns_a_session_only_if_persistence_succeeds(bool saveSucceeds)
    {
        var accounts = new FakeAccounts { SaveSucceeds = saveSucceeds };
        var handler = new LoginCommandHandler(accounts, new FakeTokens(accounts.User.Id));

        var result = await handler.Handle(new LoginCommand
        {
            UserName = "sample-user",
            Password = "Sample_Test1"
        }, CancellationToken.None);

        Assert.Equal(saveSucceeds, result.IsSuccess);
        Assert.Equal(1, accounts.SaveAttempts);
        if (saveSucceeds)
        {
            Assert.Equal("test-access", result.Data.AccessToken);
            Assert.True(accounts.User.RefreshToken!.IsValid(result.Data.RefreshToken!, DateTime.UtcNow));
        }
        else
        {
            Assert.Null(result.Data);
            Assert.Contains(Errors.InvalidUsernameOrPassword.CleanString(), result.Errors);
        }
    }

    [Fact]
    public async Task Refresh_rotates_the_session_and_rejects_reuse()
    {
        var accounts = new FakeAccounts();
        var handler = new RefreshTokenCommandHandler(new FakeTokens(accounts.User.Id), accounts);
        var oldRefresh = accounts.User.SetNewRefreshToken(DateTime.UtcNow);
        var request = new RefreshTokenCommand { AccessToken = "test-access", RefreshToken = oldRefresh };

        var rotated = await handler.Handle(request, CancellationToken.None);
        var replay = await handler.Handle(request, CancellationToken.None);

        Assert.True(rotated.IsSuccess);
        Assert.True(accounts.User.RefreshToken!.IsValid(rotated.Data.RefreshToken!, DateTime.UtcNow));
        Assert.Contains(Errors.InvalidRefreshToken.CleanString(), replay.Errors);
        Assert.Equal(1, accounts.SaveAttempts);
    }

    [Fact]
    public async Task Password_change_revokes_the_session_and_passes_the_event_to_persistence()
    {
        var accounts = new FakeAccounts();
        accounts.User.SetNewRefreshToken(DateTime.UtcNow);
        var handler = new ChangePasswordCommandHandler(accounts, new FakeCurrentUser(accounts.User.Id));

        var result = await handler.Handle(new ChangePasswordCommand
        {
            CurrentPassword = "Sample_Test1",
            NewPassword = "Sample_Test2"
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.IsType<UserPasswordChangedEvent>(accounts.PasswordChangeEvent);
        Assert.Null(accounts.User.RefreshToken);
        Assert.Empty(accounts.User.DomainEvents);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Password_change_for_an_unavailable_user_never_reaches_the_write(bool hasUserId)
    {
        var accounts = new FakeAccounts();
        var handler = new ChangePasswordCommandHandler(accounts, new FakeCurrentUser(hasUserId ? Guid.NewGuid() : null));

        var result = await handler.Handle(new ChangePasswordCommand(), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(Errors.UserNotFound.CleanString(), Assert.Single(result.Errors));
        Assert.Null(accounts.PasswordChangeEvent);
    }

    [Fact]
    public async Task Rejected_password_change_removes_only_its_own_pending_event()
    {
        var rejection = new FluentResult();
        rejection.AddError(Errors.InvalidUsernameOrPassword);
        var accounts = new FakeAccounts { PasswordChangeResult = rejection };
        var previousEvent = accounts.User.RaisePasswordChangedEvent();
        accounts.PreviousPasswordEvent = previousEvent;
        var handler = new ChangePasswordCommandHandler(accounts, new FakeCurrentUser(accounts.User.Id));

        var result = await handler.Handle(new ChangePasswordCommand
        {
            CurrentPassword = "incorrect",
            NewPassword = "Sample_Test2"
        }, CancellationToken.None);

        Assert.Same(rejection, result);
        Assert.Same(previousEvent, Assert.Single(accounts.User.DomainEvents));
        Assert.IsType<UserPasswordChangedEvent>(accounts.PasswordChangeEvent);
        Assert.NotSame(previousEvent, accounts.PasswordChangeEvent);
    }

    [Fact]
    public async Task Invalid_registration_returns_domain_errors_before_persistence()
    {
        var accounts = new FakeAccounts();
        var handler = new RegisterUserCommandHandler(accounts);

        var result = await handler.Handle(new RegisterUserCommand(), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Errors);
        Assert.Null(accounts.RegisteredUser);
    }

    [Fact]
    public async Task Revoke_persists_a_cleared_session()
    {
        var accounts = new FakeAccounts();
        accounts.User.SetNewRefreshToken(DateTime.UtcNow);
        var handler = new RevokeTokenCommandHandler(accounts);

        var result = await handler.Handle(new RevokeTokenCommand(accounts.User.Id), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Null(accounts.User.RefreshToken);
        Assert.Equal(1, accounts.SaveAttempts);
    }

    [Fact]
    public async Task Register_passes_validated_user_to_account_registration()
    {
        var accounts = new FakeAccounts();
        var handler = new RegisterUserCommandHandler(accounts);

        var result = await handler.Handle(new RegisterUserCommand
        {
            UserName = "sample-user",
            Password = "Sample_Test1",
            Email = "sample@example.test",
            PhoneNumber = "09120000000",
            Gender = 1,
            FirstName = "Sample",
            LastName = "User",
            BirthDate = new DateTime(1995, 1, 2)
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("sample-user", accounts.RegisteredUser?.UserName);
    }

    [Fact]
    public async Task Permission_query_passes_user_type_and_cancellation_to_the_reader()
    {
        using var cancellation = new CancellationTokenSource();
        var userId = Guid.NewGuid();
        var reader = new FakePermissionReader();
        var handler = new GetClaimsByTypeQueryHandler(reader);

        var result = await handler.Handle(new GetClaimsByTypeQuery { UserId = userId, Type = "test-permission" },
            cancellation.Token);

        Assert.Equal((userId, "test-permission", cancellation.Token), reader.Request);
        Assert.Equal("test-value", Assert.Single(result.Data).ClaimValue);
    }

    private sealed class FakeAccounts : IAccountSessions, IAccountPasswords, IAccountRegistration
    {
        public User User { get; } = User.Create("sample-user", "Sample_Test1", "sample@example.test",
            "09120000000", 1, "Sample", "User", new DateTime(1995, 1, 2)).Data;

        public bool SaveSucceeds { get; init; } = true;
        public FluentResult PasswordChangeResult { get; init; } = new();
        public IDomainEvent? PreviousPasswordEvent { get; set; }
        public int SaveAttempts { get; private set; }
        public User? RegisteredUser { get; private set; }
        public object? PasswordChangeEvent { get; private set; }

        public Task<User?> FindByIdAsync(Guid userId) => Task.FromResult(userId == User.Id ? User : null);
        public Task<User?> FindByUsernameAsync(string username) => Task.FromResult(username == User.UserName ? User : null);
        public Task<bool> IsUsernameTakenAsync(string username) => Task.FromResult(username == User.UserName);
        public Task<bool> CheckPasswordAsync(User user, string password) => Task.FromResult(password == "Sample_Test1");
        public Task<bool> IsLockedOutAsync(User user) => Task.FromResult(false);

        public Task<FluentResult> SaveRefreshSessionAsync(User user)
        {
            SaveAttempts++;
            var result = new FluentResult();
            if (!SaveSucceeds)
                result.AddError("test concurrency failure");
            return Task.FromResult(result);
        }

        public Task<FluentResult> ChangePasswordAsync(User user, string currentPassword, string newPassword)
        {
            Assert.Null(user.RefreshToken);
            PasswordChangeEvent = Assert.Single(user.DomainEvents, item => !ReferenceEquals(item, PreviousPasswordEvent));
            return Task.FromResult(PasswordChangeResult);
        }

        public Task<FluentResult> RegisterAsync(User user, string password, CancellationToken cancellationToken)
        {
            RegisteredUser = user;
            return Task.FromResult(new FluentResult());
        }
    }

    private sealed record FakeCurrentUser(Guid? UserId) : ICurrentUser
    {
        public string? Name => null;
    }

    private sealed record FakeTokens(Guid UserId) : ITokenIssuer
    {
        public Task<TokenDto> GenerateAsync(User user) => Task.FromResult(new TokenDto("test-access", 300));

        public FluentResult<Guid> GetRefreshSubject(string accessToken)
        {
            var result = new FluentResult<Guid>();
            result.SetData(UserId);
            return result;
        }
    }

    private sealed class FakePermissionReader : IPermissionReader
    {
        public (Guid UserId, string ClaimType, CancellationToken Cancellation) Request { get; private set; }

        public Task<List<ClaimDto>> ReadAsync(Guid userId, string claimType, CancellationToken cancellationToken)
        {
            Request = (userId, claimType, cancellationToken);
            return Task.FromResult(new List<ClaimDto> { new() { ClaimType = claimType, ClaimValue = "test-value" } });
        }
    }
}

using System.Security.Claims;
using Application.AccountApplication.Commands;
using Application.Common.Exceptions;
using Common.Constant;
using Common.Resources.Messages;
using Common.Utilities;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.Events;
using Infrastructure.Persistance;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Assert = Xunit.Assert;

namespace Api.IntegrationTests;

public sealed class AccountLifecycleTests : IAsyncLifetime
{
    private const string UserName = "disposable-user";
    private const string OldPassword = "Disposable_1";
    private const string NewPassword = "Disposable_2";
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly TestingApiFactory _factory = new("Testing", new Dictionary<string, string?>
    {
        ["SiteSettings:IdentitySettings:PasswordRequireNonAlphanumic"] = "true"
    });
    private readonly PasswordChangeRecorder _recorder = new();
    private WebApplicationFactory<Program> _host = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _connection.CreateFunction("NEWSEQUENTIALID", () => Guid.NewGuid().ToString().ToUpperInvariant());
        _connection.CreateFunction("GETDATE", () => DateTime.UtcNow);
        _host = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
            services.AddSingleton<INotificationHandler<UserPasswordChangedEvent>>(_recorder);
        }));

        await using var scope = _host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (_host is not null)
            await _host.DisposeAsync();
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Registration_rolls_back_when_default_role_is_missing_and_can_be_retried()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(Register()));

        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Users.AnyAsync());
            Assert.False(await db.UserRoles.AnyAsync());
        }

        await RegisterWithRole();
        await using var retryScope = _host.Services.CreateAsyncScope();
        var users = retryScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByNameAsync(UserName);
        Assert.NotNull(user);
        Assert.True(await users.IsInRoleAsync(user, ConstantRoles.User));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disabled_or_locked_account_cannot_log_in_or_refresh(bool disabled)
    {
        await RegisterWithRole();
        var login = await Send(Login(OldPassword));
        Assert.True(login.IsSuccess);
        var refresh = new RefreshTokenCommand
        {
            AccessToken = login.Data.AccessToken,
            RefreshToken = login.Data.RefreshToken!
        };
        var rotated = await Send(refresh);
        Assert.True(rotated.IsSuccess);
        Assert.True(rotated.Data.RefreshToken != refresh.RefreshToken);
        refresh = new RefreshTokenCommand
        {
            AccessToken = rotated.Data.AccessToken,
            RefreshToken = rotated.Data.RefreshToken!
        };

        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync();
            if (disabled)
                db.Entry(user).Property(account => account.IsActive).CurrentValue = false;
            else
                user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
        }

        var deniedLogin = await Send(Login(OldPassword));
        var deniedRefresh = await Send(refresh);
        Assert.Equal(Errors.InvalidUsernameOrPassword.CleanString(), Assert.Single(deniedLogin.Errors));
        Assert.Equal(Errors.InvalidRefreshToken.CleanString(), Assert.Single(deniedRefresh.Errors));
        Assert.Null(deniedLogin.Data);
        Assert.Null(deniedRefresh.Data);
        Assert.True((await ReadUser()).RefreshToken.Token == refresh.RefreshToken);
    }

    [Fact]
    public async Task Failed_logins_use_Identity_lockout_and_a_success_resets_the_counter()
    {
        await RegisterWithRole();
        await using var scope = _host.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var maxAttempts = users.Options.Lockout.MaxFailedAccessAttempts;

        Assert.False((await Send(Login("Wrong_123"))).IsSuccess);
        Assert.Equal(1, (await ReadUser()).AccessFailedCount);
        Assert.True((await Send(Login(OldPassword))).IsSuccess);
        Assert.Equal(0, (await ReadUser()).AccessFailedCount);

        for (var attempt = 0; attempt < maxAttempts; attempt++)
            Assert.False((await Send(Login("Wrong_123"))).IsSuccess);

        var locked = await ReadUser();
        Assert.True(await users.IsLockedOutAsync(locked));
        Assert.False((await Send(Login(OldPassword))).IsSuccess);
    }

    [Fact]
    public async Task Registration_and_password_change_enforce_the_same_password_rules()
    {
        await RegisterWithRole();
        var user = await ReadUser();
        const string tooShort = "Short_1";
        const string noSymbol = "Disposable3";

        await Assert.ThrowsAsync<MultiplyMessageException>(() => Send(Register("other-user", tooShort)));
        await Assert.ThrowsAsync<MultiplyMessageException>(() => ChangePassword(user, OldPassword, tooShort));

        var registration = await Send(Register("other-user", noSymbol));
        Assert.False(registration.IsSuccess);
        Assert.False(await ChangePassword(user, OldPassword, noSymbol));
        Assert.Equal(0, _recorder.Count);
        Assert.True((await ReadUser()).SecurityStamp == user.SecurityStamp);
    }

    [Fact]
    public async Task Password_change_updates_the_stamp_and_emits_one_event_after_persistence()
    {
        await RegisterWithRole();
        var original = await ReadUser();

        var wrongCurrentPassword = await ChangePassword(original, "Wrong_123", NewPassword);
        Assert.False(wrongCurrentPassword);
        Assert.True((await ReadUser()).SecurityStamp == original.SecurityStamp);
        Assert.Equal(0, _recorder.Count);

        _recorder.OnPublished = async () => Assert.True((await ReadUser()).SecurityStamp != original.SecurityStamp);
        Assert.True(await ChangePassword(original, OldPassword, NewPassword));
        Assert.True((await ReadUser()).SecurityStamp != original.SecurityStamp);
        Assert.Equal(1, _recorder.Count);
        Assert.False(await ChangePassword(original, OldPassword, NewPassword));
        Assert.False((await Send(Login(OldPassword))).IsSuccess);
        Assert.True((await Send(Login(NewPassword))).IsSuccess);
        Assert.Equal(1, _recorder.Count);
    }

    private async Task<bool> ChangePassword(User user, string currentPassword, string newPassword)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())
            }, "test"))
        };
        try
        {
            var result = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new ChangePasswordCommand
            {
                CurrentPassword = currentPassword,
                NewPassword = newPassword,
                ConfirmNewPassword = newPassword
            });
            return result.IsSuccess;
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    private async Task RegisterWithRole()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
        Assert.True((await roles.CreateAsync(Role.Create(ConstantRoles.User).Data)).Succeeded);
        Assert.True((await Send(Register())).IsSuccess);
    }

    private async Task<User> ReadUser()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.AsNoTracking().SingleAsync();
    }

    private async Task<TResponse> Send<TResponse>(IRequest<TResponse> request)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(request);
    }

    private static LoginCommand Login(string password) => new() { UserName = UserName, Password = password };

    private static RegisterUserCommand Register(string userName = UserName, string password = OldPassword) => new()
    {
        UserName = userName,
        Password = password,
        ConfirmPassword = password,
        Email = "disposable@example.test",
        PhoneNumber = "09120000000",
        FirstName = "Test",
        LastName = "User",
        Gender = 1,
        BirthDate = new DateTime(1995, 1, 2)
    };

    private sealed class PasswordChangeRecorder : INotificationHandler<UserPasswordChangedEvent>
    {
        public int Count { get; private set; }
        public Func<Task>? OnPublished { get; set; }

        public Task Handle(UserPasswordChangedEvent notification, CancellationToken cancellationToken)
        {
            Count++;
            return OnPublished?.Invoke() ?? Task.CompletedTask;
        }
    }
}

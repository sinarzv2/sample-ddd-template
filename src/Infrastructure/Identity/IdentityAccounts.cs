using Application.Abstractions;
using Common.Constant;
using Common.Models;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Infrastructure.Persistance;
using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Identity;

internal sealed class IdentityAccounts : IAccountRegistration, IAccountSessions, IAccountPasswords
{
    private readonly UserManager<User> _users;
    private readonly SignInManager<User> _signIn;
    private readonly ApplicationDbContext _context;

    public IdentityAccounts(UserManager<User> users, SignInManager<User> signIn, ApplicationDbContext context)
    {
        _users = users;
        _signIn = signIn;
        _context = context;
    }

    public Task<User?> FindByIdAsync(Guid userId) => _users.FindByIdAsync(userId.ToString());

    public Task<User?> FindByUsernameAsync(string username) => _users.FindByNameAsync(username);

    public async Task<bool> IsUsernameTakenAsync(string username) => await FindByUsernameAsync(username) is not null;

    public async Task<bool> CheckPasswordAsync(User user, string password) =>
        (await _signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true)).Succeeded;

    public Task<bool> IsLockedOutAsync(User user) => _users.IsLockedOutAsync(user);

    public Task<FluentResult> RegisterAsync(User user, string password, CancellationToken cancellationToken) =>
        _context.ExecuteInTransactionAsync(async () =>
        {
            var registration = await _users.CreateAsync(user, password);
            if (registration.Succeeded)
                registration = await _users.AddToRoleAsync(user, ConstantRoles.User);

            return ToResult(registration);
        }, result => result.IsSuccess, cancellationToken);

    public async Task<FluentResult> SaveRefreshSessionAsync(User user) =>
        ToResult(await _users.UpdateAsync(user));

    public async Task<FluentResult> ChangePasswordAsync(User user, string currentPassword, string newPassword)
    {
        var change = await _users.ChangePasswordAsync(user, currentPassword, newPassword);
        var result = new FluentResult();
        if (!change.Succeeded)
        {
            var mismatch = _users.ErrorDescriber.PasswordMismatch().Code;
            result.AddErrors(change.Errors.Select(error => error.Code == mismatch
                ? Errors.InvalidCurrentPassword
                : error.Description));
        }

        return result;
    }

    private static FluentResult ToResult(IdentityResult identityResult)
    {
        var result = new FluentResult();
        result.AddErrors(identityResult.Errors.Select(error => error.Description));
        return result;
    }
}

using Application.Abstractions;
using Common.Constant;
using Common.Models;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Infrastructure.Identity.Persistence;
using Infrastructure.Persistance;
using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Identity;

internal sealed class IdentityAccounts : IAccountRegistration, IAccountSessions, IAccountPasswords
{
    private readonly UserManager<IdentityUserRecord> _users;
    private readonly SignInManager<IdentityUserRecord> _signIn;
    private readonly ApplicationDbContext _context;
    private readonly Dictionary<User, IdentityUserRecord> _loadedUsers = new();

    public IdentityAccounts(UserManager<IdentityUserRecord> users, SignInManager<IdentityUserRecord> signIn,
        ApplicationDbContext context)
    {
        _users = users;
        _signIn = signIn;
        _context = context;
    }

    public async Task<User?> FindByIdAsync(Guid userId) => MapUser(await _users.FindByIdAsync(userId.ToString()));

    public async Task<User?> FindByUsernameAsync(string username) => MapUser(await _users.FindByNameAsync(username));

    public async Task<bool> IsUsernameTakenAsync(string username) => await _users.FindByNameAsync(username) is not null;

    public async Task<bool> CheckPasswordAsync(User user, string password) =>
        (await _signIn.CheckPasswordSignInAsync(GetRecord(user), password, lockoutOnFailure: true)).Succeeded;

    public Task<bool> IsLockedOutAsync(User user) => _users.IsLockedOutAsync(GetRecord(user));

    public Task<FluentResult> RegisterAsync(User user, string password, CancellationToken cancellationToken) =>
        _context.ExecuteInTransactionAsync(async () =>
        {
            var record = IdentityUserRecord.FromDomain(user);
            var registration = await _users.CreateAsync(record, password);
            if (registration.Succeeded)
                registration = await _users.AddToRoleAsync(record, ConstantRoles.User);

            return ToResult(registration);
        }, result => result.IsSuccess, cancellationToken);

    public async Task<FluentResult> SaveRefreshSessionAsync(User user)
    {
        var record = GetRecord(user);
        record.SetRefreshSession(user.RefreshToken);
        return ToResult(await _users.UpdateAsync(record));
    }

    public Task<FluentResult> ChangePasswordAsync(User user, string currentPassword, string newPassword) =>
        _context.ExecuteInTransactionAsync(async () =>
        {
            var record = GetRecord(user);
            record.SetRefreshSession(user.RefreshToken);
            record.DomainEventSource = user;
            try
            {
                var change = await _users.ChangePasswordAsync(record, currentPassword, newPassword);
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
            finally
            {
                record.DomainEventSource = null;
            }
        }, result => result.IsSuccess, CancellationToken.None);

    // Keep the original tracked row and concurrency stamp from the account lookup through the update.
    private IdentityUserRecord GetRecord(User user) => _loadedUsers[user];

    private User? MapUser(IdentityUserRecord? record)
    {
        if (record is null)
            return null;

        var user = record.ToDomain();
        _loadedUsers.Add(user, record);
        return user;
    }

    private static FluentResult ToResult(IdentityResult identityResult)
    {
        var result = new FluentResult();
        result.AddErrors(identityResult.Errors.Select(error => error.Description));
        return result;
    }
}

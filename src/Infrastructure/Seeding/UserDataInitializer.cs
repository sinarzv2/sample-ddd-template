using Common.Resources.Messages;
using Infrastructure.Identity;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.ValueObjects;
using Infrastructure.Identity.Persistence;
using Infrastructure.Registration;
using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Seeding;

public sealed class UserDataInitializer : ISeedingScopedService
{
    private readonly UserManager<IdentityUserRecord> _users;

    public UserDataInitializer(UserManager<IdentityUserRecord> users) => _users = users;

    public static User CreateCandidate(string? username, string? password, string? email, string? phoneNumber,
        int? gender, string? firstName, string? lastName, DateTime? birthDate)
    {
        if (password is null || password.Length < 16 || password.Length > Password.MaxLength ||
            password.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')) ||
            !password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit) ||
            password.Distinct().Count() < 10 || !Password.Create(password).IsSuccess)
            throw DataInitializationException.ForOperator(Diagnostics.BootstrapPasswordInvalid);

        var user = User.Create(username, password, email, phoneNumber, gender, firstName, lastName, birthDate);
        if (!user.IsSuccess)
            throw DataInitializationException.ForOperator(Diagnostics.BootstrapProfileInvalid);

        return user.Data;
    }

    public async Task InitializeDataAsync(User candidate, string password)
    {
        var existing = await _users.FindByNameAsync(candidate.UserName!);
        if (existing is not null)
        {
            if (string.Equals(existing.Email, candidate.Email, StringComparison.OrdinalIgnoreCase) &&
                existing.IsActive && await _users.IsInRoleAsync(existing, ConstantRoles.Admin))
                return;

            throw DataInitializationException.ForOperator(Diagnostics.BootstrapAccountRequiresReview);
        }

        var record = IdentityUserRecord.FromDomain(candidate);
        if (!(await _users.CreateAsync(record, password)).Succeeded)
            throw DataInitializationException.ForOperator(Diagnostics.BootstrapAccountRejected);

        if (!(await _users.AddToRoleAsync(record, ConstantRoles.Admin)).Succeeded)
            throw DataInitializationException.ForOperator(Diagnostics.BootstrapAdminRoleAssignmentFailed);
    }
}

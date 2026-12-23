using Common.Constant;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.ValueObjects;
using Microsoft.AspNetCore.Identity;

namespace Application.Common.DataInitializer;

public sealed class UserDataInitializer
{
    private readonly UserManager<User> _users;

    public UserDataInitializer(UserManager<User> users) => _users = users;

    public static User CreateCandidate(string? username, string? password, string? email, string? phoneNumber,
        int? gender, string? firstName, string? lastName, DateTime? birthDate)
    {
        if (password is null || password.Length < 16 || password.Length > Password.MaxLength ||
            password.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')) ||
            !password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit) ||
            password.Distinct().Count() < 10 || !Password.Create(password).IsSuccess)
            throw new DataInitializationException(
                "BootstrapAdmin:Password requires 16–20 characters, at least 10 distinct, with uppercase, lowercase and digits. Use only letters, digits, hyphens and underscores.");

        var user = User.Create(username, password, email, phoneNumber, gender, firstName, lastName, birthDate);
        if (!user.IsSuccess)
            throw new DataInitializationException(
                "Check BootstrapAdmin:Username, Email, PhoneNumber, Gender, FirstName, LastName and BirthDate against the account profile requirements.");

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

            throw new DataInitializationException(
                "BootstrapAdmin:Username already belongs to an account that requires manual review. Choose a new username or review the existing account.");
        }

        if (!(await _users.CreateAsync(candidate, password)).Succeeded)
            throw new DataInitializationException(
                "Identity rejected the admin account. Check BootstrapAdmin:Email and the configured Identity username and password policies.");

        if (!(await _users.AddToRoleAsync(candidate, ConstantRoles.Admin)).Succeeded)
            throw new DataInitializationException("Could not assign the Admin role.");
    }
}

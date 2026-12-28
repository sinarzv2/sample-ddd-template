using Common.Resources.Messages;
using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Identity;

internal static class IdentityFailureMessages
{
    public static string FromCode(string code) => code switch
    {
        nameof(IdentityErrorDescriber.DuplicateUserName) => Errors.DuplicateUsername,
        nameof(IdentityErrorDescriber.DuplicateEmail) => Errors.DuplicateEmail,
        nameof(IdentityErrorDescriber.InvalidUserName) => Errors.InvalidRequest,
        nameof(IdentityErrorDescriber.InvalidEmail) => Errors.InvalidRequest,
        nameof(IdentityErrorDescriber.InvalidToken) => Errors.InvalidToken,
        nameof(IdentityErrorDescriber.PasswordMismatch) => Errors.InvalidCurrentPassword,
        nameof(IdentityErrorDescriber.PasswordTooShort) or
        nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars) or
        nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric) or
        nameof(IdentityErrorDescriber.PasswordRequiresDigit) or
        nameof(IdentityErrorDescriber.PasswordRequiresLower) or
        nameof(IdentityErrorDescriber.PasswordRequiresUpper) => Errors.InvalidIdentityPassword,
        _ => Errors.IdentityOperationFailed
    };
}

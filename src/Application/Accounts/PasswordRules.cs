using Application.Common;
using Domain.Aggregates.Identity.ValueObjects;
using FluentValidation;

namespace Application.Accounts;

internal static class PasswordRules
{
    public static IRuleBuilderOptions<T, string?> ValidPassword<T>(this IRuleBuilderInitial<T, string?> rule)
    {
        return rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .MinimumLength(Password.MinLength)
            .WithResourceMessage(ConstantValidation.MinLength)
            .MaximumLength(Password.MaxLength)
            .WithResourceMessage(ConstantValidation.MaxLength)
            .Matches(Password.RegularExpression)
            .WithResourceMessage(ConstantValidation.RegularExpression)
            .Must(password => password!.Any(char.IsDigit))
            .WithResourceMessage(ConstantValidation.ContainNumber);
    }
}

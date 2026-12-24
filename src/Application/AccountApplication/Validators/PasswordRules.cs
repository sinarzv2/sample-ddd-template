using Common.Constant;
using Domain.Aggregates.Identity.ValueObjects;
using FluentValidation;

namespace Application.AccountApplication.Validators;

internal static class PasswordRules
{
    public static IRuleBuilderOptions<T, string?> ValidPassword<T>(this IRuleBuilderInitial<T, string?> rule)
    {
        return rule
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage(ConstantValidation.Required)
            .MinimumLength(Password.MinLength)
            .WithMessage(ConstantValidation.MinLength)
            .MaximumLength(Password.MaxLength)
            .WithMessage(ConstantValidation.MaxLength)
            .Matches(Password.RegularExpression)
            .WithMessage(ConstantValidation.RegularExpression)
            .Must(password => password!.Any(char.IsDigit))
            .WithMessage(ConstantValidation.ContainNumber);
    }
}

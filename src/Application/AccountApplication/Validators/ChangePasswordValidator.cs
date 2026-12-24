using Application.AccountApplication.Commands;
using Common.Constant;
using Common.Resources;
using Common.Resources.Messages;
using FluentValidation;

namespace Application.AccountApplication.Validators;

public class ChangePasswordValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordValidator()
    {
        RuleFor(u => u.CurrentPassword)
            .NotEmpty()
            .WithMessage(ConstantValidation.Required)
            .WithName(DataDictionary.CurrentPassword);

        RuleFor(u => u.NewPassword)
            .ValidPassword()
            .WithName(DataDictionary.NewPassword);

        RuleFor(u => u.ConfirmNewPassword)
            .NotEmpty()
            .WithMessage(ConstantValidation.Required)
            .Must((model, confirmPassword) => model.NewPassword == confirmPassword)
            .WithMessage(Validations.ConfirmPassword)
            .WithName(DataDictionary.ConfirmPassword);
    }
}

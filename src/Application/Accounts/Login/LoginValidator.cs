using Application.Common;
using Common.Resources;
using FluentValidation;

namespace Application.Accounts.Login;

public class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(u => u.UserName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .WithName(DataDictionary.Username);

        RuleFor(u => u.Password)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .WithName(DataDictionary.Password);
    }
}
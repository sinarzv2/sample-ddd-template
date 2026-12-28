using Application.Common;
using Common.Resources;
using FluentValidation;

namespace Application.Accounts.Refresh;

public class RefreshTokenValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenValidator()
    {
        RuleFor(u => u.AccessToken)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .WithName(DataDictionary.AccessToken);

        RuleFor(u => u.RefreshToken)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .WithName(DataDictionary.RefreshToken);
    }
}
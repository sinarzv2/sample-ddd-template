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
            .WithMessage(ConstantValidation.Required)
            .WithName(DataDictionary.AccessToken);

        RuleFor(u => u.RefreshToken)
            .NotEmpty()
            .WithMessage(ConstantValidation.Required)
            .WithName(DataDictionary.RefreshToken);
    }
}
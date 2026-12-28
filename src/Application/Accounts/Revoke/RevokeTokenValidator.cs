using Application.Common;
using Common.Resources;
using FluentValidation;

namespace Application.Accounts.Revoke;

public class RevokeTokenValidator : AbstractValidator<RevokeTokenCommand>
{
    public RevokeTokenValidator()
    {
        RuleFor(u => u.UserId)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .WithName(DataDictionary.UserId);
    }
}
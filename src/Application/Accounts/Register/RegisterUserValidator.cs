using Application.Common;
using Common.Resources;
using Domain.Aggregates.Identity.ValueObjects;
using Domain.SharedKernel.Enumerations;
using Domain.SharedKernel.ValueObjects;
using FluentValidation;
using System.Text.RegularExpressions;
using Application.Abstractions;
using Common.Resources.Messages;


namespace Application.Accounts.Register;

public class RegisterUserValidator : AbstractValidator<RegisterUserCommand>
{
    public RegisterUserValidator(IAccountRegistration accounts)
    {

        RuleFor(u => u.UserName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .MinimumLength(Username.MinLength)
            .WithResourceMessage(ConstantValidation.MinLength)
            .MaximumLength(Username.MaxLength)
            .WithResourceMessage(ConstantValidation.MaxLength)
            .Matches(new Regex(Username.RegularExpression))
            .WithResourceMessage(ConstantValidation.RegularExpression)
            .MustAsync(async (username, _) => !await accounts.IsUsernameTakenAsync(username))
            .WithResourceMessage(Errors.DuplicateUsername)
            .WithName(DataDictionary.Username);

        RuleFor(u => u.Password)
            .ValidPassword()
            .WithName(DataDictionary.Password);

        RuleFor(u => u.ConfirmPassword)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .Must((model,confirmPassword)=> model.Password == confirmPassword)
            .WithResourceMessage(Validations.ConfirmPassword)
            .WithName(DataDictionary.ConfirmPassword);

        RuleFor(u => u.Email)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .MaximumLength(EmailAddress.MaxLength)
            .WithResourceMessage(ConstantValidation.MaxLength)
            .EmailAddress()
            .WithResourceMessage(ConstantValidation.RegularExpression)
            .WithName(DataDictionary.EmailAddress);


        RuleFor(u => u.PhoneNumber)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .Length(PhoneNumber.FixLength)
            .WithResourceMessage(ConstantValidation.FixLengthNumeric(PhoneNumber.FixLength))
            .Matches(new Regex(PhoneNumber.RegularExpression))
            .WithResourceMessage(ConstantValidation.RegularExpression)
            .WithName(DataDictionary.PhoneNumber);

        RuleFor(u => u.BirthDate)
            .NotNull()
            .WithResourceMessage(ConstantValidation.Required)
            .InclusiveBetween(BirthDate.MinValue, BirthDate.MaxValue)
            .WithResourceMessage(ConstantValidation.Range)
            .WithName(DataDictionary.Birthdate);

        RuleFor(u => u.FirstName)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .MaximumLength(FirstName.MaxLength)
            .WithResourceMessage(ConstantValidation.MaxLength)
            .WithName(DataDictionary.FirstName);

        RuleFor(u => u.LastName)
            .NotEmpty()
            .WithResourceMessage(ConstantValidation.Required)
            .MaximumLength(LastName.MaxLength)
            .WithResourceMessage(ConstantValidation.MaxLength)
            .WithName(DataDictionary.LastName);

        RuleFor(u => u.Gender)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithResourceMessage(ConstantValidation.Required)
            .Must(GeneralValidators.ValidEnum<Gender>())
            .WithResourceMessage(ConstantValidation.InvalidCode)
            .WithName(DataDictionary.Gender);
    }


}

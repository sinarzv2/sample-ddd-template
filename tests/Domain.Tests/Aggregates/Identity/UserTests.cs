using SharedKernel.Results;
using Common.Resources;
using Common.Resources.Messages;
using SharedKernel.Utilities;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.ValueObjects;
using Domain.SharedKernel.Enumerations;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Tests.Aggregates.Identity;

public class UserTests
{
    [Fact]
    public void Create_SendAllParameterNull_ResultIsNotSuccess()
    {
        var result = User.Create
            (username: null, password: null, emailAddress: null,
             gender: null, firstName: null, lastName: null, phoneNumber: null, birthDate: null);

        AssertValidationErrors(result,
            string.Format(Validations.Required, DataDictionary.Username),
            string.Format(Validations.Required, DataDictionary.Password),
            string.Format(Validations.Required, DataDictionary.EmailAddress),
            string.Format(Validations.Required, DataDictionary.PhoneNumber),
            string.Format(Validations.Required, DataDictionary.Birthdate),
            string.Format(Validations.Required, DataDictionary.Gender),
            string.Format(Validations.Required, DataDictionary.FirstName),
            string.Format(Validations.Required, DataDictionary.LastName));
    }

    [Fact]
    public void Create_SendAllParameterEmpty_ResultIsNotSuccess()
    {
        var result = User.Create
            (username: string.Empty, password: string.Empty, emailAddress: string.Empty,
             gender: 10, firstName: string.Empty, lastName: string.Empty, phoneNumber:string.Empty, birthDate: DateTime.MaxValue);

        AssertValidationErrors(result,
            string.Format(Validations.Required, DataDictionary.Username),
            string.Format(Validations.Required, DataDictionary.Password),
            string.Format(Validations.Required, DataDictionary.EmailAddress),
            string.Format(Validations.Required, DataDictionary.PhoneNumber),
            string.Format(Validations.Range, DataDictionary.Birthdate, BirthDate.MinValue, BirthDate.MaxValue),
            string.Format(Validations.InvalidCode, DataDictionary.Gender),
            string.Format(Validations.Required, DataDictionary.FirstName),
            string.Format(Validations.Required, DataDictionary.LastName));
    }

    [Fact]
    public void Create_SendIncorrectValue_ResultIsNotSuccess()
    {
        var result = User.Create
            (username: "  AliReza  ", password: "  12345  ", emailAddress: "  AliReza  ", 
                gender: 10, firstName: "     ", lastName: "     ", birthDate: DateTime.MinValue, phoneNumber: "45154");

        AssertValidationErrors(result,
            string.Format(Validations.MinLength, DataDictionary.Username, Username.MinLength),
            string.Format(Validations.MinLength, DataDictionary.Password, Password.MinLength),
            string.Format(Validations.RegularExpression, DataDictionary.EmailAddress),
            string.Format(Validations.FixLengthNumeric, DataDictionary.PhoneNumber, PhoneNumber.FixLength),
            string.Format(Validations.Range, DataDictionary.Birthdate, BirthDate.MinValue, BirthDate.MaxValue),
            string.Format(Validations.InvalidCode, DataDictionary.Gender),
            string.Format(Validations.Required, DataDictionary.FirstName),
            string.Format(Validations.Required, DataDictionary.LastName));
    }


    [Fact]
    public void Create_SendCorrectValue_ResultIsSuccess()
    {
        var result = User.Create
            (username: "  AliRezaAlavi  ", password: "  1234512345  ",
            emailAddress: "  AliReza@GMail.com  ",
            gender: Gender.Male.Value,
            firstName: "  Ali   Reza  ", lastName: "  Alavi   Asl  ",
            phoneNumber:"09354831413", birthDate:new DateTime(1991,05,29));

        Assert.True(result.IsSuccess);
     
        Assert.Equal("AliRezaAlavi", result.Data.UserName);
        
        Assert.Equal("AliReza@GMail.com", result.Data.Email);
        
        Assert.Equal(Gender.Male, result.Data.FullName.Gender);
    
        Assert.Equal("Ali Reza", result.Data.FullName.FirstName.Value);
    
        Assert.Equal("Alavi Asl", result.Data.FullName.LastName.Value);

        Assert.Empty(result.Data.DomainEvents);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Successes);
    }

    private static void AssertValidationErrors(FluentResult<User> result, params string[] expectedErrors)
    {
        Assert.False(result.IsSuccess);
        Assert.Null(result.Data);
        Assert.Empty(result.Successes);
        Assert.Equal(expectedErrors.Select(message => message.CleanString()).OrderBy(message => message, StringComparer.Ordinal),
            result.Errors.OrderBy(message => message, StringComparer.Ordinal));
    }
}
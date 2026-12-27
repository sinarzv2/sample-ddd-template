using Application.Abstractions;
using Common.Models;
using Domain.Aggregates.Identity;
using Domain.SeedWork;

namespace Application.AccountApplication.Commands;

public class RegisterUserCommandHandler : ICommandHandler<RegisterUserCommand>
{
    private readonly IAccountRegistration _accounts;

    public RegisterUserCommandHandler(IAccountRegistration accounts)
    {
        _accounts = accounts;
    }

    public async Task<FluentResult> Handle(RegisterUserCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult();

        var userResult = User.Create(request.UserName, request.Password, request.Email, request.PhoneNumber,
            request.Gender, request.FirstName, request.LastName, request.BirthDate);
        if (!userResult.IsSuccess)
        {
            result.AddErrors(userResult.Errors);
            return result;
        }

        return await _accounts.RegisterAsync(userResult.Data, request.Password!, cancellationToken);
    }
}

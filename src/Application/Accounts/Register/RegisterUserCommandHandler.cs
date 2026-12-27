using Application.Abstractions;
using SharedKernel.Results;
using Domain.Aggregates.Identity;
using Application.Abstractions.Messaging;

namespace Application.Accounts.Register;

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

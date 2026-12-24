using Common.Constant;
using Common.Models;
using Application.UnitOfWork;
using Domain.Aggregates.Identity;
using Domain.SeedWork;
using Microsoft.AspNetCore.Identity;

namespace Application.AccountApplication.Commands;

public class RegisterUserCommandHandler : ICommandHandler<RegisterUserCommand>
{
    private readonly UserManager<User> _userManager;
    private readonly IUnitOfWork _unitOfWork;

    public RegisterUserCommandHandler(UserManager<User> userManager, IUnitOfWork unitOfWork)
    {
        _userManager = userManager;
        _unitOfWork = unitOfWork;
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

        return await _unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            var user = userResult.Data;
            var identityResult = await _userManager.CreateAsync(user, request.Password!);
            if (identityResult.Succeeded)
                identityResult = await _userManager.AddToRoleAsync(user, ConstantRoles.User);

            result.AddErrors(identityResult.Errors.Select(error => error.Description));
            return result;
        }, cancellationToken);
    }
}

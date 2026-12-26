using Common.Models;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Domain.SeedWork;
using Microsoft.AspNetCore.Identity;

namespace Application.AccountApplication.Commands;

public class RevokeTokenCommandHandler : ICommandHandler<RevokeTokenCommand>
{
    private readonly UserManager<User> _userManager;

    public RevokeTokenCommandHandler(UserManager<User> userManager)
    {
        _userManager = userManager;
    }

    public async Task<FluentResult> Handle(RevokeTokenCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult();
        var user = await _userManager.FindByIdAsync(request.UserId.ToString());
        if (user is null)
        {
            result.AddError(Errors.UserNotFound);
            return result;
        }

        cancellationToken.ThrowIfCancellationRequested();
        user.RevokeToken();
        var update = await _userManager.UpdateAsync(user);
        result.AddErrors(update.Errors.Select(error => error.Description));
        return result;
    }
}

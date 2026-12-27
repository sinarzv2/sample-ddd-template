using Common.Models;
using Common.Resources.Messages;
using Application.Abstractions;
using Domain.SeedWork;

namespace Application.AccountApplication.Commands;

public class RevokeTokenCommandHandler : ICommandHandler<RevokeTokenCommand>
{
    private readonly IAccountSessions _accounts;

    public RevokeTokenCommandHandler(IAccountSessions accounts)
    {
        _accounts = accounts;
    }

    public async Task<FluentResult> Handle(RevokeTokenCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult();
        var user = await _accounts.FindByIdAsync(request.UserId);
        if (user is null)
        {
            result.AddError(Errors.UserNotFound);
            return result;
        }

        cancellationToken.ThrowIfCancellationRequested();
        user.RevokeToken();
        return await _accounts.SaveRefreshSessionAsync(user);
    }
}

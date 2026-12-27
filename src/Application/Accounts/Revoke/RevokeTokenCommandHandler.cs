using SharedKernel.Results;
using Common.Resources.Messages;
using Application.Abstractions;
using Application.Abstractions.Messaging;

namespace Application.Accounts.Revoke;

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

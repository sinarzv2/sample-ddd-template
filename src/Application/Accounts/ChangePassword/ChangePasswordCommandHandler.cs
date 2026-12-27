using SharedKernel.Results;
using Common.Resources.Messages;
using Application.Abstractions.Messaging;
using Application.Abstractions;

namespace Application.Accounts.ChangePassword;

public class ChangePasswordCommandHandler : ICommandHandler<ChangePasswordCommand>
{
    private readonly IAccountPasswords _accounts;
    private readonly ICurrentUser _currentUser;

    public ChangePasswordCommandHandler(IAccountPasswords accounts, ICurrentUser currentUser)
    {
        _accounts = accounts;
        _currentUser = currentUser;
    }

    public async Task<FluentResult> Handle(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult();
        var userId = _currentUser.UserId;
        if (userId == null)
        {
            result.AddError(Errors.UserNotFound);
            return result;
        }

        var user = await _accounts.FindByIdAsync(userId.Value);
        if (user == null)
        {
            result.AddError(Errors.UserNotFound);
            return result;
        }
        cancellationToken.ThrowIfCancellationRequested();
        // Identity saves the password change and refresh revocation in the same concurrency-checked write.
        user.RevokeToken();
        var domainEvent = user.RaisePasswordChangedEvent();
        try
        {
            return await _accounts.ChangePasswordAsync(user, request.CurrentPassword!, request.NewPassword!);
        }
        finally
        {
            // A rejected password change may never reach the store.
            user.RemoveDomainEvent(domainEvent);
        }
    }
}

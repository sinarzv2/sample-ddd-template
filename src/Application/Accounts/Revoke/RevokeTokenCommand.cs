using Application.Abstractions.Messaging;

namespace Application.Accounts.Revoke;

public class RevokeTokenCommand : ICommand
{
    public RevokeTokenCommand(Guid userId)
    {
        UserId = userId;
    }
    public Guid UserId { get; init; }
}
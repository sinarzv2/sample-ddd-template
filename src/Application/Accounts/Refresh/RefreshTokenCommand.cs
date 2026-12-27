using Application.Accounts.Dtos;
using Application.Abstractions.Messaging;

namespace Application.Accounts.Refresh;

public class RefreshTokenCommand : ICommand<TokenDto>
{
    public string AccessToken { get; init; } = string.Empty;
    public string RefreshToken { get; init; } = string.Empty;
}
using Application.Accounts.Dtos;
using Application.Abstractions.Messaging;

namespace Application.Accounts.Login;

public class LoginCommand : ICommand<TokenDto>
{
    public string? UserName { get; init; } 

    public string? Password { get; init; }
}
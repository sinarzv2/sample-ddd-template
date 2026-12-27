using Application.Abstractions.Messaging;

namespace Application.Accounts.ChangePassword;

public class ChangePasswordCommand : ICommand
{
    public string? CurrentPassword { get; init; }
    public string? NewPassword { get; init; }
    public string? ConfirmNewPassword { get; init; }
}
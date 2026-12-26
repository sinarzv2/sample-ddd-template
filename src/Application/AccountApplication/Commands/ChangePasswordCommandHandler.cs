using Common.Models;
using Common.Resources.Messages;
using Common.Utilities;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.Events;
using Domain.SeedWork;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Application.AccountApplication.Commands;

public class ChangePasswordCommandHandler : ICommandHandler<ChangePasswordCommand>
{
    private readonly UserManager<User> _userManager;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IPublisher _publisher;

    public ChangePasswordCommandHandler(UserManager<User> userManager, IHttpContextAccessor httpContextAccessor, IPublisher publisher)
    {
        _userManager = userManager;
        _httpContextAccessor = httpContextAccessor;
        _publisher = publisher;
    }

    public async Task<FluentResult> Handle(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult();
        var userId = _httpContextAccessor.HttpContext?.User.Identity?.GetUserId();
        if (userId == null)
        {
            result.AddError(Errors.UserNotFound);
            return result;
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            result.AddError(Errors.UserNotFound);
            return result;
        }
        cancellationToken.ThrowIfCancellationRequested();
        // Identity saves the password change and refresh revocation in the same concurrency-checked write.
        user.RevokeToken();
        var change = await _userManager.ChangePasswordAsync(user, request.CurrentPassword!, request.NewPassword!);
        if (!change.Succeeded)
        {
            var passwordMismatch = _userManager.ErrorDescriber.PasswordMismatch().Code;
            result.AddErrors(change.Errors.Select(error => error.Code == passwordMismatch
                ? Errors.InvalidCurrentPassword
                : error.Description));
            return result;
        }

        // Identity has persisted the password hash and security stamp.
        await _publisher.Publish(new UserPasswordChangedEvent(user.FullName, user.Email), CancellationToken.None);
        return result;
    }
}

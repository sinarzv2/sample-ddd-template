using Domain.Aggregates.Identity.Events;
using Application.Messaging;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Application.Accounts.ChangePassword;

public sealed class UserPasswordChangedEventHandler : INotificationHandler<DomainEventNotification<UserPasswordChangedEvent>>
{
    private readonly ILogger<UserPasswordChangedEventHandler> _logger;
    public UserPasswordChangedEventHandler(ILogger<UserPasswordChangedEventHandler> logger)
    {
        _logger = logger;
    }


    public Task Handle(DomainEventNotification<UserPasswordChangedEvent> notification, CancellationToken cancellationToken)
    {
        _logger.LogInformation($"{nameof(UserPasswordChangedEventHandler)} Done!");

        return Task.CompletedTask;
    }
}
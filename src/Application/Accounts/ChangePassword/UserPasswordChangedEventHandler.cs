using Domain.Aggregates.Identity.Events;
using Application.Messaging;
using Microsoft.Extensions.Logging;

namespace Application.Accounts.ChangePassword;

public sealed class UserPasswordChangedEventHandler : IDomainEventHandler<UserPasswordChangedEvent>
{
    private readonly ILogger<UserPasswordChangedEventHandler> _logger;
    public UserPasswordChangedEventHandler(ILogger<UserPasswordChangedEventHandler> logger)
    {
        _logger = logger;
    }


    public Task HandleAsync(UserPasswordChangedEvent domainEvent, CancellationToken cancellationToken)
    {
        _logger.LogInformation($"{nameof(UserPasswordChangedEventHandler)} Done!");

        return Task.CompletedTask;
    }
}

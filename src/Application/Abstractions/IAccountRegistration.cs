using SharedKernel.Results;
using Domain.Aggregates.Identity;

namespace Application.Abstractions;

public interface IAccountRegistration
{
    Task<bool> IsUsernameTakenAsync(string username);

    /// <summary>Creates the account and assigns its default role in one transaction.</summary>
    Task<FluentResult> RegisterAsync(User user, string password, CancellationToken cancellationToken);
}

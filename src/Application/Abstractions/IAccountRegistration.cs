using Common.Models;
using Domain.Aggregates.Identity;

namespace Application.Abstractions;

public interface IAccountRegistration
{
    Task<bool> IsUsernameTakenAsync(string username);
    Task<FluentResult> RegisterAsync(User user, string password, CancellationToken cancellationToken);
}

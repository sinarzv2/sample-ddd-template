using SharedKernel.Results;
using Domain.Aggregates.Identity;

namespace Application.Abstractions;

public interface IAccountSessions
{
    Task<User?> FindByIdAsync(Guid userId);
    Task<User?> FindByUsernameAsync(string username);
    Task<bool> CheckPasswordAsync(User user, string password);
    Task<bool> IsLockedOutAsync(User user);
    Task<FluentResult> SaveRefreshSessionAsync(User user);
}

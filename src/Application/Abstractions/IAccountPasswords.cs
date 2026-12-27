using SharedKernel.Results;
using Domain.Aggregates.Identity;

namespace Application.Abstractions;

public interface IAccountPasswords
{
    Task<User?> FindByIdAsync(Guid userId);
    Task<FluentResult> ChangePasswordAsync(User user, string currentPassword, string newPassword);
}

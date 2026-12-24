using Common.DependencyLifeTime;
using Common.Models;
using Domain.IRepository;

namespace Application.UnitOfWork;

public interface IUnitOfWork : IDisposable, IScopedService
{
    IUserRepository UserRepository { get; }
    IRoleRepository RoleRepository { get; }
    IUserClaimRepository UserClaimRepository { get; }
    Task CommitChangesAsync(CancellationToken cancellationToken = default);
    Task<FluentResult> ExecuteInTransactionAsync(Func<Task<FluentResult>> operation, CancellationToken cancellationToken);
}

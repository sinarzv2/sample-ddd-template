using Domain.SeedWork;

namespace Application.Abstractions.Persistence;

public interface IRepository<TAggregate> where TAggregate : class, IAggregateRoot
{
    Task<TAggregate?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    Task AddAsync(TAggregate aggregate, CancellationToken cancellationToken);
}

using Application.Abstractions.Persistence;
using Domain.Aggregates.DiscountCoupons;
using Infrastructure.Core;
using Infrastructure.Registration;

namespace Infrastructure.Persistence.Repositories;

internal sealed class DiscountCouponRepository : IDiscountCouponRepository, IScopedService
{
    private readonly Repository<DiscountCoupon> _repository;

    public DiscountCouponRepository(ApplicationDbContext dbContext)
    {
        _repository = new Repository<DiscountCoupon>(dbContext);
    }

    public Task<DiscountCoupon?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _repository.GetByIdAsync(cancellationToken, id);
    }

    public Task AddAsync(DiscountCoupon aggregate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _repository.AddAsync(aggregate, cancellationToken);
    }
}

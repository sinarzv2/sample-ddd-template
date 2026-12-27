using Application.Abstractions.Persistence;
using Application.DiscountCoupons.Create;
using Domain.Aggregates.DiscountCoupons;
using Domain.Aggregates.DiscountCoupons.Events;
using Xunit;

namespace Application.Tests;

public sealed class CreateDiscountCouponTests
{
    [Fact]
    public async Task ValidCouponIsStagedBeforeOneCommit()
    {
        using var cancellation = new CancellationTokenSource();
        var persistence = new FakePersistence(cancellation.Token);
        var handler = new CreateDiscountCouponCommandHandler(persistence, persistence);
        var from = DateTime.Today.AddDays(1);

        var result = await handler.Handle(new CreateDiscountCouponCommand(25, from, from.AddDays(2)),
            cancellation.Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, persistence.CommitCount);
        var coupon = Assert.Single(persistence.Staged);
        Assert.Equal(coupon.Id, result.Data.Id);
        Assert.Equal(25, coupon.DiscountPercent.Value);
        Assert.Equal(coupon.Id, Assert.IsType<DiscountCouponCreatedEvent>(Assert.Single(coupon.DomainEvents)).CouponId);
    }

    [Fact]
    public async Task InvalidCouponDoesNotStageOrCommit()
    {
        var persistence = new FakePersistence(CancellationToken.None);
        var handler = new CreateDiscountCouponCommandHandler(persistence, persistence);

        var result = await handler.Handle(new CreateDiscountCouponCommand(null, null, null), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Errors);
        Assert.Empty(persistence.Staged);
        Assert.Equal(0, persistence.CommitCount);
    }

    private sealed class FakePersistence : IDiscountCouponRepository, IUnitOfWork
    {
        private readonly CancellationToken _expectedToken;

        public FakePersistence(CancellationToken expectedToken) => _expectedToken = expectedToken;

        public List<DiscountCoupon> Staged { get; } = new();
        public int CommitCount { get; private set; }

        public Task<DiscountCoupon?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task AddAsync(DiscountCoupon aggregate, CancellationToken cancellationToken)
        {
            Assert.Equal(_expectedToken, cancellationToken);
            Staged.Add(aggregate);
            return Task.CompletedTask;
        }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
        {
            Assert.Equal(_expectedToken, cancellationToken);
            Assert.Single(Staged);
            CommitCount++;
            return Task.FromResult(1);
        }
    }
}

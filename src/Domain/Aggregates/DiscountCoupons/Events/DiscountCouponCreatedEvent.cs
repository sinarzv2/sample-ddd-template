using Domain.SeedWork;

namespace Domain.Aggregates.DiscountCoupons.Events;

public sealed record DiscountCouponCreatedEvent(Guid CouponId) : IDomainEvent;

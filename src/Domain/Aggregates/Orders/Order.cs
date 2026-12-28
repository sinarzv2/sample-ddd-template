using Common.Resources.Messages;
using SharedKernel.Results;
using Domain.Aggregates.Orders.ValueObjects;
using Domain.Aggregates.Products;
using Domain.SeedWork;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Aggregates.Orders;

public class Order : AggregateRoot
{
    private Order()
    {
        _items = new List<Item>();
        Items = _items.AsReadOnly();

        _payments = new List<Payment>();
        Payments = _payments.AsReadOnly();
    }

    public static Order Create() => new();

    public bool IsPaid { get; init; }

    private readonly List<Item> _items;

    public virtual IReadOnlyList<Item> Items { get; }

    private readonly List<Payment> _payments;

    public virtual IReadOnlyList<Payment> Payments { get; }

    public FluentResult<Item> AddItem(Product product, Count count)
    {
        ArgumentNullException.ThrowIfNull(product);

        var result = new FluentResult<Item>();

        var hasAny = _items.Any(current => current.Product == product);

        if (hasAny)
        {
            result.AddError(Errors.DuplicateOrderItem);

            return result;
        }

        var item = new Item(product, count);

        _items.Add(item);

        result.SetData(item);

        return result;
    }

    public FluentResult<Payment> BeginPayment(Price amount)
    {
        if (amount is null)
        {
            throw new ArgumentNullException(nameof(amount));
        }

        var result = new FluentResult<Payment>();

        var payment = new Payment(amount);

        _payments.Add(payment);

        result.SetData(payment);

        return result;
    }
}

using Domain.Aggregates.Orders.ValueObjects;
using Domain.Aggregates.Products;
using Domain.SeedWork;
using Common.Resources.Messages;

namespace Domain.Aggregates.Orders;

public class Item : Entity
{
    private readonly Count? _count;
    private readonly Product? _product;

    private Item()
    {
    }

    public Item(Product product, Count count) : this()
    {
        _count = count ?? throw new ArgumentNullException(nameof(count), Diagnostics.ArgumentRequired);
        _product = product ?? throw new ArgumentNullException(nameof(product), Diagnostics.ArgumentRequired);
    }

    public Count Count => _count ?? throw new InvalidOperationException(string.Format(Validations.Required, nameof(Count)));

    public Product Product => _product ?? throw new InvalidOperationException(string.Format(Validations.Required, nameof(Product)));
}
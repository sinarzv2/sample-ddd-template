using Domain.Aggregates.Orders;
using Domain.Aggregates.Orders.ValueObjects;
using Domain.Aggregates.Products;
using Domain.Aggregates.Products.ValueObjects;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Tests.Aggregates.Orders;

public class OrderTests
{
    [Fact]
    public void Create_StartsWithAnEmptyUnpaidOrder()
    {
        var order = Order.Create();

        Assert.False(order.IsTransient());
        Assert.False(order.IsPaid);
        Assert.Empty(order.Items);
        Assert.Empty(order.Payments);
    }

    [Fact]
    public void AddItem_SameProductIdOnDifferentObjects_RejectsDuplicateAndKeepsOriginalItem()
    {
        var order = Order.Create();
        var product = CreateProduct(Guid.NewGuid());
        var duplicate = CreateProduct(product.Id);
        var count = Count.Create(2).Data;
        var added = order.AddItem(product, count);
        Assert.True(added.IsSuccess);
        Assert.NotSame(product, duplicate);

        var rejected = order.AddItem(duplicate, Count.Create(3).Data);

        Assert.False(rejected.IsSuccess);
        Assert.Null(rejected.Data);
        Assert.Equal("این محصول قبلا به سبد خرید اضافه شده است!", Assert.Single(rejected.Errors));
        var item = Assert.Single(order.Items);
        Assert.Same(added.Data, item);
        Assert.Same(product, item.Product);
        Assert.Equal(count, item.Count);
        Assert.Empty(order.Payments);
        Assert.False(order.IsPaid);
    }

    [Fact]
    public void AddItem_DistinctTransientProducts_AddsBothItems()
    {
        var order = Order.Create();
        var first = CreateProduct(Guid.Empty);
        var second = CreateProduct(Guid.Empty);
        var count = Count.Create(1).Data;

        var firstAdded = order.AddItem(first, count);
        var secondAdded = order.AddItem(second, count);

        Assert.True(firstAdded.IsSuccess);
        Assert.True(secondAdded.IsSuccess);
        Assert.Collection(order.Items,
            item =>
            {
                Assert.Same(firstAdded.Data, item);
                Assert.Same(first, item.Product);
            },
            item =>
            {
                Assert.Same(secondAdded.Data, item);
                Assert.Same(second, item.Product);
            });
    }

    [Fact]
    public void AddItem_SameTransientProduct_RejectsDuplicateAndKeepsOrderState()
    {
        var order = Order.Create();
        var product = CreateProduct(Guid.Empty);
        var count = Count.Create(2).Data;
        var added = order.AddItem(product, count);
        var payment = order.BeginPayment(Price.Create(500).Data);
        Assert.True(added.IsSuccess);
        Assert.True(payment.IsSuccess);

        var rejected = order.AddItem(product, Count.Create(3).Data);

        Assert.False(rejected.IsSuccess);
        Assert.Null(rejected.Data);
        Assert.Equal("این محصول قبلا به سبد خرید اضافه شده است!", Assert.Single(rejected.Errors));
        var item = Assert.Single(order.Items);
        Assert.Same(added.Data, item);
        Assert.Same(product, item.Product);
        Assert.Equal(count, item.Count);
        Assert.Same(payment.Data, Assert.Single(order.Payments));
        Assert.False(order.IsPaid);
    }

    [Fact]
    public void AddItem_DifferentProductIdsWithEqualDetails_AddsBothItems()
    {
        var order = Order.Create();
        var first = CreateProduct(Guid.NewGuid());
        var second = CreateProduct(Guid.NewGuid());
        var count = Count.Create(1).Data;

        Assert.True(order.AddItem(first, count).IsSuccess);
        Assert.True(order.AddItem(second, count).IsSuccess);

        Assert.Equal(2, order.Items.Count);
        Assert.Contains(order.Items, item => ReferenceEquals(item.Product, first));
        Assert.Contains(order.Items, item => ReferenceEquals(item.Product, second));
    }

    [Fact]
    public void AddItem_NullArguments_KeepExistingItems()
    {
        var order = Order.Create();
        var product = CreateProduct(Guid.NewGuid());
        var count = Count.Create(1).Data;
        var added = order.AddItem(product, count);
        Assert.True(added.IsSuccess);

        Assert.Throws<ArgumentNullException>("product", () => order.AddItem(null!, count));
        var anotherProduct = CreateProduct(Guid.NewGuid());
        Assert.Throws<ArgumentNullException>("count", () => order.AddItem(anotherProduct, null!));

        Assert.Same(added.Data, Assert.Single(order.Items));
    }

    [Fact]
    public void Collections_PreventExternalMutationAndReflectRootOperations()
    {
        var order = Order.Create();
        var items = order.Items;
        var payments = order.Payments;
        var amount = Price.Create(500).Data;

        var added = order.AddItem(CreateProduct(Guid.NewGuid()), Count.Create(1).Data);
        var first = order.BeginPayment(amount);
        var second = order.BeginPayment(amount);

        Assert.True(added.IsSuccess);
        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Same(added.Data, Assert.Single(items));
        Assert.Collection(payments, payment => Assert.Same(first.Data, payment),
            payment => Assert.Same(second.Data, payment));
        Assert.Throws<NotSupportedException>(() => ((IList<Item>)items).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<Payment>)payments).RemoveAt(0));
        Assert.Single(order.Items);
        Assert.Equal(2, order.Payments.Count);
        Assert.False(order.IsPaid);
    }

    [Fact]
    public void BeginPayment_NullAmount_KeepsExistingPayment()
    {
        var order = Order.Create();
        var amount = Price.Create(500).Data;
        var started = order.BeginPayment(amount);
        Assert.True(started.IsSuccess);

        Assert.Throws<ArgumentNullException>("amount", () => order.BeginPayment(null!));

        var payment = Assert.Single(order.Payments);
        Assert.Same(started.Data, payment);
        Assert.Equal(amount, payment.Amount);
    }

    private static Product CreateProduct(Guid id) =>
        new(ProductName.Create("Sample product").Data, SerialNumber.Create("00000000000000000001").Data)
        {
            Id = id
        };
}

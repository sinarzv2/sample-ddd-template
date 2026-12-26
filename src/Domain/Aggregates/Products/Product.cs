using Domain.Aggregates.Products.ValueObjects;
using Domain.SeedWork;

namespace Domain.Aggregates.Products;

public class Product : AggregateRoot
{
    private Product()
    {
    }

    public Product(ProductName productName, SerialNumber serialNumber)
    {
        ProductName = productName ?? throw new ArgumentNullException(nameof(productName));
        SerialNumber = serialNumber ?? throw new ArgumentNullException(nameof(serialNumber));
    }

    public ProductName ProductName { get; } = ProductName.Default;

    public SerialNumber SerialNumber { get; } = SerialNumber.Default;
}

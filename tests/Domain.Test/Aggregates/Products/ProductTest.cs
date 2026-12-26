using Domain.Aggregates.Products;
using Domain.Aggregates.Products.ValueObjects;

namespace Domain.Test.Aggregates.Products;

public class ProductTest
{
    [Fact]
    public void Constructor_PreservesProductDetailsAndAssignsAnId()
    {
        var name = ProductName.Create("Sample product").Data;
        var serialNumber = SerialNumber.Create("00000000000000000001").Data;

        var product = new Product(name, serialNumber);

        Assert.False(product.IsTransient());
        Assert.Equal(name, product.ProductName);
        Assert.Equal(serialNumber, product.SerialNumber);
    }

    [Fact]
    public void Constructor_RejectsMissingDetails()
    {
        var name = ProductName.Create("Sample product").Data;
        var serialNumber = SerialNumber.Create("00000000000000000001").Data;

        Assert.Throws<ArgumentNullException>("productName", () => new Product(null!, serialNumber));
        Assert.Throws<ArgumentNullException>("serialNumber", () => new Product(name, null!));
    }
}

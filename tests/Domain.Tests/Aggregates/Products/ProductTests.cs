using Domain.Aggregates.Products;
using Domain.Aggregates.Products.ValueObjects;
using Common.Resources;
using Common.Resources.Messages;
using SharedKernel.Utilities;

namespace Domain.Tests.Aggregates.Products;

public class ProductTests
{
    [Fact]
    public void Product_name_rejects_blank_and_overlong_values_and_preserves_the_boundary()
    {
        var missing = ProductName.Create("  ");
        Assert.Null(missing.Data);
        Assert.Equal(string.Format(Validations.Required, DataDictionary.ProductName).CleanString(), Assert.Single(missing.Errors));

        var value = new string('a', ProductName.MaxLength);
        var valid = ProductName.Create($" {value} ");
        Assert.True(valid.IsSuccess);
        Assert.Equal(value, valid.Data.ToString());
        Assert.Equal(ProductName.Create(value).Data, valid.Data);

        var tooLong = ProductName.Create(value + "a");
        Assert.Null(tooLong.Data);
        Assert.Equal(string.Format(Validations.MaxLength, DataDictionary.ProductName, ProductName.MaxLength).CleanString(),
            Assert.Single(tooLong.Errors));
    }

    [Fact]
    public void Serial_number_preserves_leading_zeroes_and_rejects_invalid_lengths_and_characters()
    {
        const string serial = "00000000000000000001";
        var valid = SerialNumber.Create($" {serial} ");
        Assert.True(valid.IsSuccess);
        Assert.Equal(serial, valid.Data.ToString());
        Assert.Equal(SerialNumber.Create(serial).Data, valid.Data);

        var failures = new[]
        {
            (Input: (string?)null, Message: string.Format(Validations.Required, DataDictionary.SerialNumber)),
            (Input: serial[1..], Message: string.Format(Validations.FixLengthNumeric, DataDictionary.SerialNumber, SerialNumber.FixLength)),
            (Input: "A" + serial[1..], Message: string.Format(Validations.RegularExpression, DataDictionary.SerialNumber))
        };
        foreach (var (input, message) in failures)
        {
            var invalid = SerialNumber.Create(input);
            Assert.False(invalid.IsSuccess);
            Assert.Null(invalid.Data);
            Assert.Equal(message.CleanString(), Assert.Single(invalid.Errors));
        }
    }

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

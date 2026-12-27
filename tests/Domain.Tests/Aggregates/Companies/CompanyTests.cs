using Domain.Aggregates.Companies;
using Domain.Aggregates.Companies.ValueObjects;

namespace Domain.Tests.Aggregates.Companies;

public class CompanyTests
{
    [Fact]
    public void Constructor_PreservesValidatedValuesAndNormalizesOptionalText()
    {
        var name = CompanyName.Create("  Company  01  ");
        var identity = NationalIdentity.Create("  0123456789  ");
        Assert.True(name.IsSuccess);
        Assert.True(identity.IsSuccess);

        var company = new Company(name.Data, identity.Data, "  North  Avenue  ", "  Sample  office  ");

        Assert.Equal("Company 01", company.Name.Value);
        Assert.Equal("0123456789", company.NationalIdentity.Value);
        Assert.Equal("North Avenue", company.Address);
        Assert.Equal("Sample office", company.Description);
    }

    [Theory]
    [InlineData(null, " \t ")]
    [InlineData(" \t ", null)]
    public void Constructor_StoresMissingOptionalTextAsEmpty(string? address, string? description)
    {
        var name = CompanyName.Create("Company 01");
        var identity = NationalIdentity.Create("0123456789");
        Assert.True(name.IsSuccess);
        Assert.True(identity.IsSuccess);

        var company = new Company(name.Data, identity.Data, address!, description!);

        Assert.Equal(string.Empty, company.Address);
        Assert.Equal(string.Empty, company.Description);
    }

    [Fact]
    public void Constructor_RejectsMissingName()
    {
        var identity = NationalIdentity.Create("0123456789");
        Assert.True(identity.IsSuccess);

        Assert.Throws<ArgumentNullException>("name", () => new Company(null!, identity.Data, "", ""));
    }

    [Fact]
    public void Constructor_RejectsMissingNationalIdentity()
    {
        var name = CompanyName.Create("Company 01");
        Assert.True(name.IsSuccess);

        Assert.Throws<ArgumentNullException>("nationalIdentity", () => new Company(name.Data, null!, "", ""));
    }
}

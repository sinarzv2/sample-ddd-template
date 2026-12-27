using Domain.Aggregates.Companies;
using Domain.Aggregates.Companies.ValueObjects;
using Domain.Aggregates.Customers;
using Domain.SharedKernel.Enumerations;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Tests.Aggregates.Customers;

public class CustomerTests
{
    [Fact]
    public void AssignToCompany_RepeatingAssignment_KeepsOneRelation()
    {
        var customer = CreateCustomer();
        var company = CreateCompany();
        Assert.Empty(customer.Relations);

        customer.AssignToCompany(company);
        var original = Assert.Single(customer.Relations);
        customer.AssignToCompany(company);

        var relation = Assert.Single(customer.Relations);
        Assert.Same(original, relation);
        Assert.Same(customer, relation.Customer);
        Assert.Same(company, relation.Company);
    }

    [Fact]
    public void AssignToCompany_NullCompany_KeepsExistingRelations()
    {
        var customer = CreateCustomer();
        customer.AssignToCompany(CreateCompany());
        var original = Assert.Single(customer.Relations);

        Assert.Throws<ArgumentNullException>("company", () => customer.AssignToCompany(null!));

        Assert.Same(original, Assert.Single(customer.Relations));
    }

    private static Customer CreateCustomer() =>
        new(FullName.Create(Gender.Male.Value, "Sample", "Customer").Data,
            EmailAddress.Create("customer@example.com").Data, NationalCode.Create("0000000001").Data);

    private static Company CreateCompany() =>
        new(CompanyName.Create("Sample Co").Data, NationalIdentity.Create("0000000002").Data,
            string.Empty, string.Empty);
}

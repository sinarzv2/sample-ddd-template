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
    public void AssignToCompany_DifferentInstancesWithSameId_KeepsOriginalRelation()
    {
        var customer = CreateCustomer();
        var company = CreateCompany();
        var sameCompany = new Company(company.Name, company.NationalIdentity, string.Empty, string.Empty)
        {
            Id = company.Id
        };
        Assert.NotSame(company, sameCompany);

        customer.AssignToCompany(company);
        var original = Assert.Single(customer.Relations);
        customer.AssignToCompany(sameCompany);

        Assert.Same(original, Assert.Single(customer.Relations));
        Assert.Same(company, original.Company);
    }

    [Fact]
    public void AssignToCompany_DifferentIdsWithEqualDetails_AddsBothRelations()
    {
        var customer = CreateCustomer();
        var first = CreateCompany();
        var second = CreateCompany();

        customer.AssignToCompany(first);
        customer.AssignToCompany(second);

        Assert.Collection(customer.Relations,
            relation => Assert.Same(first, relation.Company),
            relation => Assert.Same(second, relation.Company));
    }

    [Fact]
    public void AssignToCompany_EmptyIds_OnlyDeduplicatesTheSameInstance()
    {
        var customer = CreateCustomer();
        var company = CreateCompany(Guid.Empty);
        var anotherCompany = CreateCompany(Guid.Empty);

        customer.AssignToCompany(company);
        customer.AssignToCompany(company);
        customer.AssignToCompany(anotherCompany);

        Assert.Collection(customer.Relations,
            relation => Assert.Same(company, relation.Company),
            relation => Assert.Same(anotherCompany, relation.Company));
    }

    [Fact]
    public void Relations_PreventsExternalMutationAndReflectsAssignments()
    {
        var customer = CreateCustomer();
        var view = customer.Relations;
        var company = CreateCompany();

        customer.AssignToCompany(company);
        var relation = Assert.Single(view);

        Assert.Throws<NotSupportedException>(() => ((IList<Relation>)view).RemoveAt(0));
        Assert.Same(relation, Assert.Single(customer.Relations));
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

    private static Company CreateCompany(Guid? id = null) =>
        new(CompanyName.Create("Sample Co").Data, NationalIdentity.Create("0000000002").Data,
            string.Empty, string.Empty) { Id = id ?? Guid.NewGuid() };
}

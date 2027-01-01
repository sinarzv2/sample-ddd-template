using Domain.Aggregates.Companies;
using Domain.SeedWork;
using Common.Resources.Messages;

namespace Domain.Aggregates.Customers;

public class Relation : Entity
{
    private Customer? _customer;
    private Company? _company;

    protected Relation()
    {
    }

    public Relation(Customer customer, Company company) : this()
    {
        Company = company ?? throw new ArgumentNullException(nameof(company), Diagnostics.ArgumentRequired);
        Customer = customer ?? throw new ArgumentNullException(nameof(customer), Diagnostics.ArgumentRequired);
    }

    public Customer Customer
    {
        get => _customer ?? throw new InvalidOperationException(string.Format(Validations.Required, nameof(Customer)));
        init => _customer = value ?? throw new ArgumentNullException(nameof(value), Diagnostics.ArgumentRequired);
    }

    public Company Company
    {
        get => _company ?? throw new InvalidOperationException(string.Format(Validations.Required, nameof(Company)));
        init => _company = value ?? throw new ArgumentNullException(nameof(value), Diagnostics.ArgumentRequired);
    }

}
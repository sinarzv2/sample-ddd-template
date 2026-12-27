using SharedKernel.Results;
using Domain.SeedWork;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Aggregates.Identity;

public sealed class Role : IEntity
{


    public static FluentResult<Role> Create(string? name)
    {
        var result = new FluentResult<Role>();

        var nameResult = SharedKernel.ValueObjects.Name.Create(name);

        result.AddErrors(nameResult.Errors);

        if (result.IsSuccess == false)
        {
            return result;
        }

        var returnValue = new Role(nameResult.Data);

        result.SetData(returnValue);

        return result;

    }

    private Role(Name name)
    {
        Name = name.Value;
    }

    public Guid Id { get; }
    public string Name { get; }
}

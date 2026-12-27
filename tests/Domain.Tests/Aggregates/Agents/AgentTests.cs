using Domain.Aggregates.Agents;
using Domain.SharedKernel.Enumerations;
using Domain.SharedKernel.ValueObjects;

namespace Domain.Tests.Aggregates.Agents;

public class AgentTests
{
    [Fact]
    public void Constructor_PreservesTheValidatedFullName()
    {
        var fullName = FullName.Create(Gender.Female.Value, "  Sara  ", "Deh  Khoda");
        Assert.True(fullName.IsSuccess);

        var agent = new Agent(fullName.Data);

        Assert.Equal(Gender.Female, agent.FullName.Gender);
        Assert.Equal("Sara", agent.FullName.FirstName.Value);
        Assert.Equal("Deh Khoda", agent.FullName.LastName.Value);
    }

    [Fact]
    public void Constructor_RejectsMissingFullName()
    {
        Assert.Throws<ArgumentNullException>("fullName", () => new Agent(null!));
    }
}

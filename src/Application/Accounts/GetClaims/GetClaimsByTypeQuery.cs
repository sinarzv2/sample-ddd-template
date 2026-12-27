using Application.Abstractions.Messaging;

namespace Application.Accounts.GetClaims;

public class GetClaimsByTypeQuery : IQuery<List<ClaimDto>>
{
    public Guid UserId { get; init; }
    public required string Type { get; init; }
}
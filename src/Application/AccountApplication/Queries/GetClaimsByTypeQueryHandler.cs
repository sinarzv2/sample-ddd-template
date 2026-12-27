using Application.AccountApplication.Dtos;
using Application.Abstractions;
using Common.Models;
using Domain.SeedWork;

namespace Application.AccountApplication.Queries;

public class GetClaimsByTypeQueryHandler : IQueryHandler<GetClaimsByTypeQuery, List<ClaimDto>>
{
    private readonly IPermissionReader _permissions;

    public GetClaimsByTypeQueryHandler(IPermissionReader permissions)
    {
        _permissions = permissions;
    }

    public async Task<FluentResult<List<ClaimDto>>> Handle(GetClaimsByTypeQuery request, CancellationToken cancellationToken)
    {
        var claims = await _permissions.ReadAsync(request.UserId, request.Type, cancellationToken);
        var result = new FluentResult<List<ClaimDto>>();
        result.SetData(claims);
        return result;
    }
}

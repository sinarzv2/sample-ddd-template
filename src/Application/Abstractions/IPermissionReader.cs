using Application.AccountApplication.Dtos;

namespace Application.Abstractions;

public interface IPermissionReader
{
    Task<List<ClaimDto>> ReadAsync(Guid userId, string claimType, CancellationToken cancellationToken);
}

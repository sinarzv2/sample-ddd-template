using Application.AccountApplication.Dtos;

namespace Application.Abstractions;

public interface IPermissionReader
{
    /// <summary>Reads distinct claims of the requested type from the user and their assigned roles.</summary>
    Task<List<ClaimDto>> ReadAsync(Guid userId, string claimType, CancellationToken cancellationToken);
}

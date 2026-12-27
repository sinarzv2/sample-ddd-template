namespace Application.Abstractions;

public interface IRequestPermissionLookup
{
    Task<bool> HasPermissionAsync(Guid userId, string permission, bool allowCaching,
        CancellationToken cancellationToken);
}

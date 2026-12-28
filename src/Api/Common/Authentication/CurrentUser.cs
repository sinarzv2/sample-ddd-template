using Application.Abstractions;

namespace Api.Common.Authentication;

internal interface IHttpScopedService;

internal sealed class CurrentUser : ICurrentUser, IHttpScopedService
{
    private readonly IHttpContextAccessor _accessor;

    public CurrentUser(IHttpContextAccessor accessor) => _accessor = accessor;

    public Guid? UserId => Guid.TryParse(_accessor.HttpContext?.User.Identity?.GetUserId(), out var id)
        ? id
        : null;

    public string? Name => _accessor.HttpContext?.User.Identity?.Name;
}

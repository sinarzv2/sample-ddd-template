using Application.Abstractions;
using Common.Utilities;

namespace Api.Common.Authentication;

internal sealed class HttpCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _accessor;

    public HttpCurrentUser(IHttpContextAccessor accessor) => _accessor = accessor;

    public Guid? UserId => Guid.TryParse(_accessor.HttpContext?.User.Identity?.GetUserId(), out var id)
        ? id
        : null;

    public string? Name => _accessor.HttpContext?.User.Identity?.Name;
}

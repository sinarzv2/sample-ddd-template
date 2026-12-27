using Api.Common.Authentication;
using Application.Abstractions;
using Common.Resources.Messages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SharedKernel.Results;

namespace Api.Filters;

internal sealed class PermissionAuthorizationFilter : IAsyncAuthorizationFilter
{
    private readonly IRequestPermissionLookup _permissions;
    private readonly PermissionAuthorizationOptions _options;
    private readonly ILogger<PermissionAuthorizationFilter> _logger;

    public PermissionAuthorizationFilter(IRequestPermissionLookup permissions, PermissionAuthorizationOptions options,
        ILogger<PermissionAuthorizationFilter> logger)
    {
        _permissions = permissions;
        _options = options;
        _logger = logger;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        foreach (var requirement in context.Filters.OfType<CustomAuthorizeAttribute>())
        {
            var identity = context.HttpContext.User.Identity;
            if (identity?.IsAuthenticated != true || !Guid.TryParse(identity.GetUserId(), out var userId))
            {
                context.Result = new ChallengeResult();
                return;
            }

            var cancellationToken = context.HttpContext.RequestAborted;
            var isAllowed = _options.UseTokenClaim
                ? identity.FindClaimByType(PermissionClaim.Type)?.Any(claim => claim.Value == requirement.Permission) == true
                : await CheckPermissionAsync(userId, requirement, cancellationToken);
            if (isAllowed)
                continue;

            var result = new FluentResult();
            result.AddError(Errors.AuthorizationFailed);
            context.Result = new JsonResult(result) { StatusCode = StatusCodes.Status403Forbidden };
            return;
        }
    }

    private async Task<bool> CheckPermissionAsync(Guid userId, CustomAuthorizeAttribute requirement,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _permissions.HasPermissionAsync(userId, requirement.Permission,
                requirement.AllowPermissionCaching, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError("Permission lookup failed ({ExceptionType}).", exception.GetType().Name);
            return false;
        }
    }
}

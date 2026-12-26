using Application.AccountApplication.Queries;
using Common.Constant;
using Common.Models;
using Common.Resources.Messages;
using Common.Utilities;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Api.Filters;

public class CustomAuthorizeAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly string _permission;
    public CustomAuthorizeAttribute(string permission)
    {
        _permission = permission;
    }


    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var identity = context.HttpContext.User.Identity;
        if (identity?.IsAuthenticated != true || !Guid.TryParse(identity.GetUserId(), out var userId))
        {
            context.Result = new ChallengeResult();
            return;
        }

        var services = context.HttpContext.RequestServices;
        var siteSettings = services.GetRequiredService<IOptionsSnapshot<SiteSettings>>().Value;
        if (siteSettings.UseTokenClaim)
        {
            if (identity.FindClaimByType(ConstantClaim.Permission)?.Any(claim => claim.Value == _permission) == true)
                return;

        }
        else
        {
            var cancellationToken = context.HttpContext.RequestAborted;
            try
            {
                var mediator = services.GetRequiredService<IMediator>();
                var permissions = await mediator.Send(new GetClaimsByTypeQuery
                {
                    Type = ConstantClaim.Permission,
                    UserId = userId
                }, cancellationToken);
                if (permissions.IsSuccess && permissions.Data?.Any(claim => claim.ClaimValue == _permission) == true)
                    return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                var logger = services.GetRequiredService<ILogger<CustomAuthorizeAttribute>>();
                logger.LogError("Permission lookup failed ({ExceptionType}).", exception.GetType().Name);
            }
        }

        var apiResult = new FluentResult();
        apiResult.AddError(Errors.AuthorizationFaild);
        context.Result = new JsonResult(apiResult) { StatusCode = StatusCodes.Status403Forbidden };
    }
}

using SharedKernel.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Api.Common;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Api.Filters;

public class FluentResultAttribute : ActionFilterAttribute, IAlwaysRunResultFilter
{
    public override void OnResultExecuting(ResultExecutingContext context)
    {
        var http = context.HttpContext;
        if (!ApiFailureResponses.IsApi(http) || http.Response.HasStarted)
            return;

        var value = context.Result switch
        {
            ObjectResult result => result.Value,
            JsonResult result => result.Value,
            _ => null
        };
        var status = (context.Result as IStatusCodeActionResult)?.StatusCode ??
            (value as ProblemDetails)?.Status ?? http.Response.StatusCode;
        if (status < 400)
            return;

        if (HttpMethods.IsHead(http.Request.Method))
        {
            context.Result = new StatusCodeResult(status);
            return;
        }

        http.Response.ContentLength = null;
        var failure = value is FluentResult { IsSuccess: false } existing
            ? existing
            : ApiFailureResponses.Create(ApiFailureResponses.ForStatusCode(status));
        context.Result = ApiFailureResponses.Json(status, failure);
    }
}

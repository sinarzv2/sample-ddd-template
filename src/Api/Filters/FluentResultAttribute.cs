using SharedKernel.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Common.Resources.Messages;

namespace Api.Filters;

public class FluentResultAttribute : ActionFilterAttribute, IAlwaysRunResultFilter
{
    public override void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: ValidationProblemDetails details } validationResult)
        {
            var result = new FluentResult<object>();
            result.AddError(Errors.InvalidRequest);
            context.Result = new JsonResult(result)
            {
                StatusCode = validationResult.StatusCode ?? details.Status ?? StatusCodes.Status400BadRequest
            };
        }

        base.OnResultExecuting(context);
    }
}

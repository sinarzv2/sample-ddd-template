using Asp.Versioning;
using Common.Resources.Messages;

namespace Api.Common;

internal sealed class ApiVersionProblemDetailsWriter : IProblemDetailsWriter
{
    public bool CanWrite(ProblemDetailsContext context) =>
        ApiFailureResponses.IsApi(context.HttpContext) && context.HttpContext.Response.StatusCode >= 400;

    public ValueTask WriteAsync(ProblemDetailsContext context)
    {
        var http = context.HttpContext;
        var message = MessageFor(context.ProblemDetails.Type) ?? ApiFailureResponses.ForStatusCode(http.Response.StatusCode);
        return new ValueTask(ApiFailureResponses.WriteAsync(http, ApiFailureResponses.Create(message)));
    }

    private static string? MessageFor(string? type) => type switch
    {
        _ when type == ProblemDetailsDefaults.Unsupported.Type => Errors.UnsupportedApiVersion,
        _ when type == ProblemDetailsDefaults.Invalid.Type => Errors.InvalidApiVersion,
        _ when type == ProblemDetailsDefaults.Ambiguous.Type => Errors.AmbiguousApiVersion,
        _ when type == ProblemDetailsDefaults.Unspecified.Type => Errors.ApiVersionRequired,
        _ => null
    };
}

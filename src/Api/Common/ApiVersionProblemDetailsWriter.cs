using Asp.Versioning;
using Common.Resources.Messages;
using Microsoft.AspNetCore.Mvc;

namespace Api.Common;

internal sealed class ApiVersionProblemDetailsWriter : IProblemDetailsWriter
{
    public bool CanWrite(ProblemDetailsContext context) => MessageFor(context.ProblemDetails.Type) is not null;

    public ValueTask WriteAsync(ProblemDetailsContext context)
    {
        var message = MessageFor(context.ProblemDetails.Type) ?? Errors.InvalidRequest;
        var problem = new ProblemDetails
        {
            Type = context.ProblemDetails.Type,
            Status = context.HttpContext.Response.StatusCode,
            Title = message,
            Detail = message
        };

        return new ValueTask(context.HttpContext.Response.WriteAsJsonAsync(problem, options: null,
            contentType: "application/problem+json", cancellationToken: context.HttpContext.RequestAborted));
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

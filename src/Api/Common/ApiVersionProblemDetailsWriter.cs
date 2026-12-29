using Asp.Versioning;
using Common.Resources.Messages;

namespace Api.Common;

internal sealed class ApiVersionProblemDetailsWriter(IApiVersionParser versionParser) : IProblemDetailsWriter
{
    public bool CanWrite(ProblemDetailsContext context) =>
        ApiFailureResponses.IsApi(context.HttpContext) && context.HttpContext.Response.StatusCode >= 400;

    public ValueTask WriteAsync(ProblemDetailsContext context)
    {
        var http = context.HttpContext;
        var type = context.ProblemDetails.Type;
        // A malformed URL segment can be reported as unspecified after the route constraint rejects it.
        if ((type == ProblemDetailsDefaults.Unspecified.Type || type == ProblemDetailsDefaults.Invalid.Type) &&
            HasMalformedUrlVersion(http.Request.Path))
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            type = null;
        }

        var message = MessageFor(type) ?? ApiFailureResponses.ForStatusCode(http.Response.StatusCode);
        return new ValueTask(ApiFailureResponses.WriteAsync(http, ApiFailureResponses.Create(message)));
    }

    private bool HasMalformedUrlVersion(PathString path)
    {
        if (!path.StartsWithSegments("/api", out var remaining))
            return false;

        var route = remaining.Value.AsSpan();
        if (!route.StartsWith("/v", StringComparison.OrdinalIgnoreCase))
            return false;

        var segment = route[2..];
        var slash = segment.IndexOf('/');
        return slash > 0 && !versionParser.TryParse(segment[..slash].ToString(), out _);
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

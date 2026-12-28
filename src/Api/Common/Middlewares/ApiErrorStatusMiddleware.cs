namespace Api.Common.Middlewares;

internal sealed class ApiErrorStatusMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);

        var response = context.Response;
        if (response.StatusCode >= 400 && response.ContentLength is null or 0 &&
            ApiFailureResponses.CanWriteBody(context))
        {
            await ApiFailureResponses.WriteAsync(context,
                ApiFailureResponses.Create(ApiFailureResponses.ForStatusCode(response.StatusCode)));
        }
    }
}

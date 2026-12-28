using Application.Common.Exceptions;
using SharedKernel.Results;
using Common.Resources.Messages;
using Microsoft.AspNetCore.Authentication;
using Microsoft.IdentityModel.Tokens;

namespace Api.Common.Middlewares;

public static class CustomExceptionHandlerMiddlewareExtensions
{
    public static void UseCustomExceptionHandler(this IApplicationBuilder app)
    {
        app.UseMiddleware<CustomExceptionHandlerMiddleware>();
    }
}

public static class CustomExceptionHandlerMiddlewareExtention
{
    public static void UseCustomExceptionHandler(IApplicationBuilder app) =>
        CustomExceptionHandlerMiddlewareExtensions.UseCustomExceptionHandler(app);
}

public class CustomExceptionHandlerMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<CustomExceptionHandlerMiddleware> _logger;
    public CustomExceptionHandlerMiddleware(RequestDelegate next,
        IWebHostEnvironment env,
        ILogger<CustomExceptionHandlerMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }


    public async Task Invoke(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception exception) when (ApiFailureResponses.IsApi(context) && !context.Response.HasStarted)
        {
            context.Response.ContentLength = null;
            context.Response.ContentType = null;
            if (exception is not MultipleMessageException)
                _logger.LogError(exception, "An exception occurred while processing the request.");

            if (exception is SecurityTokenExpiredException or UnauthorizedAccessException)
            {
                await context.ChallengeAsync();
                return;
            }

            var result = new FluentResult();
            if (exception is MultipleMessageException validationException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                result.AddErrors(validationException.Messages);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                result.AddError(Errors.UnexpectedError);
            }

            await ApiFailureResponses.WriteAsync(context, result);
        }
    }
}

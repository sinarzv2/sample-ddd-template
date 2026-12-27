using Application.Common.Exceptions;
using SharedKernel.Results;
using Common.Resources.Messages;
using Microsoft.AspNetCore.Authentication;
using Microsoft.IdentityModel.Tokens;

namespace Api.Common.Middlewares;

public static class CustomExceptionHandlerMiddlewareExtention
{
    public static void UseCustomExceptionHandler(this IApplicationBuilder app)
    {
        app.UseMiddleware<CustomExceptionHandlerMiddleware>();
    }
}
public class CustomExceptionHandlerMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<CustomExceptionHandlerMiddleware> _logger;
    private readonly IWebHostEnvironment _env;
    public CustomExceptionHandlerMiddleware(RequestDelegate next,
        IWebHostEnvironment env,
        ILogger<CustomExceptionHandlerMiddleware> logger)
    {
        _next = next;
        _env = env;
        _logger = logger;
    }


    public async Task Invoke(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception exception)
        {
            if (context.Response.HasStarted)
                throw;

            context.Response.Clear();
            if (exception is not MultiplyMessageException)
                _logger.LogError(exception, "An exception occurred while processing the request.");

            if (exception is SecurityTokenExpiredException or UnauthorizedAccessException)
            {
                await context.ChallengeAsync();
                return;
            }

            var result = new FluentResult();
            if (exception is MultiplyMessageException validationException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                result.AddErrors(validationException.Messages);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                result.AddError(_env.IsDevelopment() ? exception.ToString() : Errors.UnexpectedError);
            }

            await context.Response.WriteAsJsonAsync(result);
        }
    }
}

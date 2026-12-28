using System.Text.Json;
using Application.Accounts.Refresh;
using Common.Resources;
using Common.Resources.Messages;
using Microsoft.AspNetCore.Mvc;
using SharedKernel.Results;

namespace Api.Common;

internal static class ApiFailureResponses
{
    public static IActionResult InvalidModelState(ActionContext context)
    {
        var bindingErrors = context.ModelState.Values.SelectMany(entry => entry.Errors).ToArray();
        if (bindingErrors.Any(error => error.Exception is JsonException))
            return BadRequest(Errors.InvalidJson);
        if (bindingErrors.Any(error => error.ErrorMessage == Errors.RequestBodyRequired))
            return BadRequest(Errors.RequestBodyRequired);

        var result = new FluentResult();
        foreach (var (key, entry) in context.ModelState)
        {
            if (entry.Errors.Count == 0)
                continue;

            var displayName = key switch
            {
                nameof(RefreshTokenCommand.AccessToken) => DataDictionary.AccessToken,
                nameof(RefreshTokenCommand.RefreshToken) => DataDictionary.RefreshToken,
                _ => null
            };
            result.AddError(displayName is not null && entry.Errors.All(error => error.Exception is null)
                ? string.Format(Validations.Required, displayName)
                : Errors.InvalidRequest);
        }

        if (result.IsSuccess)
            result.AddError(Errors.InvalidRequest);

        return Json(StatusCodes.Status400BadRequest, result);
    }

    private static JsonResult BadRequest(string message)
        => Json(StatusCodes.Status400BadRequest, Create(message));

    public static bool IsApi(HttpContext context) => context.Request.Path.StartsWithSegments("/api");

    public static bool CanWriteBody(HttpContext context) =>
        !context.Response.HasStarted &&
        !HttpMethods.IsHead(context.Request.Method) &&
        context.Response.StatusCode is not (StatusCodes.Status204NoContent or StatusCodes.Status304NotModified);

    public static FluentResult Create(string message)
    {
        var result = new FluentResult();
        result.AddError(message);
        return result;
    }

    public static JsonResult Json(int status, FluentResult result) =>
        new(result) { StatusCode = status, ContentType = "application/json" };

    public static Task WriteAsync(HttpContext context, FluentResult result)
    {
        if (!CanWriteBody(context))
            return Task.CompletedTask;

        context.Response.ContentLength = null;
        return context.Response.WriteAsJsonAsync(result, cancellationToken: context.RequestAborted);
    }

    public static string ForStatusCode(int statusCode) => statusCode switch
    {
        StatusCodes.Status401Unauthorized => Errors.YouAreNotLoggedIn,
        StatusCodes.Status403Forbidden => Errors.AuthorizationFailed,
        StatusCodes.Status404NotFound => Errors.RouteNotFound,
        StatusCodes.Status405MethodNotAllowed => Errors.MethodNotAllowed,
        StatusCodes.Status415UnsupportedMediaType => Errors.UnsupportedMediaType,
        >= StatusCodes.Status500InternalServerError => Errors.UnexpectedError,
        _ => Errors.InvalidRequest
    };
}

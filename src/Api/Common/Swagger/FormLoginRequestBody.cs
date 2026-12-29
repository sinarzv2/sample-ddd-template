using Api.Controllers.V1;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Api.Common.Swagger;

internal sealed class FormLoginRequestBody : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType == typeof(AccountController) &&
            context.MethodInfo.Name == nameof(AccountController.Login) &&
            operation.RequestBody is OpenApiRequestBody { Content: { } content } &&
            content.TryGetValue("multipart/form-data", out var form))
        {
            // Swagger UI's password flow submits the same fields as a URL-encoded form.
            content.TryAdd("application/x-www-form-urlencoded", new OpenApiMediaType { Schema = form.Schema });
        }
    }
}

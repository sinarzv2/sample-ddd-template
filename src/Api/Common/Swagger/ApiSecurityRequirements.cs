using Api.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Api.Common.Swagger;

internal sealed class ApiSecurityRequirements : IOperationFilter
{
    internal const string FormLoginScheme = "Bearer";
    internal const string BearerTokenScheme = "BearerToken";

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        var requiresAuthorization = metadata.OfType<CustomAuthorizeAttribute>().Any()
            || (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any());
        if (!requiresAuthorization)
            return;

        operation.Security =
        [
            new() { [new OpenApiSecuritySchemeReference(FormLoginScheme, context.Document)] = [] },
            new() { [new OpenApiSecuritySchemeReference(BearerTokenScheme, context.Document)] = [] }
        ];
    }
}

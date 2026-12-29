using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Api.Common.Swagger;

public class RemoveVersionParameters : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        // Remove version parameter from all Operations
        if (operation.Parameters is { } parameters &&
            parameters.SingleOrDefault(p => p.Name == "version") is { } versionParameter)
            parameters.Remove(versionParameter);
    }
}

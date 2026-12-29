using Microsoft.OpenApi;
using SharedKernel.Results;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Api.Common.Swagger;

internal sealed class FluentResultSchema : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is OpenApiSchema result && typeof(FluentResult).IsAssignableFrom(context.Type))
            (result.Required ??= new HashSet<string>()).UnionWith(["isSuccess", "successes", "errors"]);
    }
}

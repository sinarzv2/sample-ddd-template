using Microsoft.OpenApi.Models;
using SharedKernel.Results;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Api.Common.Swagger;

internal sealed class FluentResultSchema : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (typeof(FluentResult).IsAssignableFrom(context.Type))
            schema.Required.UnionWith(["isSuccess", "successes", "errors"]);
    }
}

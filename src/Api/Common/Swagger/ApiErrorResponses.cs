using Api.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.OpenApi.Models;
using SharedKernel.Results;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Api.Common.Swagger;

internal sealed class ApiErrorResponses : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var schema = context.SchemaGenerator.GenerateSchema(typeof(FluentResult), context.SchemaRepository);
        foreach (var (status, response) in operation.Responses.ToArray())
        {
            if (int.TryParse(status, out var code) && code >= 400)
                SetContent(response);
        }

        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        var permissionRequired = metadata.OfType<CustomAuthorizeAttribute>().Any();
        if (permissionRequired || metadata.OfType<IAuthorizeData>().Any())
            Add("401", "Unauthorized").Headers["WWW-Authenticate"] = new OpenApiHeader
            {
                Schema = new OpenApiSchema { Type = "string" }
            };
        if (permissionRequired)
            Add("403", "Forbidden");
        if (context.ApiDescription.ParameterDescriptions.Any(p => p.Source == BindingSource.Body))
            Add("415", "Unsupported Media Type");
        Add("500", "Internal Server Error");

        OpenApiResponse Add(string status, string description)
        {
            var response = new OpenApiResponse { Description = description };
            SetContent(response);
            operation.Responses[status] = response;
            return response;
        }

        void SetContent(OpenApiResponse response)
        {
            response.Content.Clear();
            response.Content["application/json"] = new OpenApiMediaType { Schema = schema };
        }
    }
}

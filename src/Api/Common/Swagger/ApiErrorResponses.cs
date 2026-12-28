using Api.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.WebUtilities;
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
            Add(StatusCodes.Status401Unauthorized).Headers["WWW-Authenticate"] = new OpenApiHeader
            {
                Schema = new OpenApiSchema { Type = "string" }
            };
        if (permissionRequired)
            Add(StatusCodes.Status403Forbidden);
        if (context.ApiDescription.ParameterDescriptions.Any(p => p.Source == BindingSource.Body))
            Add(StatusCodes.Status415UnsupportedMediaType);
        Add(StatusCodes.Status500InternalServerError);

        OpenApiResponse Add(int status)
        {
            var response = new OpenApiResponse { Description = ReasonPhrases.GetReasonPhrase(status) };
            SetContent(response);
            operation.Responses[status.ToString(System.Globalization.CultureInfo.InvariantCulture)] = response;
            return response;
        }

        void SetContent(OpenApiResponse response)
        {
            response.Content.Clear();
            response.Content["application/json"] = new OpenApiMediaType { Schema = schema };
        }
    }
}

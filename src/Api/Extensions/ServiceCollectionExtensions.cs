using Api.Common.Authentication;
using Api.Common.Swagger;
using Application.Registration;
using Infrastructure.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Reflection;
using System.Text;
using Asp.Versioning;
using Scrutor;

namespace Api.Extensions;

public static class ServiceCollectionExtensions
{
    public static void AddApiCurrentUser(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.Scan(scan => scan.FromAssemblies(typeof(ServiceCollectionExtensions).Assembly)
            .AddClasses(classes => classes.AssignableTo<IHttpScopedService>()
                .Where(type => ServiceConvention.RequireMatchingInterface(type, typeof(IHttpScopedService))),
                publicOnly: false)
            .UsingRegistrationStrategy(RegistrationStrategy.Throw)
            .AsMatchingInterface()
            .WithScopedLifetime());
    }

    public static void AddJwtAuthentication(this IServiceCollection service, JwtSettings jwtSettings)
    {
        service.AddAuthentication(option =>
        {
            option.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            option.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
            option.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        }).AddJwtBearer(options =>
        {
            var secretkey = Encoding.UTF8.GetBytes(jwtSettings.SecretKey);
            var encryptKey = Convert.FromBase64String(jwtSettings.EncryptKey);

            var validationParameters = new TokenValidationParameters
            {
                ClockSkew = TimeSpan.Zero,
                RequireSignedTokens = true,

                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(secretkey),

                RequireExpirationTime = true,
                ValidateLifetime = true,

                ValidateAudience = true,
                ValidAudience = jwtSettings.Audience,

                ValidateIssuer = true,
                ValidIssuer = jwtSettings.Issuer,

                TokenDecryptionKey = new SymmetricSecurityKey(encryptKey)
            };

            options.RequireHttpsMetadata = false;
            options.IncludeErrorDetails = false;
            options.SaveToken = true;
            options.TokenValidationParameters = validationParameters;
        });
    }
    public static void AddSwagger(this IServiceCollection services, SiteSettings siteSettings)
    {
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Version = "v1", Title = "Version 1" });
            options.SwaggerDoc("v2", new OpenApiInfo
            {
                Version = "v2",
                Title = "Version 2",
                Description = "V2 is the default for unversioned /api routes. The documented /api/v2 routes pin the contract. Authorize with a bearer token or obtain one through the V1 form login."
            });

            options.IgnoreObsoleteActions();
            options.IgnoreObsoleteProperties();

            options.EnableAnnotations();


            options.AddSecurityDefinition(ApiSecurityRequirements.FormLoginScheme, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OAuth2,
                Description = "Obtain a bearer token using the V1 form login.",
                Flows = new OpenApiOAuthFlows
                {
                    Password = new OpenApiOAuthFlow
                    {
                        TokenUrl = new Uri(siteSettings.LoginUrl, UriKind.Relative),
                        Scopes = new Dictionary<string, string>()
                    }
                }
            });

            options.AddSecurityDefinition(ApiSecurityRequirements.BearerTokenScheme, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            });


            options.OperationFilter<RemoveVersionParameters>();
            options.OperationFilter<FormLoginRequestBody>();
            options.OperationFilter<ApiSecurityRequirements>();
            options.OperationFilter<ApiErrorResponses>();
            options.SchemaFilter<FluentResultSchema>();

            options.DocumentFilter<SetVersionInPaths>();


            options.DocInclusionPredicate((docName, apiDesc) =>
            {
                // Publish canonical versioned URLs. The default-version aliases use the same operations.
                if (apiDesc.RelativePath?.StartsWith("api/v{version}", StringComparison.OrdinalIgnoreCase) != true ||
                    !apiDesc.TryGetMethodInfo(out MethodInfo methodInfo))
                    return false;

                var versions = methodInfo?.DeclaringType?
                    .GetCustomAttributes<ApiVersionAttribute>(true)
                    .SelectMany(attr => attr.Versions);

                return (versions ?? Array.Empty<ApiVersion>()).Any(v => $"v{v}" == docName);
            });
        });
    }
}

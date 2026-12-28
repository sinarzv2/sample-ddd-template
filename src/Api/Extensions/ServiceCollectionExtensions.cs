using Api.Common.Authentication;
using Api.Common.Swagger;
using Application.Abstractions;
using SharedKernel.Results;
using Infrastructure.Configuration;
using Common.Resources.Messages;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Reflection;
using System.Text;
using Asp.Versioning;

namespace Api.Extensions;

public static class ServiceCollectionExtensions
{
    public static void AddApiCurrentUser(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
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
            // Invalid bearer credentials leave public endpoints available to anonymous callers.
            options.Events = new JwtBearerEvents
            {
                OnChallenge = context =>
                {
                    context.HandleResponse();
                    if (context.Response.HasStarted)
                        return Task.CompletedTask;

                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;
                    var apiResult = new FluentResult();
                    apiResult.AddError(Errors.YouAreNotLoggedIn);
                    return context.Response.WriteAsJsonAsync(apiResult);
                },
                OnForbidden = context =>
                {
                    if (context.Response.HasStarted)
                        return Task.CompletedTask;

                    var apiResult = new FluentResult();
                    apiResult.AddError(Errors.AuthorizationFailed);
                    return context.Response.WriteAsJsonAsync(apiResult);
                }
            };
        });
    }
    public static void AddSwagger(this IServiceCollection services, SiteSettings siteSettings)
    {
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo() { Version = "v1", Title = " Version1" });
            options.SwaggerDoc("v2", new OpenApiInfo() { Version = "v2", Title = " Version2" });

            options.IgnoreObsoleteActions();
            options.IgnoreObsoleteProperties();

            options.EnableAnnotations();


            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OAuth2,
                Flows = new OpenApiOAuthFlows()
                {
                    Password = new OpenApiOAuthFlow()
                    {
                        TokenUrl = new Uri(siteSettings.LoginUrl, UriKind.Relative)
                    }
                }
            });

            options.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                { new OpenApiSecurityScheme()
                {
                    Reference = new OpenApiReference(){Type = ReferenceType.SecurityScheme,Id = "Bearer"}
                }, new string[] { } }
            });


            options.OperationFilter<RemoveVersionParameters>();

            options.DocumentFilter<SetVersionInPaths>();


            options.DocInclusionPredicate((docName, apiDesc) =>
            {
                if (!apiDesc.TryGetMethodInfo(out MethodInfo methodInfo)) return false;

                var versions = methodInfo?.DeclaringType?
                    .GetCustomAttributes<ApiVersionAttribute>(true)
                    .SelectMany(attr => attr.Versions);

                return (versions ?? Array.Empty<ApiVersion>()).Any(v => $"v{v}" == docName);
            });
        });
    }
}

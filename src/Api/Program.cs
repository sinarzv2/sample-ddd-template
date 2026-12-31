using Api.Common;
using Api.Common.Authentication;
using Api.Common.Middlewares;
using Api.Common.Startup;
using Api.Extensions;
using Api.Filters;
using Application;
using Asp.Versioning;
using Autofac.Extensions.DependencyInjection;
using Common.Resources.Messages;
using Infrastructure.Configuration;
using Infrastructure;

if (ProvisioningCommands.IsCommand(args))
    return await ProvisioningCommands.RunAsync(args);

var builder = WebApplication.CreateBuilder(args);
var siteSettings = StartupSettings.Read(builder.Configuration);

builder.Host.UseCustomSerilog();

builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());

builder.Services.Configure<SiteSettings>(options =>
{
    options.JwtSettings = siteSettings.JwtSettings;
    options.IdentitySettings = siteSettings.IdentitySettings;
    options.RedisSettings = siteSettings.RedisSettings;
    options.LoginUrl = siteSettings.LoginUrl;
    options.UseTokenClaim = siteSettings.UseTokenClaim;
});

builder.Services.AddApplication();
builder.Services.AddApiCurrentUser();
builder.Services.AddApiTelemetry(builder.Configuration);
builder.Services.AddInfrastructurePersistence(builder.Configuration.GetConnectionString("SqlServer"));
if (StartupSettings.ReadOutboxDispatcherEnabled(builder.Configuration))
    builder.Services.AddInfrastructureOutboxDispatcher();
builder.Services.AddInfrastructureIdentity(siteSettings.IdentitySettings);
builder.Services.AddInfrastructureDistributedCache(siteSettings.RedisSettings);
var (permissionCache, permissionRedis) = StartupSettings.ReadPermissionCache(builder.Configuration, siteSettings.RedisSettings);
builder.Services.AddInfrastructurePermissionCache(permissionCache, permissionRedis, builder.Environment);
builder.Services.AddInfrastructurePermissionLookup();

builder.Services.AddSingleton(new PermissionAuthorizationOptions(siteSettings.UseTokenClaim));
builder.Services.AddScoped<PermissionAuthorizationFilter>();
builder.Services.AddProblemDetails();
builder.Services.AddControllers(options =>
    {
        options.Filters.AddService<PermissionAuthorizationFilter>();
        options.Filters.Add<FluentResultAttribute>();
        options.ModelBindingMessageProvider.SetMissingRequestBodyRequiredValueAccessor(() => Errors.RequestBodyRequired);
    })
    .AddJsonOptions(options => options.AllowInputFormatterExceptionMessages = false)
    .ConfigureApiBehaviorOptions(options =>
    {
        var defaultFactory = options.InvalidModelStateResponseFactory;
        options.InvalidModelStateResponseFactory = context => ApiFailureResponses.IsApi(context.HttpContext)
            ? ApiFailureResponses.InvalidModelState(context)
            : defaultFactory(context);
    });

builder.Services.Configure<RequestLocalizationOptions>(options => options
    .SetDefaultCulture("en-US")
    .AddSupportedCultures("fa-IR", "en-US")
    .AddSupportedUICultures("fa-IR", "en-US"));

builder.Services.AddJwtAuthentication(siteSettings.JwtSettings);

builder.Services.AddSwagger(siteSettings);

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(2);
    options.ApiVersionReader = ApiVersionReader.Combine(new QueryStringApiVersionReader(), new UrlSegmentApiVersionReader());
}).AddMvc().AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});
// Install after versioning registers its writers and before the default writers can handle a response.
builder.Services.Insert(0, ServiceDescriptor.Singleton<IProblemDetailsWriter, ApiVersionProblemDetailsWriter>());

var app = builder.Build();

app.UseRequestLocalization();
app.UseWhen(ApiFailureResponses.IsApi, api => api.UseMiddleware<ApiErrorStatusMiddleware>());
app.UseCustomExceptionHandler();

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthentication();

app.UseAuthorization();

app.UseSwaggerAndUi();

app.MapControllers();

await app.RunAsync();
return 0;

public partial class Program { }

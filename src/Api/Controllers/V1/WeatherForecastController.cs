using Api.Filters;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers.V1;

[ApiVersion("1")]
public class WeatherForecastController : BaseV1Controller
{
    private readonly ILogger<WeatherForecastController> _logger;

    public WeatherForecastController(ILogger<WeatherForecastController> logger)
    {
        _logger = logger;
    }

    [HttpGet(Name = "GetWeatherForecast")]

    [CustomAuthorize("WeatherForecast.Get", AllowPermissionCaching = true)]
    public IEnumerable<WeatherForecast> Get() => WeatherForecastSample.Create();
}

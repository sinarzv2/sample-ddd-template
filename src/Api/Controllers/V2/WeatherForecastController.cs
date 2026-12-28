using Api.Filters;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using SharedKernel.Results;

namespace Api.Controllers.V2;

[ApiVersion("2")]
public class WeatherForecastController : BaseV2Controller
{
    [HttpGet]
    [CustomAuthorize("WeatherForecast.Get", AllowPermissionCaching = true)]
    public ActionResult<FluentResult<WeatherForecast[]>> Get()
    {
        var result = new FluentResult<WeatherForecast[]>();
        result.SetData(WeatherForecastSample.Create());
        return Ok(result);
    }
}

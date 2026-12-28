using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers.V2;

[Route("api/[controller]")]
[Route(ConstantRoute.VersionedController)]
[Produces("application/json")]
public abstract class BaseV2Controller : BaseController
{
}

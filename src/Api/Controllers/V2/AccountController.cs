using Api.Filters;
using Application.Accounts.ChangePassword;
using Application.Accounts.Dtos;
using Application.Accounts.Login;
using Application.Accounts.Refresh;
using Application.Accounts.Register;
using Application.Accounts.Revoke;
using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharedKernel.Results;
using Swashbuckle.AspNetCore.Annotations;

namespace Api.Controllers.V2;

[ApiVersion("2")]
[ProducesResponseType<FluentResult>(StatusCodes.Status400BadRequest)]
public class AccountController(IMediator mediator) : BaseV2Controller
{
    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Register user")]
    [ProducesResponseType<FluentResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult>> Register(RegisterUserCommand request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(request, cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }

    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Login with JSON credentials")]
    [ProducesResponseType<FluentResult<TokenDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult<TokenDto>>> Login(LoginCommand request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(request, cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }

    [HttpPost(ConstantRoute.Action)]
    [Authorize]
    [SwaggerOperation("Change Password")]
    [ProducesResponseType<FluentResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult>> ChangePassword(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(request, cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }

    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Refresh Token")]
    [ProducesResponseType<FluentResult<TokenDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult<TokenDto>>> Refresh(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(request, cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }

    [HttpPost($"{ConstantRoute.Action}/{{userid}}")]
    [CustomAuthorize("Account.Revoke")]
    [SwaggerOperation("Revoke Token")]
    [ProducesResponseType<FluentResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult>> Revoke([FromRoute] Guid userid, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new RevokeTokenCommand(userid), cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }
}

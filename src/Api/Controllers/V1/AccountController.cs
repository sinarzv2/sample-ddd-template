using Application.Accounts.Login;
using Application.Accounts.Register;
using Application.Accounts.Refresh;
using Application.Accounts.Revoke;
using Application.Accounts.ChangePassword;
using Application.Accounts.Dtos;
using Api.Filters;
using Asp.Versioning;
using Api.Controllers;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using SharedKernel.Results;

namespace Api.Controllers.V1;

[ApiVersion("1")]
[ProducesResponseType<FluentResult>(StatusCodes.Status400BadRequest)]
public class AccountController : BaseV1Controller
{
    private readonly IMediator _mediator;

    public AccountController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Register user")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Register(RegisterUserCommand registerRequest, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(registerRequest, cancellationToken);
        if (!result.IsSuccess)
            return BadRequest(result);
        return NoContent();
    }

    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Login")]
    [ProducesResponseType<TokenDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Login([FromForm] LoginCommand request, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(request, cancellationToken);
        if (!result.IsSuccess)
            return BadRequest(result);
        return Ok(result.Data);
    }

    [HttpPost(ConstantRoute.Action)]
    [Authorize]
    [SwaggerOperation("Change Password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangePassword(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(request, cancellationToken);
        if (!result.IsSuccess)
            return BadRequest(result);
        return NoContent();
    }

    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Refresh Token")]
    [ProducesResponseType<FluentResult<TokenDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(request, cancellationToken);
        if (!result.IsSuccess)
            return BadRequest(result);
        return Ok(result);
    }

    [HttpPost($"{ConstantRoute.Action}/{{userid}}")]
    [CustomAuthorize("Account.Revoke")]
    [SwaggerOperation("Revoke Token")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Revoke([FromRoute] Guid userid, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new RevokeTokenCommand(userid), cancellationToken);
        if (!result.IsSuccess)
            return BadRequest(result);
        return NoContent();
    }
}

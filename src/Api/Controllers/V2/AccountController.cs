using Api.Filters;
using Application.Accounts.ChangePassword;
using Application.Accounts.Dtos;
using Application.Accounts.Login;
using Application.Accounts.Refresh;
using Application.Accounts.Register;
using Application.Accounts.Revoke;
using Asp.Versioning;
using Application.Abstractions.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharedKernel.Results;
using Swashbuckle.AspNetCore.Annotations;

namespace Api.Controllers.V2;

[ApiVersion("2")]
[ProducesResponseType<FluentResult>(StatusCodes.Status400BadRequest)]
public class AccountController(
    ICommandHandler<RegisterUserCommand> registerHandler,
    ICommandHandler<LoginCommand, TokenDto> loginHandler,
    ICommandHandler<ChangePasswordCommand> changePasswordHandler,
    ICommandHandler<RefreshTokenCommand, TokenDto> refreshHandler,
    ICommandHandler<RevokeTokenCommand> revokeHandler) : BaseV2Controller
{
    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Register user")]
    [ProducesResponseType<FluentResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult>> Register(RegisterUserCommand request, CancellationToken cancellationToken)
    {
        var result = await registerHandler.Handle(request, cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }

    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Login with JSON credentials")]
    [ProducesResponseType<FluentResult<TokenDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult<TokenDto>>> Login(LoginCommand request, CancellationToken cancellationToken)
    {
        var result = await loginHandler.Handle(request, cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }

    [HttpPost(ConstantRoute.Action)]
    [Authorize]
    [SwaggerOperation("Change Password")]
    [ProducesResponseType<FluentResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult>> ChangePassword(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        var result = await changePasswordHandler.Handle(request, cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }

    [HttpPost(ConstantRoute.Action)]
    [SwaggerOperation("Refresh Token")]
    [ProducesResponseType<FluentResult<TokenDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult<TokenDto>>> Refresh(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var result = await refreshHandler.Handle(request, cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }

    [HttpPost($"{ConstantRoute.Action}/{{userid}}")]
    [CustomAuthorize("Account.Revoke")]
    [SwaggerOperation("Revoke Token")]
    [ProducesResponseType<FluentResult>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FluentResult>> Revoke([FromRoute] Guid userid, CancellationToken cancellationToken)
    {
        var result = await revokeHandler.Handle(new RevokeTokenCommand(userid), cancellationToken);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }
}

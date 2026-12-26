using Application.AccountApplication.Dtos;
using Application.Common.JwtServices;
using Common.Models;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Domain.SeedWork;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;

namespace Application.AccountApplication.Commands;

public class RefreshTokenCommandHandler : ICommandHandler<RefreshTokenCommand, TokenDto>
{
    private readonly IJwtService _jwtService;
    private readonly UserManager<User> _userManager;

    public RefreshTokenCommandHandler(IJwtService jwtService, UserManager<User> userManager)
    {
        _jwtService = jwtService;
        _userManager = userManager;
    }

    public async Task<FluentResult<TokenDto>> Handle(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult<TokenDto>();
        var principal = _jwtService.GetPrincipalFromExpiredToken(request.AccessToken);
        if (!principal.IsSuccess)
        {
            result.AddErrors(principal.Errors);
            return result;
        }
        var userIdClaim = principal.Data.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId) || userId == Guid.Empty)
        {
            result.AddError(Errors.InvalidToken);
            return result;
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive ||
            user.RefreshToken?.IsValid(request.RefreshToken, DateTime.UtcNow) != true ||
            await _userManager.IsLockedOutAsync(user))
        {
            result.AddError(Errors.InvalidRefreshToken);
            return result;
        }
        var tokenModel = await _jwtService.GenerateAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        var refreshToken = user.SetNewRefreshToken(DateTime.UtcNow);

        // Identity checks and advances the user's concurrency stamp in the same write as rotation.
        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            result.AddError(Errors.InvalidRefreshToken);
            return result;
        }

        tokenModel.RefreshToken = refreshToken;
        result.SetData(tokenModel);
        return result;
    }
}

using Application.AccountApplication.Dtos;
using Application.Common.JwtServices;
using Common.Models;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Domain.SeedWork;
using Microsoft.AspNetCore.Identity;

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
        var user = await _userManager.FindByNameAsync(principal.Data.Identity?.Name!);
        if (user is null || !user.IsActive || user.RefreshToken.Token != request.RefreshToken ||
            user.RefreshToken.ExpiryTime <= DateTime.Now || await _userManager.IsLockedOutAsync(user))
        {
            result.AddError(Errors.InvalidRefreshToken);
            return result;
        }
        var tokenModel = await _jwtService.GenerateAsync(user);
        var refreshTokenResult = user.SetNewRefreshToken();
        if (!refreshTokenResult.IsSuccess)
        {
            result.AddErrors(refreshTokenResult.Errors);
            return result;
        }

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            result.AddError(Errors.InvalidRefreshToken);
            return result;
        }

        tokenModel.RefreshToken = user.RefreshToken.Token;
        result.SetData(tokenModel);
        return result;
    }
}

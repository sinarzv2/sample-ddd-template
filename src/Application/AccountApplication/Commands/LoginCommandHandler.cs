
using Application.AccountApplication.Dtos;
using Application.Common.JwtServices;
using Common.Models;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Domain.SeedWork;
using Microsoft.AspNetCore.Identity;

namespace Application.AccountApplication.Commands;

public class LoginCommandHandler : ICommandHandler<LoginCommand, TokenDto>
{
    private readonly UserManager<User> _userManager;
    private readonly SignInManager<User> _signInManager;
    private readonly IJwtService _jwtService;

    public LoginCommandHandler(UserManager<User> userManager, SignInManager<User> signInManager, IJwtService jwtService)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _jwtService = jwtService;
    }

    public async Task<FluentResult<TokenDto>> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult<TokenDto>();
        var user = await _userManager.FindByNameAsync(request.UserName!);
        if (user is null || !user.IsActive)
        {
            result.AddError(Errors.InvalidUsernameOrPassword);
            return result;
        }

        var signIn = await _signInManager.CheckPasswordSignInAsync(user, request.Password!, lockoutOnFailure: true);
        if (!signIn.Succeeded)
        {
            result.AddError(Errors.InvalidUsernameOrPassword);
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
            result.AddError(Errors.InvalidUsernameOrPassword);
            return result;
        }

        tokenModel.RefreshToken = user.RefreshToken.Token;
        result.SetData(tokenModel);
        return result;
    }
}

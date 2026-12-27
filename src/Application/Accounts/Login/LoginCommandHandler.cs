using Application.Accounts.Dtos;

using Application.Abstractions;
using SharedKernel.Results;
using Common.Resources.Messages;
using Application.Abstractions.Messaging;

namespace Application.Accounts.Login;

public class LoginCommandHandler : ICommandHandler<LoginCommand, TokenDto>
{
    private readonly IAccountSessions _accounts;
    private readonly ITokenIssuer _tokens;

    public LoginCommandHandler(IAccountSessions accounts, ITokenIssuer tokens)
    {
        _accounts = accounts;
        _tokens = tokens;
    }

    public async Task<FluentResult<TokenDto>> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult<TokenDto>();
        var user = await _accounts.FindByUsernameAsync(request.UserName!);
        if (user is null || !user.IsActive)
        {
            result.AddError(Errors.InvalidUsernameOrPassword);
            return result;
        }

        if (!await _accounts.CheckPasswordAsync(user, request.Password!))
        {
            result.AddError(Errors.InvalidUsernameOrPassword);
            return result;
        }

        var tokenModel = await _tokens.GenerateAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        var refreshToken = user.SetNewRefreshToken(DateTime.UtcNow);
        var update = await _accounts.SaveRefreshSessionAsync(user);
        if (!update.IsSuccess)
        {
            result.AddError(Errors.InvalidUsernameOrPassword);
            return result;
        }

        tokenModel.RefreshToken = refreshToken;
        result.SetData(tokenModel);
        return result;
    }
}

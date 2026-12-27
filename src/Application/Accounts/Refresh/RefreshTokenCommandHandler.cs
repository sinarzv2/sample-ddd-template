using Application.Accounts.Dtos;
using Application.Abstractions;
using SharedKernel.Results;
using Common.Resources.Messages;
using Application.Abstractions.Messaging;

namespace Application.Accounts.Refresh;

public class RefreshTokenCommandHandler : ICommandHandler<RefreshTokenCommand, TokenDto>
{
    private readonly ITokenIssuer _tokens;
    private readonly IAccountSessions _accounts;

    public RefreshTokenCommandHandler(ITokenIssuer tokens, IAccountSessions accounts)
    {
        _tokens = tokens;
        _accounts = accounts;
    }

    public async Task<FluentResult<TokenDto>> Handle(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var result = new FluentResult<TokenDto>();
        var subject = _tokens.GetRefreshSubject(request.AccessToken);
        if (!subject.IsSuccess)
        {
            result.AddErrors(subject.Errors);
            return result;
        }

        var user = await _accounts.FindByIdAsync(subject.Data);
        if (user is null || !user.IsActive ||
            user.RefreshToken?.IsValid(request.RefreshToken, DateTime.UtcNow) != true ||
            await _accounts.IsLockedOutAsync(user))
        {
            result.AddError(Errors.InvalidRefreshToken);
            return result;
        }
        var tokenModel = await _tokens.GenerateAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        var refreshToken = user.SetNewRefreshToken(DateTime.UtcNow);

        // Identity checks and advances the user's concurrency stamp in the same write as rotation.
        var update = await _accounts.SaveRefreshSessionAsync(user);
        if (!update.IsSuccess)
        {
            result.AddError(Errors.InvalidRefreshToken);
            return result;
        }

        tokenModel.RefreshToken = refreshToken;
        result.SetData(tokenModel);
        return result;
    }
}

using Application.Accounts.Dtos;
using Application.Abstractions;
using SharedKernel.Results;
using Infrastructure.Configuration;
using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Infrastructure.Identity.Persistence;
using Infrastructure.Registration;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace Infrastructure.Identity;

internal sealed class TokenIssuer : ITokenIssuer, IIdentityScopedService
{
    private readonly SignInManager<IdentityUserRecord> _signInManager;
    private readonly SiteSettings _siteSettings;
    public TokenIssuer(IOptionsSnapshot<SiteSettings> siteSetting, SignInManager<IdentityUserRecord> signInManager)
    {
        _signInManager = signInManager;
        _siteSettings = siteSetting.Value;
    }
    public async Task<TokenDto> GenerateAsync(User user)
    {
        var secretKey = _siteSettings.JwtSettings.SecretKey ?? throw new InvalidOperationException(Diagnostics.JwtSigningKeyInvalid);
        var encryptionkey = _siteSettings.JwtSettings.EncryptKey ?? throw new InvalidOperationException(Diagnostics.JwtEncryptionKeyInvalid);
        var claims = await GetClaimsAsync(user);
        var signingCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)), SecurityAlgorithms.HmacSha256Signature);
        var encryptingCredentials = new EncryptingCredentials(new SymmetricSecurityKey(Convert.FromBase64String(encryptionkey)), SecurityAlgorithms.Aes128KW, SecurityAlgorithms.Aes128CbcHmacSha256);
        var utcNow = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor()
        {
            Audience = _siteSettings.JwtSettings.Audience,
            Issuer = _siteSettings.JwtSettings.Issuer,
            IssuedAt = utcNow,
            Expires = utcNow.AddMinutes(_siteSettings.JwtSettings.ExpirationMinutes),
            NotBefore = utcNow.AddMinutes(_siteSettings.JwtSettings.NotBeforeMinutes),
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = signingCredentials,
            EncryptingCredentials = encryptingCredentials
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var securityToken = tokenHandler.CreateJwtSecurityToken(descriptor);
        return new TokenDto(tokenHandler.WriteToken(securityToken),
            (int)(securityToken.ValidTo - DateTime.UtcNow).TotalSeconds);
    }

    public FluentResult<Guid> GetRefreshSubject(string accessToken)
    {
        var result = new FluentResult<Guid>();
        var secretKey = Encoding.UTF8.GetBytes(_siteSettings.JwtSettings.SecretKey
            ?? throw new InvalidOperationException(Diagnostics.JwtSigningKeyInvalid));

        var encryptionkey = Convert.FromBase64String(_siteSettings.JwtSettings.EncryptKey
            ?? throw new InvalidOperationException(Diagnostics.JwtEncryptionKeyInvalid));

        var tokenValidationParameters = new TokenValidationParameters
        {
            ValidAudience = _siteSettings.JwtSettings.Audience,
            ValidIssuer = _siteSettings.JwtSettings.Issuer,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(secretKey),
            ValidateLifetime = false,
            TokenDecryptionKey = new SymmetricSecurityKey(encryptionkey)
        };
        try
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            var principal = tokenHandler.ValidateToken(accessToken, tokenValidationParameters, out var securityToken);
            var jwtSecurityToken = securityToken as JwtSecurityToken;
            if (jwtSecurityToken == null || !jwtSecurityToken.Header.Alg.Equals(SecurityAlgorithms.Aes128KW,
                    StringComparison.InvariantCultureIgnoreCase) ||
                !Guid.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId) ||
                userId == Guid.Empty)
            {
                result.AddError(Errors.InvalidToken);
                return result;
            }
            result.SetData(userId);
            return result;

        }
        catch (Exception)
        {
            result.AddError(Errors.InvalidToken);
            return result;
        }
           
    }



    private async Task<IEnumerable<Claim>> GetClaimsAsync(User user)
    {
        var record = await _signInManager.UserManager.FindByIdAsync(user.Id.ToString())
            ?? throw new InvalidOperationException(Diagnostics.TokenAccountRequired);
        var result = await _signInManager.ClaimsFactory.CreateAsync(record);
        return _siteSettings.UseTokenClaim ? result.Claims :
            result.Claims.Where(d => d.Type != ConstantClaim.Permission && d.Type != ClaimTypes.Role);
    }
}

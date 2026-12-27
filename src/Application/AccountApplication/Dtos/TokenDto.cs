using System.Text.Json.Serialization;

namespace Application.AccountApplication.Dtos;

public class TokenDto
{
    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("token_type")]
    public string? TokenType { get; set; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }

    public TokenDto(string accessToken, int expiresIn)
    {
        AccessToken = accessToken;
        TokenType = "Bearer";
        ExpiresIn = expiresIn;
    }
}
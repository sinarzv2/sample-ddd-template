using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Accounts.Dtos;
using SharedKernel.Utilities;
using static Api.EndToEndTests.ProbeFailure;

namespace Api.EndToEndTests;

internal sealed class AccountHttp(HttpClient client, ConcurrentQueue<string> diagnostics, CancellationToken cancellationToken)
{
    public Task<JsonElement> Envelope(string route, HttpStatusCode status = HttpStatusCode.OK,
        object? body = null, string? access = null, string? error = null, bool hasData = false) =>
        Send(route, status, body is null ? null : JsonContent.Create(body), access, root =>
        {
            ExpectKeys(root, hasData ? ["isSuccess", "successes", "errors", "data"] : ["isSuccess", "successes", "errors"]);
            Check(root.GetProperty("isSuccess").GetBoolean() == (error is null), "Unexpected result success flag");
            Check(root.GetProperty("successes").GetArrayLength() == 0, "Unexpected success messages");
            var errors = root.GetProperty("errors");
            if (error is null)
            {
                Check(errors.GetArrayLength() == 0, "Unexpected error messages");
            }
            else
            {
                Check(errors.GetArrayLength() == 1, "Expected one API error");
                var message = errors[0].GetString();
                Check(message == error.CleanString() && message!.Any(character => character is >= '\u0600' and <= '\u06ff'),
                    "Unexpected Persian API error");
            }
            return hasData ? root.GetProperty("data") : default;
        });

    public Task<JsonElement> Legacy(string route, HttpStatusCode status = HttpStatusCode.OK,
        HttpContent? body = null, string? access = null) => Send(route, status, body, access, root => root);

    public async Task<TokenDto> FormLogin(string username, string password)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = username, ["password"] = password, ["grant_type"] = "password"
        });
        return Token(await Legacy("/api/v1/account/login", body: form));
    }

    public static TokenDto Token(JsonElement data)
    {
        ExpectKeys(data, "access_token", "refresh_token", "token_type", "expires_in");
        Check(data.GetProperty("token_type").GetString() == "Bearer", "Unexpected token scheme");
        var token = data.Deserialize<TokenDto>()!;
        Check(!string.IsNullOrEmpty(token.AccessToken) && !string.IsNullOrEmpty(token.RefreshToken) &&
            token.ExpiresIn > 0, "Incomplete token response");
        return token;
    }

    private async Task<JsonElement> Send(string route, HttpStatusCode status, HttpContent? body, string? access,
        Func<JsonElement, JsonElement> verify)
    {
        var method = route.Contains("/account/", StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Get;
        using var request = new HttpRequestMessage(method, route) { Content = body };
        request.Headers.AcceptLanguage.ParseAdd("fa-IR");
        if (access is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        diagnostics.Enqueue($"{method} {route}");
        using var response = await client.SendAsync(request, cancellationToken);
        diagnostics.Enqueue($"HTTP {(int)response.StatusCode}");
        Check(response.StatusCode == status, $"Expected HTTP {(int)status}");
        if (status == HttpStatusCode.Unauthorized)
        {
            var challenges = response.Headers.WwwAuthenticate;
            Check(challenges.Count == 1 && challenges.Single().Scheme == "Bearer" &&
                challenges.Single().Parameter is null, "Unexpected authentication challenge");
        }
        if (status == HttpStatusCode.NoContent)
        {
            Check((await response.Content.ReadAsByteArrayAsync(cancellationToken)).Length == 0, "Expected empty V1 response");
            return default;
        }

        Check(response.Content.Headers.ContentType?.MediaType == "application/json", "Expected JSON response");
        var root = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return verify(root);
    }

    private static void ExpectKeys(JsonElement element, params string[] keys) =>
        Check(element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
            .SequenceEqual(keys.Order(StringComparer.Ordinal)), "Unexpected JSON properties");
}

using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Employees.Service.Auth;

// Re-checks the session with Authentik whenever its access token has expired (every few
// minutes): redeems the refresh token, reloads the user from the userinfo endpoint and rebuilds
// the session. A user deactivated in Authentik is signed out at the next refresh, and group
// changes take effect then too. Sessions without tokens (the development mock user) are left alone.
public class SessionRefresher(
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    TimeProvider timeProvider,
    ILogger<SessionRefresher> logger)
{
    private record RefreshedSession(ClaimsPrincipal User, List<AuthenticationToken> Tokens);

    // Requests that arrive together with the same expired cookie share one refresh: Authentik
    // accepts a refresh token only once and treats reuse as theft, revoking the whole session.
    private readonly ConcurrentDictionary<string, Lazy<Task<RefreshedSession?>>> _inFlight = new();

    public async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        var expiresAt = context.Properties.GetTokenValue("expires_at");
        if (expiresAt is null
            || DateTimeOffset.Parse(expiresAt, CultureInfo.InvariantCulture) > timeProvider.GetUtcNow().AddSeconds(30))
        {
            return;
        }

        var refreshToken = context.Properties.GetTokenValue("refresh_token");
        var refreshed = refreshToken is null ? null : await RefreshOnceAsync(refreshToken);
        if (refreshed is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        // Authentik only puts `sid` in an ID token while the token is tied to a live Authentik session,
        // and refresh tokens outlive that session on purpose. So a refresh that returns an ID token
        // without `sid`, for a session that had one at sign-in, means the user logged out of Authentik.
        var refreshedIdToken = refreshed.Tokens.FirstOrDefault(token => token.Name == "id_token")?.Value;
        if (refreshedIdToken is not null
            && SessionId(context.Properties.GetTokenValue("id_token")) is not null
            && SessionId(refreshedIdToken) is null)
        {
            logger.LogInformation("The Authentik session has ended; signing the user out.");
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.ReplacePrincipal(new ClaimsPrincipal(SessionClaims.Create(refreshed.User)));

        // Keep the original ID token if the refresh response has none: sign-out sends it to Authentik.
        var tokens = refreshed.Tokens;
        if (tokens.All(token => token.Name != "id_token") && context.Properties.GetTokenValue("id_token") is { } idToken)
        {
            tokens.Add(new AuthenticationToken { Name = "id_token", Value = idToken });
        }
        context.Properties.StoreTokens(tokens);
        context.ShouldRenew = true;
    }

    // The payload is read without validating the signature: one token comes straight from Authentik's
    // token endpoint and the other from our own encrypted cookie; only the claim's presence matters.
    private static string? SessionId(string? idToken)
    {
        var parts = idToken?.Split('.');
        if (parts is not { Length: 3 })
        {
            return null;
        }

        try
        {
            using var payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
            return payload.RootElement.TryGetProperty("sid", out var sid) && sid.ValueKind == JsonValueKind.String
                ? sid.GetString()
                : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private Task<RefreshedSession?> RefreshOnceAsync(string refreshToken)
    {
        var refresh = _inFlight.GetOrAdd(refreshToken, key => new Lazy<Task<RefreshedSession?>>(async () =>
        {
            try
            {
                return await RefreshAsync(key);
            }
            finally
            {
                // Late requests with the old cookie still get the result for a while.
                _ = ForgetLaterAsync(key);
            }
        }));
        return refresh.Value;
    }

    private async Task ForgetLaterAsync(string refreshToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), timeProvider);
        _inFlight.TryRemove(refreshToken, out _);
    }

    // Not tied to any one request's cancellation, since several requests may be waiting on it.
    private async Task<RefreshedSession?> RefreshAsync(string refreshToken)
    {
        var options = oidcOptions.Get(OpenIdConnectDefaults.AuthenticationScheme);
        try
        {
            var configuration = await options.ConfigurationManager!.GetConfigurationAsync(CancellationToken.None);

            using var tokenResponse = await options.Backchannel.PostAsync(configuration.TokenEndpoint, new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = refreshToken,
                    ["client_id"] = options.ClientId!,
                    ["client_secret"] = options.ClientSecret!,
                }));
            if (!tokenResponse.IsSuccessStatusCode)
            {
                logger.LogInformation("Authentik refused the session refresh ({Status}); signing the user out.", (int)tokenResponse.StatusCode);
                return null;
            }

            using var tokenJson = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
            var root = tokenJson.RootElement;
            var accessToken = root.GetProperty("access_token").GetString()!;
            var expiresIn = root.TryGetProperty("expires_in", out var seconds) ? seconds.GetInt32() : 300;

            using var userInfoRequest = new HttpRequestMessage(HttpMethod.Get, configuration.UserInfoEndpoint);
            userInfoRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var userInfoResponse = await options.Backchannel.SendAsync(userInfoRequest);
            if (!userInfoResponse.IsSuccessStatusCode)
            {
                logger.LogInformation("Authentik refused the userinfo request ({Status}); signing the user out.", (int)userInfoResponse.StatusCode);
                return null;
            }
            using var userInfo = JsonDocument.Parse(await userInfoResponse.Content.ReadAsStringAsync());

            var tokens = new List<AuthenticationToken>
            {
                new() { Name = "access_token", Value = accessToken },
                new() { Name = "token_type", Value = "Bearer" },
                new()
                {
                    Name = "expires_at",
                    Value = timeProvider.GetUtcNow().AddSeconds(expiresIn).ToString("o", CultureInfo.InvariantCulture),
                },
                // Authentik rotates refresh tokens; fall back to the old one if it ever doesn't.
                new()
                {
                    Name = "refresh_token",
                    Value = root.TryGetProperty("refresh_token", out var rotated) ? rotated.GetString()! : refreshToken,
                },
            };
            if (root.TryGetProperty("id_token", out var idToken))
            {
                tokens.Add(new AuthenticationToken { Name = "id_token", Value = idToken.GetString()! });
            }

            return new RefreshedSession(new ClaimsPrincipal(new ClaimsIdentity(ToClaims(userInfo.RootElement))), tokens);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            logger.LogWarning(ex, "Session refresh against Authentik failed; signing the user out.");
            return null;
        }
    }

    // userinfo is a flat JSON object; arrays (e.g. "groups") become one claim per element.
    private static IEnumerable<Claim> ToClaims(JsonElement userInfo)
    {
        foreach (var property in userInfo.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.Value.EnumerateArray())
                {
                    yield return new Claim(property.Name, item.ToString());
                }
            }
            else if (property.Value.ValueKind is not JsonValueKind.Null and not JsonValueKind.Object)
            {
                yield return new Claim(property.Name, property.Value.ToString());
            }
        }
    }
}

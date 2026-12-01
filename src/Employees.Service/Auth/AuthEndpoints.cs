using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace Employees.Service.Auth;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth");

        // Browser navigations (they redirect to Authentik and back), not fetch calls.
        auth.MapGet("login", (string? returnUrl, IOptions<OidcOptions> oidc) =>
            Results.Challenge(
                new AuthenticationProperties { RedirectUri = AuthSetup.SafeReturnUrl(returnUrl) },
                [AuthSetup.SignInScheme(oidc.Value.Enabled)]));

        // Ends this session and, with Authentik, the Authentik session too (single sign-out), then comes back to the page.
        // A plain form post, so it is the one write the X-Requested-With check lets through.
        auth.MapPost("logout", (HttpContext context, IOptions<OidcOptions> oidc) =>
        {
            var properties = new AuthenticationProperties { RedirectUri = "/?signedOut=1" };
            if (!oidc.Value.Enabled || context.User.Identity?.IsAuthenticated != true)
            {
                return Results.SignOut(properties, [CookieAuthenticationDefaults.AuthenticationScheme]);
            }
            return Results.SignOut(properties, [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
        }).AllowAnonymous();

        // Who is signed in, for the page. Only people: the API key is not a session.
        auth.MapGet("me", (HttpContext context, IOptions<OidcOptions> oidc) =>
        {
            var user = context.User;
            return new CurrentUserResponse(
                user.FindFirst(ClaimNames.Name)?.Value ?? "",
                user.FindFirst(ClaimNames.Email)?.Value,
                user.FindAll(ClaimNames.Role).Select(claim => claim.Value).ToList(),
                user.FindAll(ClaimNames.Permission).Select(claim => claim.Value).ToList(),
                oidc.Value.AccountUrl);
        }).RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme });
    }
}

public record CurrentUserResponse(string Name, string? Email, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions, string? AccountUrl);

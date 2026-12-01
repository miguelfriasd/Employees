using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace Employees.Service.Auth;

// Development without Authentik (no Oidc:Authority configured): "signing in" creates a session for the
// DevUser from configuration right away. Program.cs refuses to start outside Development without
// Oidc:Authority, so this never runs in production.
public class DevLoginHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<DevUserOptions> devUserOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevUser";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var devUser = devUserOptions.Value;
        var identity = SessionClaims.Create(devUser.Subject, devUser.Name, devUser.Email, devUser.Groups);
        await Context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        Response.Redirect(properties.RedirectUri ?? "/");
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Employees.Service.Auth;

public static class Policies
{
    // A signed-in person, or another app with the API key. For everything that only reads.
    public const string Read = "employees:read";

    // A signed-in person with the import permission. Never the API key.
    public const string Import = Permissions.Import;
}

public static class AuthSetup
{
    public static void AddEmployeesAuth(this IServiceCollection services, IConfiguration configuration)
    {
        var oidc = configuration.GetSection(OidcOptions.SectionName).Get<OidcOptions>() ?? new OidcOptions();
        services.Configure<OidcOptions>(configuration.GetSection(OidcOptions.SectionName));
        services.Configure<DevUserOptions>(configuration.GetSection(DevUserOptions.SectionName));
        services.Configure<ApiKeyOptions>(configuration.GetSection(ApiKeyOptions.SectionName));

        // Keys that encrypt the session cookie. They live in a directory (a volume in Docker), never in the
        // database: the database and its user are shared with ALAS, and a key ring there could be read by it.
        // The directory must outlive the container or everyone signs in again.
        var keysPath = configuration["DataProtection:KeysPath"];
        if (string.IsNullOrWhiteSpace(keysPath))
        {
            throw new InvalidOperationException("DataProtection:KeysPath is required: the directory the session cookie keys are stored in.");
        }
        services.AddDataProtection().SetApplicationName("Employees").PersistKeysToFileSystem(new DirectoryInfo(keysPath));

        var authentication = services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                // API calls without a session get a 401 (see OnRedirectToLogin); only /api/auth/login challenges sign-in.
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null)
            .AddCookie(options =>
            {
                // Without hostnames every app on the server shares the browser's cookies for its IP, so the
                // name must not collide with another app's.
                options.Cookie.Name = "employees_session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = context =>
                    context.HttpContext.RequestServices.GetRequiredService<SessionRefresher>().ValidatePrincipalAsync(context);
            });

        if (oidc.Enabled)
        {
            authentication.AddOpenIdConnect(options => ConfigureOidc(options, oidc));
        }
        else
        {
            authentication.AddScheme<AuthenticationSchemeOptions, DevLoginHandler>(DevLoginHandler.SchemeName, null);
        }

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Read, policy => policy
                .AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme, ApiKeyAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser())
            // The session cookie only: another app's API key never reaches the import.
            .AddPolicy(Policies.Import, policy => policy
                .AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(ClaimNames.Permission, Permissions.Import));

        services.AddSingleton<SessionRefresher>();
    }

    // The scheme /api/auth/login challenges: Authentik, or the mock user in Development without it.
    public static string SignInScheme(bool oidcEnabled) => oidcEnabled ? OpenIdConnectDefaults.AuthenticationScheme : DevLoginHandler.SchemeName;

    // Only paths on this site: anything else would let a crafted link bounce someone elsewhere after sign-in.
    public static string SafeReturnUrl(string? returnUrl) =>
        returnUrl is { Length: > 0 } && returnUrl[0] == '/' && !returnUrl.StartsWith("//", StringComparison.Ordinal) && !returnUrl.StartsWith("/\\", StringComparison.Ordinal)
            ? returnUrl
            : "/";

    private static void ConfigureOidc(OpenIdConnectOptions options, OidcOptions oidc)
    {
        options.Authority = oidc.Authority;
        if (!string.IsNullOrWhiteSpace(oidc.BackchannelOrigin))
        {
            var authority = new Uri(oidc.Authority!);
            options.BackchannelHttpHandler = new AuthentikBackchannelHandler(
                new Uri(authority.GetLeftPart(UriPartial.Authority)), new Uri(oidc.BackchannelOrigin));
        }
        options.ClientId = oidc.ClientId;
        options.ClientSecret = oidc.ClientSecret;
        options.ResponseType = OpenIdConnectResponseType.Code;
        // A GET callback instead of form_post, so SameSite=Lax correlation cookies are sent with it.
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.Scope.Clear();
        foreach (var scope in new[] { "openid", "profile", "email", "offline_access" })
        {
            options.Scope.Add(scope);
        }
        options.CallbackPath = "/api/auth/callback";
        options.SignedOutCallbackPath = "/api/auth/signed-out";
        // Tokens stay in the encrypted cookie: SessionRefresher needs the refresh token, sign-out the ID token.
        options.SaveTokens = true;
        options.MapInboundClaims = false;
        options.CorrelationCookie.Name = "employees_correlation.";
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.Name = "employees_nonce.";
        options.NonceCookie.SameSite = SameSiteMode.Lax;

        options.Events.OnTokenValidated = context =>
        {
            context.Principal = new ClaimsPrincipal(SessionClaims.Create(context.Principal!));
            return Task.CompletedTask;
        };
        // E.g. a stale or replayed callback: log the cause and show a generic message.
        options.Events.OnRemoteFailure = context =>
        {
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(AuthSetup))
                .LogWarning(context.Failure, "Sign-in through Authentik failed.");
            context.Response.Redirect("/?signInFailed=1");
            context.HandleResponse();
            return Task.CompletedTask;
        };
    }
}

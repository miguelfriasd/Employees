namespace Employees.Service.Auth;

// Sign-in through Authentik. Leave Authority empty to run without it: Development then signs
// everyone in as DevUser, any other environment refuses to start.
public class OidcOptions
{
    public const string SectionName = "Oidc";

    // The issuer as the browser sees it, e.g. https://192.168.1.10/application/o/employees/.
    public string? Authority { get; set; }

    // Where the service reaches Authentik instead, e.g. http://authentik-server:9000 over the Docker
    // network (see AuthentikBackchannelHandler). Empty: use Authority directly.
    public string? BackchannelOrigin { get; set; }

    public string ClientId { get; set; } = "employees";

    public string? ClientSecret { get; set; }

    public bool Enabled => !string.IsNullOrWhiteSpace(Authority);

    // Authentik's self-service page (profile, password, MFA).
    public string? AccountUrl => Enabled ? new Uri(Authority!).GetLeftPart(UriPartial.Authority) + "/if/user/" : null;
}

// Development-only stand-in for Authentik (see DevLoginHandler).
public class DevUserOptions
{
    public const string SectionName = "DevUser";

    public string Subject { get; set; } = "dev-user";

    public string Name { get; set; } = "Dev User";

    public string? Email { get; set; } = "dev@employees.local";

    // Empty by default: the configuration binder adds to a list default instead of replacing it.
    public List<string> Groups { get; set; } = [];
}

// Other apps that read the employees (ALAS) are not people and can't sign in: they send this key in the
// X-Api-Key header and may only read. Leave it empty to accept no such callers.
public class ApiKeyOptions
{
    public const string SectionName = "Auth";

    public const string HeaderName = "X-Api-Key";

    public string? ApiKey { get; set; }
}

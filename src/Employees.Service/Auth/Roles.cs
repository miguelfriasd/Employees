using System.Security.Claims;

namespace Employees.Service.Auth;

public static class Permissions
{
    public const string Admin = "admin";
    public const string Import = "employees:import";

    public static readonly string[] All = [Admin, Import];

    // Admin holds every permission, so checks never need a separate "|| admin" bypass.
    public static IReadOnlySet<string> Expand(IEnumerable<string> permissions)
    {
        var set = new HashSet<string>(permissions);
        if (set.Contains(Admin))
        {
            set.UnionWith(All);
        }
        return set;
    }
}

// Roles are Authentik groups; the names must match the groups in the KS server's Authentik blueprint.
// Reading only requires being signed in (Authentik lets only members of these groups into the app).
public static class Roles
{
    public const string Admin = "Employees Admins";
    // Read-only access.
    public const string Viewer = "Employees Users";

    public static readonly IReadOnlyDictionary<string, string[]> PermissionsByRole = new Dictionary<string, string[]>
    {
        [Admin] = [Permissions.Admin],
        [Viewer] = [],
    };

    public static IReadOnlyList<string> FromGroups(IEnumerable<string> groups) =>
        groups.Where(PermissionsByRole.ContainsKey).Distinct().Order().ToList();

    public static IReadOnlySet<string> PermissionsFor(IEnumerable<string> roles) =>
        Permissions.Expand(roles.Where(PermissionsByRole.ContainsKey).SelectMany(role => PermissionsByRole[role]));
}

public static class ClaimNames
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string PreferredUsername = "preferred_username";
    public const string Email = "email";
    public const string Groups = "groups";
    public const string Role = "role";
    public const string Permission = "perm";
}

// Turns an Authentik identity (subject, name, email, groups) into the session: roles and expanded
// permissions as claims. Runs at sign-in and on every token refresh, so Authentik changes reach the
// service within one refresh.
public static class SessionClaims
{
    public const string AuthenticationType = "Authentik";

    public static ClaimsIdentity Create(string subject, string? name, string? email, IEnumerable<string> groups)
    {
        var roles = Roles.FromGroups(groups);
        var claims = new List<Claim>
        {
            new(ClaimNames.Subject, subject),
            new(ClaimNames.Name, string.IsNullOrWhiteSpace(name) ? email ?? subject : name),
        };
        if (!string.IsNullOrWhiteSpace(email))
        {
            claims.Add(new Claim(ClaimNames.Email, email));
        }
        claims.AddRange(roles.Select(role => new Claim(ClaimNames.Role, role)));
        claims.AddRange(Roles.PermissionsFor(roles).Order().Select(permission => new Claim(ClaimNames.Permission, permission)));
        return new ClaimsIdentity(claims, AuthenticationType, ClaimNames.Name, ClaimNames.Role);
    }

    // Authentik sends "groups" as a JSON array, which arrives as one claim per group.
    public static ClaimsIdentity Create(ClaimsPrincipal authentikUser)
    {
        var subject = authentikUser.FindFirst(ClaimNames.Subject)?.Value
            ?? throw new InvalidOperationException("The identity provider sent no subject claim.");
        var name = authentikUser.FindFirst(ClaimNames.Name)?.Value ?? authentikUser.FindFirst(ClaimNames.PreferredUsername)?.Value;
        return Create(subject, name, authentikUser.FindFirst(ClaimNames.Email)?.Value, authentikUser.FindAll(ClaimNames.Groups).Select(claim => claim.Value));
    }
}

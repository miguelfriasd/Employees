using System.Security.Claims;
using Employees.Service.Auth;

namespace Employees.Service.Tests;

public class AuthTests
{
    [Fact]
    public void Roles_AreAuthentikGroups_AndOtherGroupsAreIgnored()
    {
        var roles = Roles.FromGroups(["Employees Users", "Grafana Admins", "Employees Admins", "Employees Users"]);

        Assert.Equal(["Employees Admins", "Employees Users"], roles);
        Assert.Empty(Roles.FromGroups(["MIS Admins"]));
    }

    [Fact]
    public void Admin_HoldsEveryPermission_ButAViewerHoldsNone()
    {
        Assert.Contains(Permissions.Import, Roles.PermissionsFor([Roles.Admin]));
        Assert.Empty(Roles.PermissionsFor([Roles.Viewer]));
        Assert.Empty(Roles.PermissionsFor(["Somebody Else"]));
    }

    [Fact]
    public void SessionClaims_CarryTheNameRolesAndExpandedPermissions()
    {
        var identity = SessionClaims.Create("sub-1", "Alice", "alice@localhost", ["Employees Admins", "Grafana Admins"]);

        Assert.True(identity.IsAuthenticated);
        Assert.Equal("Alice", identity.Name);
        Assert.Equal(["Employees Admins"], identity.FindAll(ClaimNames.Role).Select(claim => claim.Value));
        Assert.Equal(["admin", "employees:import"], identity.FindAll(ClaimNames.Permission).Select(claim => claim.Value));
    }

    [Fact]
    public void SessionClaims_NameFallsBackToEmailThenSubject_AndAViewerHasNoPermissions()
    {
        Assert.Equal("a@b.c", SessionClaims.Create("sub-1", " ", "a@b.c", []).Name);
        Assert.Equal("sub-1", SessionClaims.Create("sub-1", null, null, []).Name);
        Assert.Empty(SessionClaims.Create("sub-1", "Bob", null, ["Employees Users"]).FindAll(ClaimNames.Permission));
    }

    [Fact]
    public void SessionClaims_ReadAnAuthentikPrincipal_OneClaimPerGroup()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "abc"), new Claim("preferred_username", "alice"), new Claim("groups", "Employees Users"), new Claim("groups", "Other"),
        ]));

        var identity = SessionClaims.Create(principal);

        Assert.Equal("alice", identity.Name);
        Assert.Equal(["Employees Users"], identity.FindAll(ClaimNames.Role).Select(claim => claim.Value));
        Assert.Throws<InvalidOperationException>(() => SessionClaims.Create(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Theory]
    [InlineData("secret", "secret", true)]
    [InlineData("Secret", "secret", false)]
    [InlineData("secre", "secret", false)]
    [InlineData("", "secret", false)]
    [InlineData(null, "secret", false)]
    [InlineData("secret", "", false)]   // no key configured accepts nothing
    [InlineData("", "", false)]
    [InlineData("anything", null, false)]
    public void ApiKey_MatchesOnlyTheConfiguredKey(string? presented, string? configured, bool expected)
    {
        Assert.Equal(expected, ApiKeyAuthenticationHandler.IsValid(presented, configured));
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/employees?page=2", "/employees?page=2")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example/", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("evil", "/")]
    public void ReturnUrl_IsOnlyEverAPathOnThisSite(string? returnUrl, string expected)
    {
        Assert.Equal(expected, AuthSetup.SafeReturnUrl(returnUrl));
    }
}

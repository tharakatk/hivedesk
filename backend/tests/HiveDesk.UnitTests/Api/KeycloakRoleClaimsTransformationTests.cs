using System.Security.Claims;
using HiveDesk.Api;

namespace HiveDesk.UnitTests.Api;

public sealed class KeycloakRoleClaimsTransformationTests
{
    private static ClaimsPrincipal Principal(params Claim[] claims) => new(new ClaimsIdentity(claims, authenticationType: "Bearer"));

    [Fact]
    public async Task Flattens_realm_roles_into_role_claims()
    {
        var principal = Principal(
            new Claim("sub", "u-1"),
            new Claim("realm_access", """{"roles":["member","admin","offline_access"]}""", "JSON"));

        var transformed = await new KeycloakRoleClaimsTransformation().TransformAsync(principal);

        transformed.IsInRole("admin").ShouldBeTrue();
        transformed.IsInRole("member").ShouldBeTrue();
        transformed.FindAll(ClaimTypes.Role).Count().ShouldBe(3);
    }

    [Fact]
    public async Task Is_idempotent_when_role_claims_already_exist()
    {
        var principal = Principal(
            new Claim(ClaimTypes.Role, "member"),
            new Claim("realm_access", """{"roles":["admin"]}"""));

        var transformed = await new KeycloakRoleClaimsTransformation().TransformAsync(principal);

        transformed.IsInRole("admin").ShouldBeFalse();
        transformed.FindAll(ClaimTypes.Role).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Leaves_anonymous_callers_alone()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        var transformed = await new KeycloakRoleClaimsTransformation().TransformAsync(anonymous);

        transformed.Claims.ShouldBeEmpty();
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace HiveDesk.BuildingBlocks.Auth;

public static class Roles
{
    public const string Admin = "admin";
    public const string Member = "member";
}

public static class Policies
{
    public const string Admin = "admin";
    public const string Member = "member";
}

/// <summary>The authenticated caller. Used by endpoints only; handlers receive ids explicitly.</summary>
public interface ICurrentUser
{
    string Id { get; }
    bool IsAdmin { get; }
}

internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal Principal =>
        accessor.HttpContext?.User ?? throw new InvalidOperationException("There is no current HTTP request.");

    public string Id =>
        Principal.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? Principal.FindFirstValue("sub")
        ?? throw new InvalidOperationException("The caller has no subject claim.");

    public bool IsAdmin => Principal.IsInRole(Roles.Admin);
}

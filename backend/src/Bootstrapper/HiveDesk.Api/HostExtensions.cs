using System.Security.Claims;
using System.Text.Json;
using HiveDesk.BuildingBlocks.Modules;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace HiveDesk.Api;

/// <summary>
/// Keycloak puts realm roles in a nested claim: realm_access = {"roles": [...]}.
/// ASP.NET Core role checks need one role claim per role, so flatten it.
/// </summary>
internal sealed class KeycloakRoleClaimsTransformation : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identity
            || identity.HasClaim(c => c.Type == ClaimTypes.Role)
            || principal.FindFirst("realm_access") is not { } realmAccess)
        {
            return Task.FromResult(principal);
        }

        using var json = JsonDocument.Parse(realmAccess.Value);
        if (json.RootElement.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array)
        {
            foreach (var role in roles.EnumerateArray())
            {
                if (role.GetString() is { } name)
                {
                    identity.AddClaim(new Claim(ClaimTypes.Role, name));
                }
            }
        }
        return Task.FromResult(principal);
    }
}

internal static class HostExtensions
{
    /// <summary>
    /// Applies each module's migrations to its own schema. Modules migrate
    /// independently: each has its own migrations history table.
    /// </summary>
    public static async Task MigrateModuleDatabasesAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Migrations");
        foreach (var registration in scope.ServiceProvider.GetServices<ModuleDbContextRegistration>())
        {
            var db = (DbContext)scope.ServiceProvider.GetRequiredService(registration.ContextType);
            await db.Database.MigrateAsync();
            logger.LogInformation("Migrated {Context}", registration.ContextType.Name);
        }
    }
}

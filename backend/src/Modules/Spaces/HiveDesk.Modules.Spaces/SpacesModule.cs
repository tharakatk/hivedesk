using HiveDesk.BuildingBlocks.Auth;
using HiveDesk.BuildingBlocks.Http;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Modules;
using HiveDesk.Modules.Spaces.Contracts;
using HiveDesk.Modules.Spaces.Features;
using HiveDesk.Modules.Spaces.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HiveDesk.Modules.Spaces;

/// <summary>The catalogue of bookable spaces and their prices.</summary>
public sealed class SpacesModule : IModule
{
    public string Name => "Spaces";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SpacesDbContext>(configuration, SpacesDbContext.SchemaName);
        services.AddHandlersFrom(typeof(SpacesModule).Assembly);
        services.AddScoped<ISpacesApi, SpacesApi>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var spaces = endpoints.MapGroup("/api/spaces").WithTags(Name).RequireAuthorization(Policies.Member);

        spaces.MapGet("/", async (bool? includeInactive, ICurrentUser user, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListSpaces(includeInactive == true && user.IsAdmin), ct)).ToHttp(TypedResults.Ok))
            .WithSummary("List spaces. Only admins can include deactivated ones.");

        spaces.MapGet("/{spaceId:guid}", async (Guid spaceId, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new GetSpace(spaceId), ct)).ToHttp(TypedResults.Ok))
            .WithSummary("Get one space.");

        spaces.MapPost("/", async (CreateSpace command, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(command, ct)).ToHttp(s => TypedResults.Created($"/api/spaces/{s.Id}", s)))
            .RequireAuthorization(Policies.Admin)
            .WithSummary("Create a space.");

        spaces.MapPut("/{spaceId:guid}/rate", async (Guid spaceId, ChangeRateRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ChangeSpaceRate(spaceId, body.HourlyRate), ct)).ToHttp(TypedResults.Ok))
            .RequireAuthorization(Policies.Admin)
            .WithSummary("Change the hourly rate for future bookings.");

        spaces.MapPost("/{spaceId:guid}/deactivate", async (Guid spaceId, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new DeactivateSpace(spaceId), ct)).ToHttp())
            .RequireAuthorization(Policies.Admin)
            .WithSummary("Take a space out of service. Its future bookings are cancelled.");
    }

    internal sealed record ChangeRateRequest(decimal HourlyRate);
}

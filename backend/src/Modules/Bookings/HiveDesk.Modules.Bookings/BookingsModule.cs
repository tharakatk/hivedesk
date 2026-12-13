using HiveDesk.BuildingBlocks.Auth;
using HiveDesk.BuildingBlocks.Http;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Modules;
using HiveDesk.Modules.Bookings.Features;
using HiveDesk.Modules.Bookings.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HiveDesk.Modules.Bookings;

/// <summary>Reservations of spaces by members, from booking to check-out.</summary>
public sealed class BookingsModule : IModule
{
    public string Name => "Bookings";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<BookingsDbContext>(configuration, BookingsDbContext.SchemaName);
        services.AddHandlersFrom(typeof(BookingsModule).Assembly);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var bookings = endpoints.MapGroup("/api/bookings").WithTags(Name).RequireAuthorization(Policies.Member);

        bookings.MapPost("/", async (CreateBookingRequest body, ICurrentUser user, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new CreateBooking(body.SpaceId, user.Id, body.StartsAt, body.EndsAt), ct))
                .ToHttp(b => TypedResults.Created($"/api/bookings/{b.Id}", b)))
            .WithSummary("Book a space for the current member.");

        bookings.MapGet("/mine", async (ICurrentUser user, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListMemberBookings(user.Id), ct)).ToHttp(TypedResults.Ok))
            .WithSummary("The current member's bookings, newest first.");

        bookings.MapGet("/", async (Guid? spaceId, string? status, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListBookings(spaceId, status), ct)).ToHttp(TypedResults.Ok))
            .RequireAuthorization(Policies.Admin)
            .WithSummary("All bookings, optionally filtered by space or status.");

        bookings.MapGet("/availability", async (Guid spaceId, DateOnly date, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new GetSpaceAvailability(spaceId, date), ct)).ToHttp(TypedResults.Ok))
            .WithSummary("Busy time slots for a space on a UTC date.");

        bookings.MapGet("/{bookingId:guid}", async (Guid bookingId, ICurrentUser user, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new GetBooking(bookingId, user.Id, user.IsAdmin), ct)).ToHttp(TypedResults.Ok))
            .WithSummary("Get one booking (your own, or any as an admin).");

        bookings.MapPost("/{bookingId:guid}/cancel", async (Guid bookingId, CancelBookingRequest? body, ICurrentUser user, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new CancelBooking(bookingId, user.Id, user.IsAdmin, body?.Reason), ct)).ToHttp(TypedResults.Ok))
            .WithSummary("Cancel a booking.");

        bookings.MapPost("/{bookingId:guid}/complete", async (Guid bookingId, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new CompleteBooking(bookingId), ct)).ToHttp(TypedResults.Ok))
            .RequireAuthorization(Policies.Admin)
            .WithSummary("Check a member out. Billing issues an invoice in response.");
    }

    internal sealed record CreateBookingRequest(Guid SpaceId, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

    internal sealed record CancelBookingRequest(string? Reason);
}

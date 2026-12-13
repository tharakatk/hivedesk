using FluentValidation;
using HiveDesk.BuildingBlocks.Events;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Results;
using HiveDesk.Modules.Bookings.Domain;
using HiveDesk.Modules.Bookings.Infrastructure;
using HiveDesk.Modules.Spaces.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HiveDesk.Modules.Bookings.Features;

internal sealed record BookingDto(
    Guid Id, Guid SpaceId, string MemberId, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    decimal HourlyRate, decimal Price, string Status, string? CancellationReason);

internal static class BookingMapping
{
    public static BookingDto ToDto(this Booking b) =>
        new(b.Id, b.SpaceId, b.MemberId, b.StartsAt, b.EndsAt, b.HourlyRate, b.Price, b.Status.ToString(), b.CancellationReason);
}

// ---- Book a space ----------------------------------------------------------------

internal sealed record CreateBooking(Guid SpaceId, string MemberId, DateTimeOffset StartsAt, DateTimeOffset EndsAt)
    : ICommand<Result<BookingDto>>;

internal sealed class CreateBookingValidator : AbstractValidator<CreateBooking>
{
    public CreateBookingValidator()
    {
        RuleFor(c => c.SpaceId).NotEmpty();
        RuleFor(c => c.MemberId).NotEmpty();
    }
}

internal sealed class CreateBookingHandler(BookingsDbContext db, ISpacesApi spaces, TimeProvider clock)
    : ICommandHandler<CreateBooking, Result<BookingDto>>
{
    public async Task<Result<BookingDto>> Handle(CreateBooking command, CancellationToken cancellationToken)
    {
        // Cross-module read through the Spaces contract, never its tables.
        var space = await spaces.GetSpace(command.SpaceId, cancellationToken);
        if (space is null) return Error.NotFound("space_not_found", "The space does not exist.");
        if (!space.IsActive) return Error.Conflict("space_inactive", "The space is not available for booking.");

        var created = Booking.Create(command.SpaceId, command.MemberId, command.StartsAt, command.EndsAt, space.HourlyRate, clock.GetUtcNow());
        if (!created.IsSuccess) return created.Error!;
        var booking = created.Value;

        // Friendly early check. The exclusion constraint below is the real guarantee.
        var overlaps = await db.Bookings.AnyAsync(
            b => b.SpaceId == booking.SpaceId && b.Status != BookingStatus.Cancelled
                 && b.StartsAt < booking.EndsAt && booking.StartsAt < b.EndsAt,
            cancellationToken);
        if (overlaps) return BookingErrors.SlotTaken;

        db.Bookings.Add(booking);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (BookingsDbContext.IsOverlapViolation(ex))
        {
            // Another request booked the same slot between our check and our insert.
            return BookingErrors.SlotTaken;
        }
        return booking.ToDto();
    }
}

// ---- Cancel / complete -----------------------------------------------------------

internal sealed record CancelBooking(Guid BookingId, string ActorId, bool ActorIsAdmin, string? Reason) : ICommand<Result<BookingDto>>;

internal sealed class CancelBookingValidator : AbstractValidator<CancelBooking>
{
    public CancelBookingValidator() => RuleFor(c => c.Reason).MaximumLength(500);
}

internal sealed class CancelBookingHandler(BookingsDbContext db, TimeProvider clock) : ICommandHandler<CancelBooking, Result<BookingDto>>
{
    public async Task<Result<BookingDto>> Handle(CancelBooking command, CancellationToken cancellationToken)
    {
        var booking = await db.Bookings.FindAsync([command.BookingId], cancellationToken);
        if (booking is null) return BookingErrors.NotFound;

        var cancelled = booking.Cancel(command.ActorId, command.ActorIsAdmin, command.Reason, clock.GetUtcNow());
        if (!cancelled.IsSuccess) return cancelled.Error!;

        await db.SaveChangesAsync(cancellationToken);
        return booking.ToDto();
    }
}

internal sealed record CompleteBooking(Guid BookingId) : ICommand<Result<BookingDto>>;

internal sealed class CompleteBookingHandler(BookingsDbContext db, TimeProvider clock) : ICommandHandler<CompleteBooking, Result<BookingDto>>
{
    public async Task<Result<BookingDto>> Handle(CompleteBooking command, CancellationToken cancellationToken)
    {
        var booking = await db.Bookings.FindAsync([command.BookingId], cancellationToken);
        if (booking is null) return BookingErrors.NotFound;

        var completed = booking.Complete(clock.GetUtcNow());
        if (!completed.IsSuccess) return completed.Error!;

        // Writes BookingCompletedIntegrationEvent to the outbox in the same transaction.
        await db.SaveChangesAsync(cancellationToken);
        return booking.ToDto();
    }
}

// ---- Queries ---------------------------------------------------------------------

internal sealed record ListMemberBookings(string MemberId) : IQuery<Result<IReadOnlyList<BookingDto>>>;

internal sealed class ListMemberBookingsHandler(BookingsDbContext db) : IQueryHandler<ListMemberBookings, Result<IReadOnlyList<BookingDto>>>
{
    public async Task<Result<IReadOnlyList<BookingDto>>> Handle(ListMemberBookings query, CancellationToken cancellationToken)
    {
        var bookings = await db.Bookings.AsNoTracking()
            .Where(b => b.MemberId == query.MemberId)
            .OrderByDescending(b => b.StartsAt)
            .Take(200)
            .ToListAsync(cancellationToken);
        return bookings.Select(b => b.ToDto()).ToList();
    }
}

internal sealed record ListBookings(Guid? SpaceId, string? Status) : IQuery<Result<IReadOnlyList<BookingDto>>>;

internal sealed class ListBookingsHandler(BookingsDbContext db) : IQueryHandler<ListBookings, Result<IReadOnlyList<BookingDto>>>
{
    public async Task<Result<IReadOnlyList<BookingDto>>> Handle(ListBookings query, CancellationToken cancellationToken)
    {
        var bookings = db.Bookings.AsNoTracking();
        if (query.SpaceId is { } spaceId) bookings = bookings.Where(b => b.SpaceId == spaceId);
        if (Enum.TryParse<BookingStatus>(query.Status, ignoreCase: true, out var status)) bookings = bookings.Where(b => b.Status == status);

        var list = await bookings.OrderByDescending(b => b.StartsAt).Take(500).ToListAsync(cancellationToken);
        return list.Select(b => b.ToDto()).ToList();
    }
}

internal sealed record GetBooking(Guid BookingId, string ActorId, bool ActorIsAdmin) : IQuery<Result<BookingDto>>;

internal sealed class GetBookingHandler(BookingsDbContext db) : IQueryHandler<GetBooking, Result<BookingDto>>
{
    public async Task<Result<BookingDto>> Handle(GetBooking query, CancellationToken cancellationToken)
    {
        var booking = await db.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == query.BookingId, cancellationToken);
        // Hide other members' bookings entirely rather than revealing that they exist.
        if (booking is null || (booking.MemberId != query.ActorId && !query.ActorIsAdmin)) return BookingErrors.NotFound;
        return booking.ToDto();
    }
}

internal sealed record TimeSlot(DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>Busy slots for one space on one UTC day. Reveals no member details.</summary>
internal sealed record GetSpaceAvailability(Guid SpaceId, DateOnly Date) : IQuery<Result<IReadOnlyList<TimeSlot>>>;

internal sealed class GetSpaceAvailabilityHandler(BookingsDbContext db) : IQueryHandler<GetSpaceAvailability, Result<IReadOnlyList<TimeSlot>>>
{
    public async Task<Result<IReadOnlyList<TimeSlot>>> Handle(GetSpaceAvailability query, CancellationToken cancellationToken)
    {
        var dayStart = new DateTimeOffset(query.Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var dayEnd = dayStart.AddDays(1);
        var busy = await db.Bookings.AsNoTracking()
            .Where(b => b.SpaceId == query.SpaceId && b.Status != BookingStatus.Cancelled && b.StartsAt < dayEnd && dayStart < b.EndsAt)
            .OrderBy(b => b.StartsAt)
            .Select(b => new TimeSlot(b.StartsAt, b.EndsAt))
            .ToListAsync(cancellationToken);
        return busy;
    }
}

// ---- Reactions to other modules --------------------------------------------------

/// <summary>When a space is withdrawn, cancel its bookings that have not started. Idempotent.</summary>
internal sealed class CancelBookingsWhenSpaceDeactivated(BookingsDbContext db, TimeProvider clock, ILogger<CancelBookingsWhenSpaceDeactivated> logger)
    : IIntegrationEventHandler<SpaceDeactivatedIntegrationEvent>
{
    public async Task Handle(SpaceDeactivatedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var upcoming = await db.Bookings
            .Where(b => b.SpaceId == integrationEvent.SpaceId && b.Status == BookingStatus.Confirmed && b.StartsAt > now)
            .ToListAsync(cancellationToken);

        var cancelled = upcoming.Count(b => b.CancelBecauseSpaceWithdrawn(now));
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Cancelled {Count} upcoming bookings of deactivated space {SpaceId}", cancelled, integrationEvent.SpaceId);
    }
}

using HiveDesk.BuildingBlocks.Domain;
using HiveDesk.BuildingBlocks.Results;

namespace HiveDesk.Modules.Bookings.Domain;

internal enum BookingStatus
{
    Confirmed,
    Cancelled,
    Completed,
}

internal sealed record BookingCompleted(
    Guid BookingId, Guid SpaceId, string MemberId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, decimal HourlyRate) : IDomainEvent;

internal static class BookingErrors
{
    public static readonly Error NotFound = Error.NotFound("booking_not_found", "The booking does not exist.");
    public static readonly Error SlotTaken = Error.Conflict("slot_taken", "The space is already booked for part of that time.");
    public static readonly Error NotOwner = Error.Forbidden("not_booking_owner", "Only the member who made the booking or an admin can do that.");
    public static readonly Error NotConfirmed = Error.Conflict("booking_not_confirmed", "Only a confirmed booking can be changed.");
    public static readonly Error AlreadyStarted = Error.Conflict("booking_already_started", "The booking has already started; ask an admin to cancel it.");
    public static readonly Error NotStarted = Error.Conflict("booking_not_started", "A booking cannot be completed before it starts.");
    public static readonly Error EndBeforeStart = Error.Validation("end_before_start", "The booking must end after it starts.");
    public static readonly Error InThePast = Error.Validation("start_in_past", "The booking must start in the future.");
    public static readonly Error TooFarAhead = Error.Validation("start_too_far_ahead", $"Bookings can be made at most {Booking.MaxDaysAhead} days ahead.");
    public static readonly Error NotAligned = Error.Validation("not_aligned", $"Start and end must fall on {Booking.SlotMinutes}-minute boundaries.");

    public static readonly Error BadDuration = Error.Validation(
        "bad_duration", $"A booking lasts between {Booking.MinDuration.TotalMinutes:0} minutes and {Booking.MaxDuration.TotalHours:0} hours.");
}

/// <summary>A member's reservation of one space for one time window.</summary>
internal sealed class Booking : AggregateRoot
{
    public const int SlotMinutes = 15;
    public const int MaxDaysAhead = 90;
    public static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(8);

    private Booking() { } // for EF Core

    public Guid SpaceId { get; private set; }
    public string MemberId { get; private set; } = "";
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset EndsAt { get; private set; }

    /// <summary>Copied from the space when booked, so later price changes do not affect it.</summary>
    public decimal HourlyRate { get; private set; }

    public BookingStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public string? CancellationReason { get; private set; }

    public decimal Price => decimal.Round((decimal)(EndsAt - StartsAt).TotalHours * HourlyRate, 2, MidpointRounding.AwayFromZero);

    public static Result<Booking> Create(
        Guid spaceId, string memberId, DateTimeOffset startsAt, DateTimeOffset endsAt, decimal hourlyRate, DateTimeOffset now)
    {
        startsAt = startsAt.ToUniversalTime();
        endsAt = endsAt.ToUniversalTime();

        if (endsAt <= startsAt) return BookingErrors.EndBeforeStart;
        if (!IsAligned(startsAt) || !IsAligned(endsAt)) return BookingErrors.NotAligned;
        var duration = endsAt - startsAt;
        if (duration < MinDuration || duration > MaxDuration) return BookingErrors.BadDuration;
        if (startsAt <= now) return BookingErrors.InThePast;
        if (startsAt > now.AddDays(MaxDaysAhead)) return BookingErrors.TooFarAhead;

        return new Booking
        {
            Id = Guid.CreateVersion7(now),
            SpaceId = spaceId,
            MemberId = memberId,
            StartsAt = startsAt,
            EndsAt = endsAt,
            HourlyRate = hourlyRate,
            Status = BookingStatus.Confirmed,
            CreatedAt = now,
        };
    }

    /// <summary>Members can cancel their own bookings until they start; admins any time before completion.</summary>
    public Result Cancel(string actorId, bool actorIsAdmin, string? reason, DateTimeOffset now)
    {
        if (actorId != MemberId && !actorIsAdmin) return BookingErrors.NotOwner;
        if (Status != BookingStatus.Confirmed) return BookingErrors.NotConfirmed;
        if (now >= StartsAt && !actorIsAdmin) return BookingErrors.AlreadyStarted;

        MarkCancelled(reason ?? (actorIsAdmin && actorId != MemberId ? "Cancelled by an admin." : "Cancelled by the member."), now);
        return Result.Success();
    }

    /// <summary>Used when the space is withdrawn: cancels the booking if it has not started yet.</summary>
    public bool CancelBecauseSpaceWithdrawn(DateTimeOffset now)
    {
        if (Status != BookingStatus.Confirmed || StartsAt <= now) return false;
        MarkCancelled("The space was taken out of service.", now);
        return true;
    }

    /// <summary>Check-out. Raises the event that leads to an invoice.</summary>
    public Result Complete(DateTimeOffset now)
    {
        if (Status != BookingStatus.Confirmed) return BookingErrors.NotConfirmed;
        if (now < StartsAt) return BookingErrors.NotStarted;

        Status = BookingStatus.Completed;
        Raise(new BookingCompleted(Id, SpaceId, MemberId, StartsAt, EndsAt, HourlyRate));
        return Result.Success();
    }

    public bool Overlaps(DateTimeOffset startsAt, DateTimeOffset endsAt) => StartsAt < endsAt && startsAt < EndsAt;

    private void MarkCancelled(string reason, DateTimeOffset now)
    {
        Status = BookingStatus.Cancelled;
        CancelledAt = now;
        CancellationReason = reason;
    }

    private static bool IsAligned(DateTimeOffset t) =>
        t.Second == 0 && t.Millisecond == 0 && t.Microsecond == 0 && t.Minute % SlotMinutes == 0;
}

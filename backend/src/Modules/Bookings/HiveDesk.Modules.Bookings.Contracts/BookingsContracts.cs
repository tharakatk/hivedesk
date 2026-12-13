using HiveDesk.BuildingBlocks.Events;

namespace HiveDesk.Modules.Bookings.Contracts;

/// <summary>
/// A member used a space. Carries everything a consumer needs (no call back
/// into Bookings), including the rate agreed when the booking was made.
/// </summary>
public sealed record BookingCompletedIntegrationEvent(
    Guid BookingId,
    Guid SpaceId,
    string MemberId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    decimal HourlyRate) : IntegrationEvent;

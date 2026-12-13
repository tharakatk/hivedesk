using HiveDesk.BuildingBlocks.Domain;
using HiveDesk.BuildingBlocks.Results;

namespace HiveDesk.Modules.Spaces.Domain;

internal enum SpaceKind
{
    HotDesk,
    PrivateOffice,
    MeetingRoom,
}

internal sealed record SpaceDeactivated(Guid SpaceId) : IDomainEvent;

internal static class SpaceErrors
{
    public static readonly Error NotFound = Error.NotFound("space_not_found", "The space does not exist.");
    public static readonly Error Inactive = Error.Conflict("space_inactive", "The space has been deactivated.");
    public static readonly Error AlreadyInactive = Error.Conflict("space_already_inactive", "The space is already deactivated.");

    public static Error CapacityOutOfRange(SpaceKind kind, int min, int max) =>
        Error.Validation("capacity_out_of_range", $"A {kind} must hold between {min} and {max} people.");
}

/// <summary>A bookable unit of the coworking space: a desk, an office or a meeting room.</summary>
internal sealed class Space : AggregateRoot
{
    private Space() { } // for EF Core

    public string Name { get; private set; } = "";
    public SpaceKind Kind { get; private set; }
    public int Capacity { get; private set; }
    public decimal HourlyRate { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<Space> Create(string name, SpaceKind kind, int capacity, decimal hourlyRate, DateTimeOffset now)
    {
        var (min, max) = CapacityRange(kind);
        if (capacity < min || capacity > max)
        {
            return SpaceErrors.CapacityOutOfRange(kind, min, max);
        }

        return new Space
        {
            Id = Guid.CreateVersion7(now),
            Name = name.Trim(),
            Kind = kind,
            Capacity = capacity,
            HourlyRate = decimal.Round(hourlyRate, 2),
            IsActive = true,
            CreatedAt = now,
        };
    }

    /// <summary>New bookings use the new rate; existing bookings keep the rate they were made at.</summary>
    public Result ChangeRate(decimal hourlyRate)
    {
        if (!IsActive)
        {
            return SpaceErrors.Inactive;
        }
        HourlyRate = decimal.Round(hourlyRate, 2);
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (!IsActive)
        {
            return SpaceErrors.AlreadyInactive;
        }
        IsActive = false;
        Raise(new SpaceDeactivated(Id));
        return Result.Success();
    }

    /// <summary>A hot desk seats one person by definition; rooms have sensible bounds.</summary>
    internal static (int Min, int Max) CapacityRange(SpaceKind kind) => kind switch
    {
        SpaceKind.HotDesk => (1, 1),
        SpaceKind.PrivateOffice => (1, 12),
        SpaceKind.MeetingRoom => (2, 30),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

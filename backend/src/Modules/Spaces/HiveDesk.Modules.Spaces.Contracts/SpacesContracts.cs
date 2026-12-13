using HiveDesk.BuildingBlocks.Events;

namespace HiveDesk.Modules.Spaces.Contracts;

/// <summary>
/// What other modules may ask the Spaces module synchronously. A call through
/// this interface is an in-process method call today and could become an HTTP
/// call if the module is ever extracted, without changing the caller.
/// </summary>
public interface ISpacesApi
{
    Task<SpaceSnapshot?> GetSpace(Guid spaceId, CancellationToken cancellationToken);
}

/// <summary>The read-only facts about a space that other modules need.</summary>
public sealed record SpaceSnapshot(Guid Id, string Name, int Capacity, decimal HourlyRate, bool IsActive);

/// <summary>A space was taken out of service; it can no longer be booked.</summary>
public sealed record SpaceDeactivatedIntegrationEvent(Guid SpaceId) : IntegrationEvent;

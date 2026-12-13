namespace HiveDesk.BuildingBlocks.Domain;

/// <summary>Something that happened inside a module's domain. Internal to that module.</summary>
public interface IDomainEvent;

/// <summary>
/// A consistency boundary. Changes to an aggregate are made through its methods,
/// which enforce its invariants and record domain events.
/// </summary>
public abstract class AggregateRoot
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public Guid Id { get; protected init; }

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public IReadOnlyList<IDomainEvent> DequeueDomainEvents()
    {
        var events = _domainEvents.ToArray();
        _domainEvents.Clear();
        return events;
    }
}

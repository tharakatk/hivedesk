using Microsoft.Extensions.DependencyInjection;

namespace HiveDesk.BuildingBlocks.Events;

/// <summary>
/// A fact one module publishes for others. Lives in the publisher's Contracts
/// project, so it is the only shape other modules ever see.
/// </summary>
public interface IIntegrationEvent
{
    Guid EventId { get; }
    DateTimeOffset OccurredAt { get; }
}

public abstract record IntegrationEvent : IIntegrationEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Delivery is at-least-once (via the outbox), so handlers must be idempotent.
/// </summary>
public interface IIntegrationEventHandler<in TEvent> where TEvent : IIntegrationEvent
{
    Task Handle(TEvent integrationEvent, CancellationToken cancellationToken);
}

/// <summary>Delivers an event to every handler registered for its type, in any module.</summary>
public interface IIntegrationEventPublisher
{
    Task Publish(IIntegrationEvent integrationEvent, CancellationToken cancellationToken);
}

internal sealed class IntegrationEventPublisher(IServiceProvider services) : IIntegrationEventPublisher
{
    public async Task Publish(IIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        var handlerType = typeof(IIntegrationEventHandler<>).MakeGenericType(integrationEvent.GetType());
        var method = handlerType.GetMethod(nameof(IIntegrationEventHandler<IIntegrationEvent>.Handle))!;

        foreach (var handler in services.GetServices(handlerType))
        {
            await (Task)method.Invoke(handler, [integrationEvent, cancellationToken])!;
        }
    }
}

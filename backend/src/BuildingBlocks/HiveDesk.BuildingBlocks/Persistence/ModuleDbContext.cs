using System.Text.Json;
using HiveDesk.BuildingBlocks.Domain;
using HiveDesk.BuildingBlocks.Events;
using Microsoft.EntityFrameworkCore;

namespace HiveDesk.BuildingBlocks.Persistence;

/// <summary>
/// Base for every module's DbContext. Each module owns one PostgreSQL schema
/// and nothing outside it; no module may query another module's tables.
///
/// On save, domain events raised by tracked aggregates are translated into the
/// module's public integration events and written to the module's outbox table
/// in the same transaction as the state change, so an event is published if and
/// only if the change was committed.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options) : DbContext(options)
{
    internal static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>The PostgreSQL schema this module owns.</summary>
    public abstract string Schema { get; }

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <summary>
    /// Decide which internal domain events become public integration events.
    /// Returning null keeps the event inside the module.
    /// </summary>
    protected virtual IIntegrationEvent? ToIntegrationEvent(IDomainEvent domainEvent) => null;

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var aggregates = ChangeTracker.Entries<AggregateRoot>().Select(e => e.Entity).ToList();
        foreach (var domainEvent in aggregates.SelectMany(a => a.DequeueDomainEvents()))
        {
            if (ToIntegrationEvent(domainEvent) is { } integrationEvent)
            {
                OutboxMessages.Add(OutboxMessage.From(integrationEvent));
            }
        }

        return await base.SaveChangesAsync(cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<OutboxMessage>(outbox =>
        {
            outbox.ToTable("outbox_messages");
            outbox.HasKey(m => m.Id);
            outbox.Property(m => m.Type).HasMaxLength(500);
            outbox.Property(m => m.Content).HasColumnType("jsonb");
            outbox.HasIndex(m => m.OccurredAt).HasFilter("processed_at IS NULL");
        });
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
    }
}

public sealed class OutboxMessage
{
    public Guid Id { get; private set; }

    /// <summary>"Full.Type.Name, AssemblyName": stable across versions, unlike an assembly-qualified name.</summary>
    public string Type { get; private set; } = "";

    public string Content { get; private set; } = "";
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }

    public static OutboxMessage From(IIntegrationEvent integrationEvent)
    {
        var type = integrationEvent.GetType();
        return new OutboxMessage
        {
            Id = integrationEvent.EventId,
            Type = $"{type.FullName}, {type.Assembly.GetName().Name}",
            Content = JsonSerializer.Serialize(integrationEvent, type, ModuleDbContext.SerializerOptions),
            OccurredAt = integrationEvent.OccurredAt,
        };
    }

    public IIntegrationEvent Deserialize()
    {
        var type = System.Type.GetType(Type, throwOnError: true)!;
        return (IIntegrationEvent)JsonSerializer.Deserialize(Content, type, ModuleDbContext.SerializerOptions)!;
    }
}

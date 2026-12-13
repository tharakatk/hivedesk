using HiveDesk.BuildingBlocks.Domain;
using HiveDesk.BuildingBlocks.Events;
using HiveDesk.BuildingBlocks.Persistence;
using HiveDesk.Modules.Spaces.Contracts;
using HiveDesk.Modules.Spaces.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HiveDesk.Modules.Spaces.Infrastructure;

internal sealed class SpacesDbContext(DbContextOptions<SpacesDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "spaces";

    public override string Schema => SchemaName;

    public DbSet<Space> Spaces => Set<Space>();

    protected override IIntegrationEvent? ToIntegrationEvent(IDomainEvent domainEvent) => domainEvent switch
    {
        SpaceDeactivated e => new SpaceDeactivatedIntegrationEvent(e.SpaceId),
        _ => null,
    };
}

internal sealed class SpaceConfiguration : IEntityTypeConfiguration<Space>
{
    public void Configure(EntityTypeBuilder<Space> space)
    {
        space.ToTable("spaces");
        space.HasKey(s => s.Id);
        space.Property(s => s.Name).HasMaxLength(100);
        space.Property(s => s.Kind).HasConversion<string>().HasMaxLength(30);
        space.Property(s => s.HourlyRate).HasPrecision(10, 2);
        space.HasIndex(s => s.Name).IsUnique();
        space.Ignore(s => s.DomainEvents);
    }
}

/// <summary>The module's public, synchronous face for other modules.</summary>
internal sealed class SpacesApi(SpacesDbContext db) : ISpacesApi
{
    public Task<SpaceSnapshot?> GetSpace(Guid spaceId, CancellationToken cancellationToken) =>
        db.Spaces.AsNoTracking()
            .Where(s => s.Id == spaceId)
            .Select(s => new SpaceSnapshot(s.Id, s.Name, s.Capacity, s.HourlyRate, s.IsActive))
            .FirstOrDefaultAsync(cancellationToken);
}

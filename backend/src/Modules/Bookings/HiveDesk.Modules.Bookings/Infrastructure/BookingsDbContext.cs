using HiveDesk.BuildingBlocks.Domain;
using HiveDesk.BuildingBlocks.Events;
using HiveDesk.BuildingBlocks.Persistence;
using HiveDesk.Modules.Bookings.Contracts;
using HiveDesk.Modules.Bookings.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;

namespace HiveDesk.Modules.Bookings.Infrastructure;

internal sealed class BookingsDbContext(DbContextOptions<BookingsDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "bookings";

    /// <summary>
    /// Name of the PostgreSQL exclusion constraint that makes overlapping
    /// bookings of one space impossible, even under concurrent requests.
    /// Created in the InitialBookings migration.
    /// </summary>
    public const string NoOverlapConstraint = "ex_bookings_no_overlap";

    public override string Schema => SchemaName;

    public DbSet<Booking> Bookings => Set<Booking>();

    protected override IIntegrationEvent? ToIntegrationEvent(IDomainEvent domainEvent) => domainEvent switch
    {
        BookingCompleted e => new BookingCompletedIntegrationEvent(e.BookingId, e.SpaceId, e.MemberId, e.StartsAt, e.EndsAt, e.HourlyRate),
        _ => null,
    };

    public static bool IsOverlapViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation, ConstraintName: NoOverlapConstraint };
}

internal sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> booking)
    {
        booking.ToTable("bookings");
        booking.HasKey(b => b.Id);
        booking.Property(b => b.MemberId).HasMaxLength(100);
        booking.Property(b => b.HourlyRate).HasPrecision(10, 2);
        booking.Property(b => b.Status).HasConversion<string>().HasMaxLength(20);
        booking.Property(b => b.CancellationReason).HasMaxLength(500);
        booking.HasIndex(b => new { b.SpaceId, b.StartsAt });
        booking.HasIndex(b => b.MemberId);
        booking.Ignore(b => b.Price);
        booking.Ignore(b => b.DomainEvents);
    }
}

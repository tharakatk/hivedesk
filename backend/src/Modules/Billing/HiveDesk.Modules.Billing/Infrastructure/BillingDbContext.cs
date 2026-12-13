using HiveDesk.BuildingBlocks.Persistence;
using HiveDesk.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;

namespace HiveDesk.Modules.Billing.Infrastructure;

internal sealed class BillingDbContext(DbContextOptions<BillingDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "billing";

    public override string Schema => SchemaName;

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public static bool IsDuplicateInvoice(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> invoice)
    {
        invoice.ToTable("invoices");
        invoice.HasKey(i => i.Id);
        invoice.Property(i => i.Number).HasMaxLength(30);
        invoice.Property(i => i.MemberId).HasMaxLength(100);
        invoice.Property(i => i.Currency).HasMaxLength(3);
        invoice.Property(i => i.Hours).HasPrecision(6, 2);
        invoice.Property(i => i.HourlyRate).HasPrecision(10, 2);
        invoice.Property(i => i.Amount).HasPrecision(12, 2);
        invoice.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
        // One invoice per booking: makes the event handler safe to run twice.
        invoice.HasIndex(i => i.BookingId).IsUnique();
        invoice.HasIndex(i => i.Number).IsUnique();
        invoice.HasIndex(i => i.MemberId);
        invoice.Ignore(i => i.DomainEvents);
    }
}

internal sealed class BillingOptions
{
    public const string Section = "Billing";
    public string Currency { get; set; } = "USD";
}

using HiveDesk.BuildingBlocks.Domain;
using HiveDesk.BuildingBlocks.Results;

namespace HiveDesk.Modules.Billing.Domain;

internal enum InvoiceStatus
{
    Issued,
    Paid,
}

internal static class InvoiceErrors
{
    public static readonly Error NotFound = Error.NotFound("invoice_not_found", "The invoice does not exist.");
    public static readonly Error AlreadyPaid = Error.Conflict("invoice_already_paid", "The invoice has already been paid.");
}

/// <summary>What a member owes for one completed booking.</summary>
internal sealed class Invoice : AggregateRoot
{
    private Invoice() { } // for EF Core

    public string Number { get; private set; } = "";
    public Guid BookingId { get; private set; }
    public string MemberId { get; private set; } = "";
    public Guid SpaceId { get; private set; }
    public decimal Hours { get; private set; }
    public decimal HourlyRate { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "";
    public InvoiceStatus Status { get; private set; }
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }

    public static Invoice Issue(
        Guid bookingId, string memberId, Guid spaceId, DateTimeOffset startsAt, DateTimeOffset endsAt,
        decimal hourlyRate, string currency, DateTimeOffset now)
    {
        var id = Guid.CreateVersion7(now);
        var hours = decimal.Round((decimal)(endsAt - startsAt).TotalHours, 2);
        return new Invoice
        {
            Id = id,
            Number = $"INV-{now:yyyyMMdd}-{id.ToString("N")[^6..].ToUpperInvariant()}",
            BookingId = bookingId,
            MemberId = memberId,
            SpaceId = spaceId,
            Hours = hours,
            HourlyRate = hourlyRate,
            Amount = decimal.Round(hours * hourlyRate, 2, MidpointRounding.AwayFromZero),
            Currency = currency,
            Status = InvoiceStatus.Issued,
            IssuedAt = now,
        };
    }

    public Result MarkPaid(DateTimeOffset now)
    {
        if (Status == InvoiceStatus.Paid) return InvoiceErrors.AlreadyPaid;
        Status = InvoiceStatus.Paid;
        PaidAt = now;
        return Result.Success();
    }
}

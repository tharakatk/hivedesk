using HiveDesk.BuildingBlocks.Events;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Results;
using HiveDesk.Modules.Billing.Domain;
using HiveDesk.Modules.Billing.Infrastructure;
using HiveDesk.Modules.Bookings.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HiveDesk.Modules.Billing.Features;

internal sealed record InvoiceDto(
    Guid Id, string Number, Guid BookingId, string MemberId, Guid SpaceId, decimal Hours, decimal HourlyRate,
    decimal Amount, string Currency, string Status, DateTimeOffset IssuedAt, DateTimeOffset? PaidAt);

internal static class InvoiceMapping
{
    public static InvoiceDto ToDto(this Invoice i) => new(
        i.Id, i.Number, i.BookingId, i.MemberId, i.SpaceId, i.Hours, i.HourlyRate, i.Amount, i.Currency,
        i.Status.ToString(), i.IssuedAt, i.PaidAt);
}

// ---- Reaction: a completed booking becomes an invoice -----------------------------

/// <summary>
/// Issues one invoice per completed booking. The outbox may deliver the event
/// more than once, so this checks first and relies on the unique index on
/// BookingId as the final guard.
/// </summary>
internal sealed class IssueInvoiceWhenBookingCompleted(
    BillingDbContext db,
    TimeProvider clock,
    IOptions<BillingOptions> options,
    ILogger<IssueInvoiceWhenBookingCompleted> logger) : IIntegrationEventHandler<BookingCompletedIntegrationEvent>
{
    public async Task Handle(BookingCompletedIntegrationEvent e, CancellationToken cancellationToken)
    {
        if (await db.Invoices.AnyAsync(i => i.BookingId == e.BookingId, cancellationToken))
        {
            return;
        }

        var invoice = Invoice.Issue(e.BookingId, e.MemberId, e.SpaceId, e.StartsAt, e.EndsAt, e.HourlyRate, options.Value.Currency, clock.GetUtcNow());
        db.Invoices.Add(invoice);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Issued invoice {Number} for booking {BookingId}", invoice.Number, e.BookingId);
        }
        catch (DbUpdateException ex) when (BillingDbContext.IsDuplicateInvoice(ex))
        {
            // A concurrent delivery got there first; the invoice exists, which is all we need.
        }
    }
}

// ---- Commands --------------------------------------------------------------------

internal sealed record MarkInvoicePaid(Guid InvoiceId) : ICommand<Result<InvoiceDto>>;

internal sealed class MarkInvoicePaidHandler(BillingDbContext db, TimeProvider clock) : ICommandHandler<MarkInvoicePaid, Result<InvoiceDto>>
{
    public async Task<Result<InvoiceDto>> Handle(MarkInvoicePaid command, CancellationToken cancellationToken)
    {
        var invoice = await db.Invoices.FindAsync([command.InvoiceId], cancellationToken);
        if (invoice is null) return InvoiceErrors.NotFound;

        var paid = invoice.MarkPaid(clock.GetUtcNow());
        if (!paid.IsSuccess) return paid.Error!;

        await db.SaveChangesAsync(cancellationToken);
        return invoice.ToDto();
    }
}

// ---- Queries ---------------------------------------------------------------------

internal sealed record ListInvoices(string? MemberId, string? Status) : IQuery<Result<IReadOnlyList<InvoiceDto>>>;

internal sealed class ListInvoicesHandler(BillingDbContext db) : IQueryHandler<ListInvoices, Result<IReadOnlyList<InvoiceDto>>>
{
    public async Task<Result<IReadOnlyList<InvoiceDto>>> Handle(ListInvoices query, CancellationToken cancellationToken)
    {
        var invoices = db.Invoices.AsNoTracking();
        if (query.MemberId is not null) invoices = invoices.Where(i => i.MemberId == query.MemberId);
        if (Enum.TryParse<InvoiceStatus>(query.Status, ignoreCase: true, out var status)) invoices = invoices.Where(i => i.Status == status);

        var list = await invoices.OrderByDescending(i => i.IssuedAt).Take(500).ToListAsync(cancellationToken);
        return list.Select(i => i.ToDto()).ToList();
    }
}

internal sealed record GetInvoice(Guid InvoiceId, string ActorId, bool ActorIsAdmin) : IQuery<Result<InvoiceDto>>;

internal sealed class GetInvoiceHandler(BillingDbContext db) : IQueryHandler<GetInvoice, Result<InvoiceDto>>
{
    public async Task<Result<InvoiceDto>> Handle(GetInvoice query, CancellationToken cancellationToken)
    {
        var invoice = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == query.InvoiceId, cancellationToken);
        if (invoice is null || (invoice.MemberId != query.ActorId && !query.ActorIsAdmin)) return InvoiceErrors.NotFound;
        return invoice.ToDto();
    }
}

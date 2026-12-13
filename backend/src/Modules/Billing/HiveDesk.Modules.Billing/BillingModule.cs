using HiveDesk.BuildingBlocks.Auth;
using HiveDesk.BuildingBlocks.Http;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Modules;
using HiveDesk.Modules.Billing.Features;
using HiveDesk.Modules.Billing.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HiveDesk.Modules.Billing;

/// <summary>Invoices for completed bookings. Knows Bookings only through its published events.</summary>
public sealed class BillingModule : IModule
{
    public string Name => "Billing";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<BillingDbContext>(configuration, BillingDbContext.SchemaName);
        services.AddHandlersFrom(typeof(BillingModule).Assembly);
        services.Configure<BillingOptions>(configuration.GetSection(BillingOptions.Section));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var invoices = endpoints.MapGroup("/api/invoices").WithTags(Name).RequireAuthorization(Policies.Member);

        invoices.MapGet("/mine", async (ICurrentUser user, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListInvoices(user.Id, null), ct)).ToHttp(TypedResults.Ok))
            .WithSummary("The current member's invoices.");

        invoices.MapGet("/", async (string? status, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new ListInvoices(null, status), ct)).ToHttp(TypedResults.Ok))
            .RequireAuthorization(Policies.Admin)
            .WithSummary("All invoices, optionally filtered by status.");

        invoices.MapGet("/{invoiceId:guid}", async (Guid invoiceId, ICurrentUser user, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new GetInvoice(invoiceId, user.Id, user.IsAdmin), ct)).ToHttp(TypedResults.Ok))
            .WithSummary("Get one invoice (your own, or any as an admin).");

        invoices.MapPost("/{invoiceId:guid}/pay", async (Guid invoiceId, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new MarkInvoicePaid(invoiceId), ct)).ToHttp(TypedResults.Ok))
            .RequireAuthorization(Policies.Admin)
            .WithSummary("Record payment of an invoice.");
    }
}

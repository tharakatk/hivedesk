using HiveDesk.Modules.Billing.Domain;

namespace HiveDesk.UnitTests.Billing;

public sealed class InvoiceTests
{
    private static readonly DateTimeOffset Start = new(2030, 1, 8, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(60, 20.00, 1.00, 20.00)]
    [InlineData(90, 18.50, 1.50, 27.75)]
    [InlineData(45, 33.33, 0.75, 25.00)] // 24.9975 rounds half away from zero
    [InlineData(480, 9.99, 8.00, 79.92)]
    public void Amount_is_hours_times_the_booked_rate(int minutes, double rate, double expectedHours, double expectedAmount)
    {
        var invoice = Invoice.Issue(Guid.NewGuid(), "m-1", Guid.NewGuid(), Start, Start.AddMinutes(minutes), (decimal)rate, "USD", Start);

        invoice.Hours.ShouldBe((decimal)expectedHours);
        invoice.Amount.ShouldBe((decimal)expectedAmount);
        invoice.Status.ShouldBe(InvoiceStatus.Issued);
        invoice.Number.ShouldStartWith("INV-20300108-");
    }

    [Fact]
    public void Can_be_paid_once()
    {
        var invoice = Invoice.Issue(Guid.NewGuid(), "m-1", Guid.NewGuid(), Start, Start.AddHours(1), 10m, "USD", Start);
        var paidAt = Start.AddDays(2);

        invoice.MarkPaid(paidAt).IsSuccess.ShouldBeTrue();
        invoice.MarkPaid(paidAt.AddDays(1)).Error!.Code.ShouldBe("invoice_already_paid");

        invoice.Status.ShouldBe(InvoiceStatus.Paid);
        invoice.PaidAt.ShouldBe(paidAt);
    }
}

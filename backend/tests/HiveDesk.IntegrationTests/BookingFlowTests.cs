using System.Net;
using System.Net.Http.Json;
using HiveDesk.IntegrationTests.Infrastructure;

namespace HiveDesk.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class BookingFlowTests(HiveDeskApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<SpaceView> CreateSpace(string kind = "MeetingRoom", int capacity = 6, decimal rate = 20m)
    {
        var response = await api.Admin().PostAsJsonAsync("/api/spaces",
            new { name = $"Room {Guid.NewGuid():N}"[..13], kind, capacity, hourlyRate = rate }, Ct);
        return await response.ShouldReturn<SpaceView>(HttpStatusCode.Created);
    }

    private static Task<HttpResponseMessage> Book(HttpClient client, Guid spaceId, DateTimeOffset start, DateTimeOffset end) =>
        client.PostAsJsonAsync("/api/bookings", new { spaceId, startsAt = start, endsAt = end }, Ct);

    [Fact]
    public async Task Health_is_public()
    {
        var response = await api.CreateClient().GetAsync("/health", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Anonymous_callers_are_rejected_and_members_cannot_manage_spaces()
    {
        (await api.CreateClient().GetAsync("/api/spaces", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var asMember = await api.Member().PostAsJsonAsync("/api/spaces", new { name = "Mine", kind = "HotDesk", capacity = 1, hourlyRate = 5 }, Ct);
        asMember.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Creating_a_space_validates_input_and_names_are_unique()
    {
        var invalid = await api.Admin().PostAsJsonAsync("/api/spaces", new { name = "", kind = "Sauna", capacity = 1, hourlyRate = -1 }, Ct);
        var problem = await invalid.ShouldFailWith(HttpStatusCode.BadRequest);
        problem.Errors!.Keys.ShouldBe(["name", "kind", "hourlyRate"], ignoreOrder: true);

        var space = await CreateSpace();
        var duplicate = await api.Admin().PostAsJsonAsync("/api/spaces", new { name = space.Name, kind = "HotDesk", capacity = 1, hourlyRate = 5 }, Ct);
        (await duplicate.ShouldFailWith(HttpStatusCode.Conflict)).Code.ShouldBe("space_name_taken");

        var badCapacity = await api.Admin().PostAsJsonAsync("/api/spaces", new { name = "Big desk", kind = "HotDesk", capacity = 4, hourlyRate = 5 }, Ct);
        (await badCapacity.ShouldFailWith(HttpStatusCode.BadRequest)).Code.ShouldBe("capacity_out_of_range");
    }

    [Fact]
    public async Task Overlapping_bookings_are_refused_but_back_to_back_ones_are_fine()
    {
        var space = await CreateSpace();
        var start = api.NextHour(2);

        var first = await Book(api.Member(), space.Id, start, start.AddHours(2));
        await first.ShouldReturn<BookingView>(HttpStatusCode.Created);

        var overlapping = await Book(api.Member(), space.Id, start.AddHours(1), start.AddHours(3));
        (await overlapping.ShouldFailWith(HttpStatusCode.Conflict)).Code.ShouldBe("slot_taken");

        var backToBack = await Book(api.Member(), space.Id, start.AddHours(2), start.AddHours(3));
        await backToBack.ShouldReturn<BookingView>(HttpStatusCode.Created);

        var date = DateOnly.FromDateTime(start.UtcDateTime);
        var busy = await api.Member().GetFromJsonAsync<List<SlotView>>($"/api/bookings/availability?spaceId={space.Id}&date={date:yyyy-MM-dd}", Ct);
        busy!.Select(s => s.StartsAt).ShouldBe([start, start.AddHours(2)]);
    }

    [Fact]
    public async Task Concurrent_requests_for_the_same_slot_produce_exactly_one_booking()
    {
        var space = await CreateSpace();
        var start = api.NextHour(5);

        // Several requests race past the handler's overlap check together; the
        // PostgreSQL exclusion constraint is what stops all but one of them.
        var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Book(api.Member(), space.Id, start, start.AddHours(1))));

        attempts.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        attempts.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(7);
    }

    [Fact]
    public async Task Checking_out_issues_an_invoice_through_the_outbox()
    {
        var space = await CreateSpace(rate: 18.50m);
        var memberId = "member-" + Guid.NewGuid().ToString("N")[..6];
        var member = api.Member(memberId);
        var start = api.NextHour(1);
        var booking = await (await Book(member, space.Id, start, start.AddMinutes(90))).ShouldReturn<BookingView>(HttpStatusCode.Created);

        // The space gets more expensive afterwards; the booking keeps its price.
        (await api.Admin().PutAsJsonAsync($"/api/spaces/{space.Id}/rate", new { hourlyRate = 99m }, Ct)).EnsureSuccessStatusCode();

        var early = await api.Admin().PostAsync($"/api/bookings/{booking.Id}/complete", null, Ct);
        (await early.ShouldFailWith(HttpStatusCode.Conflict)).Code.ShouldBe("booking_not_started");

        api.Clock.SetUtcNow(start.AddMinutes(90));
        var completed = await (await api.Admin().PostAsync($"/api/bookings/{booking.Id}/complete", null, Ct)).ShouldReturn<BookingView>(HttpStatusCode.OK);
        completed.Status.ShouldBe("Completed");

        var invoice = await HttpExtensions.Eventually(async () =>
            (await member.GetFromJsonAsync<List<InvoiceView>>("/api/invoices/mine", Ct))!.SingleOrDefault(i => i.BookingId == booking.Id));
        invoice.Hours.ShouldBe(1.5m);
        invoice.HourlyRate.ShouldBe(18.50m);
        invoice.Amount.ShouldBe(27.75m);
        invoice.Status.ShouldBe("Issued");

        var paid = await (await api.Admin().PostAsync($"/api/invoices/{invoice.Id}/pay", null, Ct)).ShouldReturn<InvoiceView>(HttpStatusCode.OK);
        paid.Status.ShouldBe("Paid");
        (await api.Member().GetAsync($"/api/invoices/{invoice.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Deactivating_a_space_cancels_its_upcoming_bookings()
    {
        var space = await CreateSpace();
        var member = api.Member();
        var start = api.NextHour(3);
        var booking = await (await Book(member, space.Id, start, start.AddHours(1))).ShouldReturn<BookingView>(HttpStatusCode.Created);

        (await api.Admin().PostAsync($"/api/spaces/{space.Id}/deactivate", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var cancelled = await HttpExtensions.Eventually(async () =>
        {
            var current = await member.GetFromJsonAsync<BookingView>($"/api/bookings/{booking.Id}", Ct);
            return current!.Status == "Cancelled" ? current : null;
        });
        cancelled.CancellationReason.ShouldBe("The space was taken out of service.");

        var refused = await Book(member, space.Id, start.AddHours(2), start.AddHours(3));
        (await refused.ShouldFailWith(HttpStatusCode.Conflict)).Code.ShouldBe("space_inactive");
    }

    [Fact]
    public async Task Members_see_and_cancel_only_their_own_bookings()
    {
        var space = await CreateSpace();
        var owner = api.Member();
        var stranger = api.Member();
        var start = api.NextHour(4);
        var booking = await (await Book(owner, space.Id, start, start.AddHours(1))).ShouldReturn<BookingView>(HttpStatusCode.Created);

        (await stranger.GetAsync($"/api/bookings/{booking.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var strangerCancel = await stranger.PostAsJsonAsync($"/api/bookings/{booking.Id}/cancel", new { reason = "mine now" }, Ct);
        (await strangerCancel.ShouldFailWith(HttpStatusCode.Forbidden)).Code.ShouldBe("not_booking_owner");

        var cancelled = await (await owner.PostAsJsonAsync($"/api/bookings/{booking.Id}/cancel", new { reason = "Plans changed" }, Ct))
            .ShouldReturn<BookingView>(HttpStatusCode.OK);
        cancelled.Status.ShouldBe("Cancelled");

        // A cancelled booking frees the slot.
        await (await Book(stranger, space.Id, start, start.AddHours(1))).ShouldReturn<BookingView>(HttpStatusCode.Created);
    }
}

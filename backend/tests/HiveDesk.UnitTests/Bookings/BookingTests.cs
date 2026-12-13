using HiveDesk.Modules.Bookings.Domain;

namespace HiveDesk.UnitTests.Bookings;

public sealed class BookingTests
{
    private static readonly DateTimeOffset Now = new(2030, 1, 7, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Tomorrow10 = new(2030, 1, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid SpaceId = Guid.NewGuid();
    private const string Member = "member-1";

    private static Booking Book(DateTimeOffset start, TimeSpan length, decimal rate = 20m) =>
        Booking.Create(SpaceId, Member, start, start + length, rate, Now).Value;

    [Theory]
    [InlineData(0, 15, "bad_duration")]           // shorter than 30 minutes
    [InlineData(0, 8 * 60 + 15, "bad_duration")]  // longer than 8 hours
    [InlineData(5, 60, "not_aligned")]            // not on a 15-minute boundary
    [InlineData(0, 50, "not_aligned")]            // ends off a boundary
    public void Rejects_invalid_windows(int startOffsetMinutes, int lengthMinutes, string expectedCode)
    {
        var start = Tomorrow10.AddMinutes(startOffsetMinutes);

        var result = Booking.Create(SpaceId, Member, start, start.AddMinutes(lengthMinutes), 20m, Now);

        result.Error!.Code.ShouldBe(expectedCode);
    }

    [Fact]
    public void End_must_be_after_start()
    {
        Booking.Create(SpaceId, Member, Tomorrow10, Tomorrow10, 20m, Now).Error!.Code.ShouldBe("end_before_start");
        Booking.Create(SpaceId, Member, Tomorrow10, Tomorrow10.AddHours(-1), 20m, Now).Error!.Code.ShouldBe("end_before_start");
    }

    [Fact]
    public void Must_start_in_the_future_and_within_the_booking_horizon()
    {
        var past = Now.AddHours(-1);
        Booking.Create(SpaceId, Member, past, past.AddHours(1), 20m, Now).Error!.Code.ShouldBe("start_in_past");

        var tooFar = new DateTimeOffset(2030, 6, 3, 10, 0, 0, TimeSpan.Zero);
        Booking.Create(SpaceId, Member, tooFar, tooFar.AddHours(1), 20m, Now).Error!.Code.ShouldBe("start_too_far_ahead");
    }

    [Fact]
    public void Normalises_times_to_utc_and_prices_from_the_rate_snapshot()
    {
        var localStart = new DateTimeOffset(2030, 1, 8, 15, 30, 0, TimeSpan.FromHours(5.5)); // 10:00 UTC

        var booking = Booking.Create(SpaceId, Member, localStart, localStart.AddMinutes(90), 18.50m, Now).Value;

        booking.StartsAt.ShouldBe(Tomorrow10);
        booking.StartsAt.Offset.ShouldBe(TimeSpan.Zero);
        booking.Status.ShouldBe(BookingStatus.Confirmed);
        booking.Price.ShouldBe(27.75m);
    }

    [Fact]
    public void Half_open_ranges_let_back_to_back_bookings_coexist()
    {
        var booking = Book(Tomorrow10, TimeSpan.FromHours(1));

        booking.Overlaps(Tomorrow10.AddHours(1), Tomorrow10.AddHours(2)).ShouldBeFalse();
        booking.Overlaps(Tomorrow10.AddHours(-1), Tomorrow10).ShouldBeFalse();
        booking.Overlaps(Tomorrow10.AddMinutes(45), Tomorrow10.AddHours(2)).ShouldBeTrue();
        booking.Overlaps(Tomorrow10.AddMinutes(-15), Tomorrow10.AddMinutes(15)).ShouldBeTrue();
    }

    [Fact]
    public void Only_the_owner_or_an_admin_can_cancel()
    {
        var booking = Book(Tomorrow10, TimeSpan.FromHours(1));

        booking.Cancel("someone-else", actorIsAdmin: false, null, Now).Error!.Code.ShouldBe("not_booking_owner");
        booking.Cancel(Member, actorIsAdmin: false, null, Now).IsSuccess.ShouldBeTrue();

        booking.Status.ShouldBe(BookingStatus.Cancelled);
        booking.CancellationReason.ShouldBe("Cancelled by the member.");
        booking.Cancel(Member, actorIsAdmin: false, null, Now).Error!.Code.ShouldBe("booking_not_confirmed");
    }

    [Fact]
    public void Members_cannot_cancel_once_started_but_admins_can()
    {
        var booking = Book(Tomorrow10, TimeSpan.FromHours(2));
        var during = Tomorrow10.AddMinutes(30);

        booking.Cancel(Member, actorIsAdmin: false, null, during).Error!.Code.ShouldBe("booking_already_started");
        booking.Cancel("admin-1", actorIsAdmin: true, "Burst pipe", during).IsSuccess.ShouldBeTrue();
        booking.CancellationReason.ShouldBe("Burst pipe");
    }

    [Fact]
    public void Completing_raises_an_event_carrying_the_rate_snapshot()
    {
        var booking = Book(Tomorrow10, TimeSpan.FromHours(3), rate: 12.5m);

        booking.Complete(Tomorrow10.AddMinutes(-1)).Error!.Code.ShouldBe("booking_not_started");
        booking.Complete(Tomorrow10.AddHours(3)).IsSuccess.ShouldBeTrue();

        booking.Status.ShouldBe(BookingStatus.Completed);
        var completed = booking.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<BookingCompleted>();
        completed.HourlyRate.ShouldBe(12.5m);
        completed.EndsAt.ShouldBe(Tomorrow10.AddHours(3));
        booking.Complete(Tomorrow10.AddHours(4)).Error!.Code.ShouldBe("booking_not_confirmed");
    }

    [Fact]
    public void Withdrawing_a_space_cancels_only_bookings_that_have_not_started()
    {
        var upcoming = Book(Tomorrow10, TimeSpan.FromHours(1));
        var started = Book(Tomorrow10, TimeSpan.FromHours(1));

        upcoming.CancelBecauseSpaceWithdrawn(Now).ShouldBeTrue();
        started.CancelBecauseSpaceWithdrawn(Tomorrow10.AddMinutes(10)).ShouldBeFalse();

        upcoming.Status.ShouldBe(BookingStatus.Cancelled);
        started.Status.ShouldBe(BookingStatus.Confirmed);
        upcoming.CancelBecauseSpaceWithdrawn(Now).ShouldBeFalse(); // idempotent
    }
}

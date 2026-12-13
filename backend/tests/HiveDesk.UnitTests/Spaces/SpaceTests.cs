using HiveDesk.Modules.Spaces.Domain;

namespace HiveDesk.UnitTests.Spaces;

public sealed class SpaceTests
{
    private static readonly DateTimeOffset Now = new(2030, 1, 7, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("HotDesk", 1, true)]
    [InlineData("HotDesk", 2, false)]
    [InlineData("PrivateOffice", 12, true)]
    [InlineData("PrivateOffice", 13, false)]
    [InlineData("MeetingRoom", 1, false)]
    [InlineData("MeetingRoom", 30, true)]
    public void Capacity_must_suit_the_kind_of_space(string kindName, int capacity, bool valid)
    {
        var kind = Enum.Parse<SpaceKind>(kindName);
        var result = Space.Create("Room", kind, capacity, 10m, Now);

        result.IsSuccess.ShouldBe(valid);
        if (!valid)
        {
            result.Error!.Code.ShouldBe("capacity_out_of_range");
        }
    }

    [Fact]
    public void A_new_space_is_active_with_a_trimmed_name_and_rounded_rate()
    {
        var space = Space.Create("  Orchard Room ", SpaceKind.MeetingRoom, 8, 24.999m, Now).Value;

        space.Name.ShouldBe("Orchard Room");
        space.HourlyRate.ShouldBe(25.00m);
        space.IsActive.ShouldBeTrue();
        space.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Deactivating_raises_an_event_once()
    {
        var space = Space.Create("Desk 1", SpaceKind.HotDesk, 1, 8m, Now).Value;

        space.Deactivate().IsSuccess.ShouldBeTrue();
        space.Deactivate().Error!.Code.ShouldBe("space_already_inactive");

        space.IsActive.ShouldBeFalse();
        space.DomainEvents.ShouldHaveSingleItem().ShouldBe(new SpaceDeactivated(space.Id));
    }

    [Fact]
    public void An_inactive_space_cannot_be_repriced()
    {
        var space = Space.Create("Desk 2", SpaceKind.HotDesk, 1, 8m, Now).Value;
        space.Deactivate();

        space.ChangeRate(9m).Error!.Code.ShouldBe("space_inactive");
        space.HourlyRate.ShouldBe(8m);
    }
}

using ClockIn.Api.Domain;
using ClockIn.Api.Events;
using Xunit;

namespace ClockIn.Api.Tests;

public class StaffAggregateTests
{
    private static StaffAggregate Registered() =>
        StaffAggregate.FromEvents([new StaffRegistered("00312", "P. Moyo", "Teacher")]);

    [Fact]
    public void FromEvents_with_no_events_is_unregistered()
    {
        var aggregate = StaffAggregate.FromEvents([]);

        Assert.False(aggregate.IsRegistered);
        Assert.False(aggregate.IsActive);
    }

    [Fact]
    public void Update_changes_name_and_position()
    {
        var aggregate = Registered();

        var evt = aggregate.UpdateStaff("P. Moyo-Ncube", "Head of Department");

        Assert.Equal("P. Moyo-Ncube", aggregate.Name);
        Assert.Equal("Head of Department", aggregate.Position);
        Assert.Equal("P. Moyo-Ncube", evt.Name);
        Assert.Equal("Head of Department", evt.Position);
    }

    [Fact]
    public void Update_before_registration_throws()
    {
        var aggregate = StaffAggregate.FromEvents([]);

        Assert.Throws<InvalidOperationException>(
            () => aggregate.UpdateStaff("P. Moyo", "Teacher"));
    }

    [Fact]
    public void Update_on_inactive_staff_still_works()
    {
        var aggregate = Registered();
        aggregate.DeactivateStaff();

        aggregate.UpdateStaff("P. Moyo", "HOD — Maths");

        Assert.False(aggregate.IsActive);
        Assert.Equal("HOD — Maths", aggregate.Position);
    }

    [Fact]
    public void Reactivate_flips_inactive_staff_back()
    {
        var aggregate = Registered();
        aggregate.DeactivateStaff();

        aggregate.ReactivateStaff();

        Assert.True(aggregate.IsActive);
    }

    [Fact]
    public void Reactivate_active_staff_throws()
    {
        var aggregate = Registered();

        Assert.Throws<InvalidOperationException>(() => aggregate.ReactivateStaff());
    }

    [Fact]
    public void Reactivate_before_registration_throws()
    {
        var aggregate = StaffAggregate.FromEvents([]);

        Assert.Throws<InvalidOperationException>(() => aggregate.ReactivateStaff());
    }

    [Fact]
    public void Replay_with_update_and_reactivate_yields_latest_state()
    {
        var aggregate = StaffAggregate.FromEvents(
        [
            new StaffRegistered("00312", "P. Moyo", "Teacher"),
            new StaffUpdated("P. Moyo", "Deputy Head"),
            new StaffDeactivated(),
            new StaffReactivated(),
        ]);

        Assert.True(aggregate.IsActive);
        Assert.Equal("Deputy Head", aggregate.Position);
    }
}

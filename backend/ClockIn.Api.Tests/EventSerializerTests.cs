using ClockIn.Api.Events;
using Xunit;

namespace ClockIn.Api.Tests;

public class EventSerializerTests
{
    private static readonly DateTimeOffset OccurredAt =
        new(2026, 12, 19, 7, 15, 30, TimeSpan.FromHours(3));

    public static TheoryData<object> AllEvents => new()
    {
        new StaffRegistered("EC-001", "Amina Wanjiru", "Teacher"),
        new StaffDeactivated(),
        new ClockedIn(OccurredAt, "photos/2026-12-19/abc.jpg", "kiosk-01"),
        new ClockedIn(OccurredAt, null, null),
        new ErrandStarted("school", OccurredAt),
        new ErrandEnded(OccurredAt.AddMinutes(25)),
        new ClockedOut(OccurredAt.AddHours(9)),
        new PunchCorrected(
            Guid.CreateVersion7(),
            "clockin",
            OccurredAt,
            "Forgot to clock in",
            "admin@school"),
        new SchoolConfigured(
            new TimeOnly(7, 0),
            new TimeOnly(8, 0),
            new TimeOnly(7, 30),
            new TimeOnly(16, 30),
            "Mon,Tue,Wed,Thu,Fri"),
        new NonWorkingDayMarked(new DateOnly(2026, 12, 25), "holiday"),
    };

    [Theory]
    [MemberData(nameof(AllEvents))]
    public void Serialize_then_deserialize_round_trips(object evt)
    {
        var (type, payload) = EventSerializer.Serialize(evt);

        Assert.Equal(evt.GetType().Name, type);

        var roundTripped = EventSerializer.Deserialize(type, payload);

        Assert.IsType(evt.GetType(), roundTripped);
        Assert.Equal(evt, roundTripped);
    }

    [Fact]
    public void Serialize_preserves_pascal_case_property_names()
    {
        var staff = new StaffRegistered("EC-001", "Amina Wanjiru", "Teacher");

        var (_, payload) = EventSerializer.Serialize(staff);

        Assert.Contains("\"EcNumber\"", payload);
        Assert.Contains("\"Name\"", payload);
        Assert.Contains("\"Position\"", payload);
        Assert.DoesNotContain("\"ecNumber\"", payload);
    }

    [Fact]
    public void Deserialize_unknown_type_throws_unknown_event_type_exception()
    {
        var ex = Assert.Throws<UnknownEventTypeException>(() =>
            EventSerializer.Deserialize("MysteryHappened", "{}"));

        Assert.Equal("MysteryHappened", ex.EventType);
    }

    [Fact]
    public void Serialize_unknown_type_throws_unknown_event_type_exception()
    {
        Assert.Throws<UnknownEventTypeException>(() =>
            EventSerializer.Serialize(new { EcNumber = "EC-001" }));
    }
}

using System.Text.Json;

namespace ClockIn.Api.Events;

public static class EventSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
    };

    private static readonly IReadOnlyDictionary<Type, string> TypeNames = new Dictionary<Type, string>
    {
        [typeof(StaffRegistered)] = nameof(StaffRegistered),
        [typeof(StaffDeactivated)] = nameof(StaffDeactivated),
        [typeof(StaffUpdated)] = nameof(StaffUpdated),
        [typeof(StaffReactivated)] = nameof(StaffReactivated),
        [typeof(ClockedIn)] = nameof(ClockedIn),
        [typeof(ErrandStarted)] = nameof(ErrandStarted),
        [typeof(ErrandEnded)] = nameof(ErrandEnded),
        [typeof(ClockedOut)] = nameof(ClockedOut),
        [typeof(PunchCorrected)] = nameof(PunchCorrected),
        [typeof(SchoolConfigured)] = nameof(SchoolConfigured),
        [typeof(NonWorkingDayMarked)] = nameof(NonWorkingDayMarked),
    }.AsReadOnly();

    private static readonly IReadOnlyDictionary<string, Type> EventTypes =
        TypeNames.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    public static (string Type, string Payload) Serialize<T>(T evt)
    {
        ArgumentNullException.ThrowIfNull(evt);

        var runtimeType = evt.GetType();
        if (!TypeNames.TryGetValue(runtimeType, out var typeName))
        {
            throw new UnknownEventTypeException(runtimeType.Name);
        }

        var payload = JsonSerializer.Serialize(evt, runtimeType, JsonOptions);
        return (typeName, payload);
    }

    public static object Deserialize(string type, string payload)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(payload);

        if (!EventTypes.TryGetValue(type, out var eventType))
        {
            throw new UnknownEventTypeException(type);
        }

        var evt = JsonSerializer.Deserialize(payload, eventType, JsonOptions);
        return evt ?? throw new JsonException($"Payload for event type '{type}' deserialized to null.");
    }
}

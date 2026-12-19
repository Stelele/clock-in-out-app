namespace ClockIn.Api.Domain;

public sealed record DecideResult(IReadOnlyList<object> Events, DomainError? Error)
{
    public bool IsSuccess => Error is null;

    public static DecideResult Success(params object[] events) => new(events, null);

    public static DecideResult Failure(string code, string message) =>
        new(Array.Empty<object>(), new DomainError(code, message));
}

namespace ClockIn.Api.Domain;

public sealed class DuplicateEcNumberException : InvalidOperationException
{
    public DuplicateEcNumberException(string ecNumber)
        : base($"Staff with EC number '{ecNumber}' is already registered.")
    {
        EcNumber = ecNumber;
    }

    public string EcNumber { get; }
}

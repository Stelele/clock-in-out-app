using ClockIn.Api.Events;

namespace ClockIn.Api.Domain;

public sealed class StaffAggregate
{
    private StaffAggregate()
    {
    }

    public bool IsRegistered => EcNumber is not null;
    public bool IsActive { get; private set; }
    public string? EcNumber { get; private set; }
    public string? Name { get; private set; }
    public string? Position { get; private set; }

    public static StaffAggregate FromEvents(IEnumerable<object> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var aggregate = new StaffAggregate();
        foreach (var evt in events)
        {
            aggregate.Apply(evt);
        }

        return aggregate;
    }

    public StaffRegistered RegisterStaff(string ecNumber, string name, string position)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ecNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(position);

        if (IsRegistered)
        {
            throw new DuplicateEcNumberException(ecNumber);
        }

        var evt = new StaffRegistered(ecNumber, name, position);
        Apply(evt);
        return evt;
    }

    public StaffDeactivated DeactivateStaff()
    {
        if (!IsRegistered)
        {
            throw new InvalidOperationException("Cannot deactivate staff before registration.");
        }

        if (!IsActive)
        {
            throw new InvalidOperationException(
                $"Staff with EC number '{EcNumber}' is already deactivated.");
        }

        var evt = new StaffDeactivated();
        Apply(evt);
        return evt;
    }

    public StaffUpdated UpdateStaff(string name, string position)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(position);

        if (!IsRegistered)
        {
            throw new InvalidOperationException("Cannot update staff before registration.");
        }

        var evt = new StaffUpdated(name, position);
        Apply(evt);
        return evt;
    }

    public StaffReactivated ReactivateStaff()
    {
        if (!IsRegistered)
        {
            throw new InvalidOperationException("Cannot reactivate staff before registration.");
        }

        if (IsActive)
        {
            throw new InvalidOperationException(
                $"Staff with EC number '{EcNumber}' is already active.");
        }

        var evt = new StaffReactivated();
        Apply(evt);
        return evt;
    }

    private void Apply(object evt)
    {
        ArgumentNullException.ThrowIfNull(evt);

        switch (evt)
        {
            case StaffRegistered registered:
                if (IsRegistered)
                {
                    throw new DuplicateEcNumberException(registered.EcNumber);
                }

                EcNumber = registered.EcNumber;
                Name = registered.Name;
                Position = registered.Position;
                IsActive = true;
                break;

            case StaffDeactivated:
                if (!IsRegistered)
                {
                    throw new InvalidOperationException(
                        "Cannot apply StaffDeactivated before StaffRegistered.");
                }

                if (!IsActive)
                {
                    throw new InvalidOperationException(
                        $"Cannot apply StaffDeactivated; staff with EC number '{EcNumber}' is already inactive.");
                }

                IsActive = false;
                break;

            case StaffUpdated updated:
                if (!IsRegistered)
                {
                    throw new InvalidOperationException(
                        "Cannot apply StaffUpdated before StaffRegistered.");
                }

                Name = updated.Name;
                Position = updated.Position;
                break;

            case StaffReactivated:
                if (!IsRegistered)
                {
                    throw new InvalidOperationException(
                        "Cannot apply StaffReactivated before StaffRegistered.");
                }

                if (IsActive)
                {
                    throw new InvalidOperationException(
                        $"Cannot apply StaffReactivated; staff with EC number '{EcNumber}' is already active.");
                }

                IsActive = true;
                break;

            default:
                throw new ArgumentException(
                    $"Unsupported staff event type '{evt.GetType().Name}'.",
                    nameof(evt));
        }
    }
}

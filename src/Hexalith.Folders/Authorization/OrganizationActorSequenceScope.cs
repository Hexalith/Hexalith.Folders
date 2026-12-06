using System.Threading;

namespace Hexalith.Folders.Authorization;

/// <summary>Exposes the trusted current actor head to authorization within one domain invocation.</summary>
public static class OrganizationActorSequenceScope
{
    private static readonly AsyncLocal<Slot?> Current = new();

    /// <summary>Opens a mutable async-flow slot so a nested async admission stage can publish a head visible to sibling stages and processors.</summary>
    internal static IDisposable OpenSlot()
    {
        Slot? previous = Current.Value;
        Slot slot = new(previous?.Value);
        Current.Value = slot;
        return new SlotLease(previous, slot);
    }

    /// <summary>Enters the verified organization actor head for the current asynchronous flow.</summary>
    internal static IDisposable Enter(string tenantId, string organizationId, long sequence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        SequenceObservation observation = new(tenantId, organizationId, sequence);
        Slot? slot = Current.Value;
        if (slot is not null)
        {
            SequenceObservation? previous = slot.Value;
            slot.Value = observation;
            return new SlotScope(slot, previous, observation);
        }

        Slot standalone = new(observation);
        Current.Value = standalone;
        return new SlotLease(null, standalone);
    }

    /// <summary>Gets the current head only when both organization actor identity segments match.</summary>
    public static bool TryGet(string tenantId, string organizationId, out long sequence)
    {
        SequenceObservation? current = Current.Value?.Value;
        if (current is not null
            && string.Equals(current.TenantId, tenantId, StringComparison.Ordinal)
            && string.Equals(current.OrganizationId, organizationId, StringComparison.Ordinal))
        {
            sequence = current.Sequence;
            return true;
        }

        sequence = 0;
        return false;
    }

    private sealed record SequenceObservation(string TenantId, string OrganizationId, long Sequence);

    private sealed class Slot(SequenceObservation? value)
    {
        public SequenceObservation? Value { get; set; } = value;
    }

    private sealed class SlotScope(Slot slot, SequenceObservation? previous, SequenceObservation owned) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (ReferenceEquals(slot.Value, owned))
            {
                slot.Value = previous;
            }
        }
    }

    private sealed class SlotLease(Slot? previous, Slot owned) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            owned.Value = null;
            if (ReferenceEquals(Current.Value, owned))
            {
                Current.Value = previous;
            }
        }
    }
}

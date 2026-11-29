using System.Threading;

using Hexalith.Folders.Aggregates.Organization;

namespace Hexalith.Folders.Queries.ProviderReadiness;

/// <summary>
/// Carries one freshly verified write-once provider binding into the immediately following
/// provider discovery or repository-binding validation call so target resolution does not
/// repeat an identical authority read within the same operation turn. Bound to its issuing
/// <see cref="IProviderReadinessBindingReader"/>, consumed at most once, and invalidated on disposal.
/// </summary>
internal static class VerifiedProviderBindingScope
{
    private static readonly AsyncLocal<ScopeState?> CurrentState = new();

    /// <summary>Enters a single-use verified provider binding scope for the active provider call.</summary>
    /// <param name="reader">The binding reader instance that verified <paramref name="binding"/>.</param>
    /// <param name="binding">The freshly verified write-once organization provider binding.</param>
    /// <param name="correlationId">The correlation identifier of the enclosing operation.</param>
    /// <returns>A disposable scope that invalidates and restores any prior active scope on exit.</returns>
    public static IDisposable Enter(
        IProviderReadinessBindingReader reader,
        OrganizationProviderBinding binding,
        string correlationId)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        ScopeState? prior = CurrentState.Value;
        ScopeState state = new(reader, binding, correlationId, prior);
        CurrentState.Value = state;
        return new ScopeLease(state);
    }

    /// <summary>
    /// Atomically consumes the single-use verified provider binding when the issuing reader and
    /// every scope identity field match the target-resolution request.
    /// </summary>
    /// <param name="reader">The target resolver's configured binding reader instance.</param>
    /// <param name="managedTenantId">The authoritative managed tenant identifier.</param>
    /// <param name="organizationId">The authoritative organization identifier.</param>
    /// <param name="providerBindingRef">The provider binding reference.</param>
    /// <param name="correlationId">The operation correlation identifier.</param>
    /// <param name="binding">The consumed verified binding when the scope matches.</param>
    /// <returns><c>true</c> if the scope matched and was consumed; otherwise <c>false</c>.</returns>
    public static bool TryConsume(
        IProviderReadinessBindingReader reader,
        string managedTenantId,
        string organizationId,
        string providerBindingRef,
        string correlationId,
        out OrganizationProviderBinding? binding)
    {
        ArgumentNullException.ThrowIfNull(reader);
        binding = null;
        if (string.IsNullOrWhiteSpace(managedTenantId)
            || string.IsNullOrWhiteSpace(organizationId)
            || string.IsNullOrWhiteSpace(providerBindingRef)
            || string.IsNullOrWhiteSpace(correlationId))
        {
            return false;
        }

        ScopeState? state = CurrentState.Value;
        if (state is null || !state.Matches(reader, managedTenantId, organizationId, providerBindingRef, correlationId))
        {
            return false;
        }

        if (!state.TryTake())
        {
            return false;
        }

        binding = state.Binding;
        return true;
    }

    private sealed class ScopeState(
        IProviderReadinessBindingReader reader,
        OrganizationProviderBinding binding,
        string expectedCorrelationId,
        ScopeState? prior)
    {
        private int _consumed;
        private int _disposed;

        public IProviderReadinessBindingReader Reader { get; } = reader;

        public OrganizationProviderBinding Binding { get; } = binding;

        public ScopeState? Prior { get; } = prior;

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public bool Matches(
            IProviderReadinessBindingReader candidateReader,
            string managedTenantId,
            string organizationId,
            string providerBindingRef,
            string correlationId)
            => Volatile.Read(ref _consumed) == 0
                && Volatile.Read(ref _disposed) == 0
                && ReferenceEquals(Reader, candidateReader)
                && string.Equals(Binding.ManagedTenantId, managedTenantId, StringComparison.Ordinal)
                && string.Equals(Binding.OrganizationId, organizationId, StringComparison.Ordinal)
                && string.Equals(Binding.ProviderBindingRef, providerBindingRef, StringComparison.Ordinal)
                && string.Equals(expectedCorrelationId, correlationId, StringComparison.Ordinal);

        public bool TryTake() => Interlocked.CompareExchange(ref _consumed, 1, 0) == 0;

        public void MarkDisposed()
        {
            _ = Interlocked.Exchange(ref _disposed, 1);
            _ = TryTake();
        }
    }

    private sealed class ScopeLease(ScopeState owned) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            owned.MarkDisposed();
            if (ReferenceEquals(CurrentState.Value, owned))
            {
                ScopeState? next = owned.Prior;
                while (next is not null && next.IsDisposed)
                {
                    next = next.Prior;
                }

                CurrentState.Value = next;
            }
        }
    }
}

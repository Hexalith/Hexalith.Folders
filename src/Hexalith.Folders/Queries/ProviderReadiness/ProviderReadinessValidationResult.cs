using System.Runtime.CompilerServices;

using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Providers.Abstractions;

namespace Hexalith.Folders.Queries.ProviderReadiness;

public sealed record ProviderReadinessValidationResult(
    ProviderReadinessResultCode Code,
    string Status,
    string ReasonCode,
    string SafeRemediationCode,
    bool Retryable,
    TimeSpan? RetryAfter,
    string RemediationCategory,
    string CorrelationId,
    string? ProviderReference,
    string? ProviderBindingRef,
    string? CapabilityProfileRef,
    ProviderReadinessCapabilityEvidence? Evidence,
    ProviderReadinessFreshness Freshness,
    ProviderFailureCategory FailureCategory,
    string CategoryCode)
{
    private static readonly ConditionalWeakTable<ProviderReadinessValidationResult, ResolvedBindingAttachment> ResolvedBindings = new();

    /// <summary>
    /// Associates the freshly verified provider binding observed during a successful readiness
    /// validation without altering record equality, hash code, JSON serialization, or string formatting.
    /// </summary>
    /// <param name="binding">The freshly verified binding observed for this result.</param>
    /// <param name="reader">The optional binding reader instance that verified <paramref name="binding"/>.</param>
    /// <returns>This <see cref="ProviderReadinessValidationResult"/> instance.</returns>
    internal ProviderReadinessValidationResult WithResolvedBinding(
        OrganizationProviderBinding binding,
        IProviderReadinessBindingReader? reader = null)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ResolvedBindings.AddOrUpdate(this, new ResolvedBindingAttachment(binding, reader));
        return this;
    }

    /// <summary>
    /// Gets the freshly verified provider binding previously attached to this result, if any.
    /// </summary>
    /// <returns>The attached <see cref="OrganizationProviderBinding"/>, or <c>null</c> when absent.</returns>
    internal OrganizationProviderBinding? TryGetResolvedBinding()
        => ResolvedBindings.TryGetValue(this, out ResolvedBindingAttachment? attachment) ? attachment.Binding : null;

    /// <summary>
    /// Gets the freshly verified provider binding and its optional issuing reader previously attached to this result.
    /// </summary>
    /// <param name="binding">The attached provider binding, or <c>null</c> when absent.</param>
    /// <param name="reader">The optional issuing binding reader recorded alongside <paramref name="binding"/>.</param>
    /// <returns><c>true</c> when a resolved binding attachment is present; otherwise <c>false</c>.</returns>
    internal bool TryGetResolvedBinding(
        out OrganizationProviderBinding? binding,
        out IProviderReadinessBindingReader? reader)
    {
        if (ResolvedBindings.TryGetValue(this, out ResolvedBindingAttachment? attachment))
        {
            binding = attachment.Binding;
            reader = attachment.Reader;
            return true;
        }

        binding = null;
        reader = null;
        return false;
    }

    private sealed record ResolvedBindingAttachment(
        OrganizationProviderBinding Binding,
        IProviderReadinessBindingReader? Reader);
}

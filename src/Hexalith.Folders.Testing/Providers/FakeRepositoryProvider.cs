using Hexalith.Folders.Providers.Abstractions;

namespace Hexalith.Folders.Testing.Providers;

/// <summary>
/// Supplies deterministic outcomes for one repository operation. This test double passes synthetic
/// evidence through unchanged so callers exercise their own redaction. It cannot qualify a live adapter.
/// </summary>
internal sealed class FakeRepositoryProvider : IGitProvider
{
    private readonly Func<ProviderRepositoryCreationRequest, ProviderRepositoryCreationResult>? _create;
    private readonly Func<ProviderRepositoryBindingRequest, ProviderRepositoryBindingResult>? _bind;

    private FakeRepositoryProvider(
        Func<ProviderRepositoryCreationRequest, ProviderRepositoryCreationResult>? create = null,
        Func<ProviderRepositoryBindingRequest, ProviderRepositoryBindingResult>? bind = null,
        string providerFamily = "github",
        string providerKey = "github")
    {
        _create = create;
        _bind = bind;
        ProviderFamily = providerFamily;
        ProviderKey = providerKey;
    }

    /// <inheritdoc/>
    public string ProviderFamily { get; }

    /// <inheritdoc/>
    public string ProviderKey { get; }

    /// <summary>Simulates a new repository with the supplied opaque identifiers.</summary>
    internal static FakeRepositoryProvider Created(
        string safeTargetFingerprint = "safe-target-a",
        string? canonicalRepositoryId = null,
        string providerFamily = "github",
        string providerKey = "github")
        => new(
            create: request => ProviderRepositoryCreationResult.Success(request, false, safeTargetFingerprint, canonicalRepositoryId),
            providerFamily: providerFamily,
            providerKey: providerKey);

    /// <summary>Simulates a create replay with optional evidence from a prior operation.</summary>
    internal static FakeRepositoryProvider EquivalentExisting(
        string safeTargetFingerprint = "safe-target-a",
        string? priorSafeOutcomeFingerprint = null,
        string? priorOperationReference = null)
        => new(create: request => ProviderRepositoryCreationResult.Success(
            request, true, safeTargetFingerprint, "101", priorSafeOutcomeFingerprint, priorOperationReference));

    /// <summary>Simulates a definitive, unknown or reconciliation-required creation result.</summary>
    internal static FakeRepositoryProvider CreationFailure(ProviderFailureCategory category, string reasonCode)
        => new(create: request => ProviderRepositoryCreationResult.Failure(request, category, reasonCode));

    /// <summary>Throws at creation to exercise the caller's exception handling.</summary>
    internal static FakeRepositoryProvider ThrowingCreation(Exception exception)
        => new(create: _ => throw exception);

    /// <summary>Simulates a successful binding or an equivalent replay with optional prior evidence.</summary>
    internal static FakeRepositoryProvider BindingSuccess(
        string safeTargetFingerprint,
        string? priorSafeOutcomeFingerprint,
        string? priorOperationReference,
        bool equivalentExisting = true)
        => new(bind: request => ProviderRepositoryBindingResult.Success(
            request, equivalentExisting, safeTargetFingerprint, "101", priorSafeOutcomeFingerprint, priorOperationReference));

    /// <summary>Simulates a failed binding without permitting repository creation.</summary>
    internal static FakeRepositoryProvider BindingFailure(ProviderFailureCategory category, string reasonCode)
        => new(bind: request => ProviderRepositoryBindingResult.Failure(request, category, reasonCode));

    /// <inheritdoc/>
    public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
        ProviderRepositoryCreationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_create?.Invoke(request) ?? throw new NotSupportedException());
    }

    /// <inheritdoc/>
    public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
        ProviderRepositoryBindingRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_bind?.Invoke(request) ?? throw new NotSupportedException());
    }

    /// <inheritdoc/>
    public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
        ProviderCapabilityDiscoveryRequest request,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <inheritdoc/>
    public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
        ProviderCapabilityProfile current,
        ProviderCapabilityProfile candidate)
        => throw new NotSupportedException();
}

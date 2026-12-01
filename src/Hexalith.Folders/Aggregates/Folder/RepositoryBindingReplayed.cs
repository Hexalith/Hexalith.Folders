using Hexalith.Folders.Observability;
using Hexalith.Folders.Providers.Shared;

namespace Hexalith.Folders.Aggregates.Folder;

/// <summary>
/// Records that a repository binding succeeded via an equivalent existing provider replay rather than a fresh provider mutation.
/// </summary>
/// <param name="ManagedTenantId">The authoritative tenant identifier.</param>
/// <param name="OrganizationId">The owning organization identifier.</param>
/// <param name="FolderId">The owning folder identifier.</param>
/// <param name="RepositoryBindingId">The canonical repository binding identifier.</param>
/// <param name="ProviderBindingRef">The provider binding reference.</param>
/// <param name="PriorSafeOutcomeFingerprint">Optional bounded SHA-256 hex fingerprint of the prior safe provider outcome.</param>
/// <param name="PriorOperationReference">Optional bounded opaque reference to the prior provider operation.</param>
/// <param name="SafeTargetFingerprint">Optional bounded metadata-only target fingerprint confirmed by the provider.</param>
/// <param name="CorrelationId">The request correlation identifier.</param>
/// <param name="TaskId">The task identifier.</param>
/// <param name="IdempotencyKey">The idempotency key for this outcome.</param>
/// <param name="IdempotencyFingerprint">The idempotency fingerprint for this outcome.</param>
/// <param name="OccurredAt">The UTC timestamp when the replay outcome was recorded.</param>
public sealed record RepositoryBindingReplayed(
    string ManagedTenantId,
    string OrganizationId,
    string FolderId,
    string RepositoryBindingId,
    string ProviderBindingRef,
    string? PriorSafeOutcomeFingerprint,
    string? PriorOperationReference,
    string? SafeTargetFingerprint,
    string CorrelationId,
    string TaskId,
    string IdempotencyKey,
    string IdempotencyFingerprint,
    DateTimeOffset OccurredAt) : IFolderEvent
{
    /// <summary>
    /// Validates and sanitizes an optional prior safe outcome fingerprint to a canonical lowercase 64-character SHA-256 hex digest.
    /// </summary>
    /// <param name="value">The candidate prior safe outcome fingerprint.</param>
    /// <returns>The validated fingerprint, or <see langword="null"/> when absent or unsafe.</returns>
    public static string? SanitizePriorSafeOutcomeFingerprint(string? value)
        => ProviderAdapterGuards.IsSafeFingerprint(value) ? value : null;

    /// <summary>
    /// Validates and sanitizes an optional prior operation reference to the bounded ASCII operation-reference grammar without credentials or sensitive tokens.
    /// </summary>
    /// <param name="value">The candidate prior operation reference.</param>
    /// <returns>The validated reference, or <see langword="null"/> when absent or unsafe.</returns>
    public static string? SanitizePriorOperationReference(string? value)
        => value is not null
            && ProviderAdapterGuards.IsSafeOperationReference(value)
            && !FolderAuditSanitizer.ContainsProviderCredential(value)
            && !ContainsSensitiveMarker(value)
            ? value
            : null;

    /// <summary>
    /// Validates and sanitizes an optional safe target fingerprint to a bounded metadata-only digest or opaque identifier.
    /// </summary>
    /// <param name="value">The candidate safe target fingerprint.</param>
    /// <returns>The validated target fingerprint, or <see langword="null"/> when absent or unsafe.</returns>
    public static string? SanitizeSafeTargetFingerprint(string? value)
        => value is null
            ? null
            : ProviderAdapterGuards.IsSafeFingerprint(value)
                ? value
                : ProviderAdapterGuards.IsSafeOperationReference(value)
                    && !FolderAuditSanitizer.ContainsProviderCredential(value)
                    && !ContainsSensitiveMarker(value)
                    && !value.Contains("repository", StringComparison.OrdinalIgnoreCase)
                    && !value.Contains("repo_", StringComparison.OrdinalIgnoreCase)
                    && !value.Contains("repo-", StringComparison.OrdinalIgnoreCase)
                    ? value
                    : null;

    /// <summary>
    /// Checks that all populated optional prior replay evidence fields satisfy the bounded metadata-only invariants.
    /// </summary>
    /// <param name="value">The replay event to validate.</param>
    /// <returns><see langword="true"/> when every populated prior evidence field is bounded and safe; otherwise, <see langword="false"/>.</returns>
    public static bool HasValidPriorEvidence(RepositoryBindingReplayed value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return (value.PriorSafeOutcomeFingerprint is null
                || SanitizePriorSafeOutcomeFingerprint(value.PriorSafeOutcomeFingerprint) is not null)
            && (value.PriorOperationReference is null
                || SanitizePriorOperationReference(value.PriorOperationReference) is not null)
            && (value.SafeTargetFingerprint is null
                || SanitizeSafeTargetFingerprint(value.SafeTargetFingerprint) is not null);
    }

    /// <summary>
    /// Creates a <see cref="RepositoryBindingReplayed"/> event while sanitizing optional prior replay evidence so secrets, URLs, or unbounded strings cannot enter the event stream.
    /// </summary>
    /// <param name="managedTenantId">The authoritative tenant identifier.</param>
    /// <param name="organizationId">The owning organization identifier.</param>
    /// <param name="folderId">The owning folder identifier.</param>
    /// <param name="repositoryBindingId">The canonical repository binding identifier.</param>
    /// <param name="providerBindingRef">The provider binding reference.</param>
    /// <param name="priorSafeOutcomeFingerprint">Optional prior safe outcome fingerprint from the provider.</param>
    /// <param name="priorOperationReference">Optional prior operation reference from the provider.</param>
    /// <param name="safeTargetFingerprint">Optional safe target fingerprint from the provider.</param>
    /// <param name="correlationId">The request correlation identifier.</param>
    /// <param name="taskId">The task identifier.</param>
    /// <param name="idempotencyKey">The idempotency key for this outcome.</param>
    /// <param name="idempotencyFingerprint">The idempotency fingerprint for this outcome.</param>
    /// <param name="occurredAt">The UTC timestamp when the replay outcome was recorded.</param>
    /// <returns>A sanitized <see cref="RepositoryBindingReplayed"/> instance.</returns>
    public static RepositoryBindingReplayed Create(
        string managedTenantId,
        string organizationId,
        string folderId,
        string repositoryBindingId,
        string providerBindingRef,
        string? priorSafeOutcomeFingerprint,
        string? priorOperationReference,
        string? safeTargetFingerprint,
        string correlationId,
        string taskId,
        string idempotencyKey,
        string idempotencyFingerprint,
        DateTimeOffset occurredAt)
        => new(
            managedTenantId,
            organizationId,
            folderId,
            repositoryBindingId,
            providerBindingRef,
            SanitizePriorSafeOutcomeFingerprint(priorSafeOutcomeFingerprint),
            SanitizePriorOperationReference(priorOperationReference),
            SanitizeSafeTargetFingerprint(safeTargetFingerprint),
            correlationId,
            taskId,
            idempotencyKey,
            idempotencyFingerprint,
            occurredAt);

    private static bool ContainsSensitiveMarker(string value)
        => value.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || value.Contains("token", StringComparison.OrdinalIgnoreCase)
            || value.Contains("password", StringComparison.OrdinalIgnoreCase)
            || value.Contains("credential", StringComparison.OrdinalIgnoreCase)
            || value.Contains("bearer", StringComparison.OrdinalIgnoreCase)
            || value.Contains("apikey", StringComparison.OrdinalIgnoreCase);
}

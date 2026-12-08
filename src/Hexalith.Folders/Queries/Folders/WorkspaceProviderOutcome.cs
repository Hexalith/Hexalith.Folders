using System.Text.Json.Serialization;

namespace Hexalith.Folders.Queries.Folders;

/// <summary>
/// Read-model representation of the latest provider outcome recorded for a workspace.
/// </summary>
public sealed record WorkspaceProviderOutcome(
    string OperationId,
    string State,
    string SanitizedStatusClass,
    string ProviderCorrelationReference,
    WorkspaceStatusRetryEligibility RetryEligibility,
    WorkspaceStatusRetryAfter? RetryAfter,
    FolderLifecycleFreshness Freshness,
    string? ChangedPathMetadataDigest = null,
    string? CommitReferenceClassification = null,
    string? ReconciliationReference = null)
{
    /// <summary>
    /// Gets the optional PD8 disclosure classification (for example <c>withheld</c>) when confidential
    /// operational values were replaced with canonical <c>pd8_v1_</c> correlation tokens.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DisclosureState { get; init; }
}

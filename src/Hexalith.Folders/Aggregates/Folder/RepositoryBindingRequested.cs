using System.Text.Json.Serialization;

namespace Hexalith.Folders.Aggregates.Folder;

public sealed record RepositoryBindingRequested(
    string ManagedTenantId,
    string OrganizationId,
    string FolderId,
    string RepositoryBindingId,
    string ProviderBindingRef,
    string RepositoryProfileRef,
    string BranchRefPolicyRef,
    string ActorPrincipalId,
    string CorrelationId,
    string TaskId,
    string IdempotencyKey,
    string IdempotencyFingerprint,
    DateTimeOffset OccurredAt) : IFolderEvent
{
    /// <summary>Gets the optional folder metadata sensitivity classification supplied with repository binding.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MetadataClass { get; init; }
}

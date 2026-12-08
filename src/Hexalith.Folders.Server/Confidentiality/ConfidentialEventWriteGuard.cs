using Hexalith.EventStore.Contracts.Events;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.Server.Confidentiality;

/// <summary>
/// Fail-closed guard executed at the <c>/process</c> EventStore boundary before any emitted
/// <see cref="IEventPayload"/> is returned for persistence. Ensures every confidential C9 field
/// carried on emitted domain events is strictly a validated canonical <c>pd8_v1_</c> correlation token.
/// </summary>
public static class ConfidentialEventWriteGuard
{
    /// <summary>
    /// Canonical reason code returned when an emitted domain event carries a non-tokenized confidential field.
    /// </summary>
    public const string CleartextBlockedReasonCode = "confidential_event_cleartext_blocked";

    /// <summary>
    /// Canonical reason code returned when the tenant confidential policy snapshot is invalid.
    /// </summary>
    public const string InvalidPolicyReasonCode = "confidential_policy_invalid";

    /// <summary>
    /// Validates every emitted event against <paramref name="policy"/> before EventStore append.
    /// </summary>
    /// <param name="policy">The authoritative tenant confidential policy snapshot.</param>
    /// <param name="events">The candidate events produced by the domain processor.</param>
    /// <returns>An allowed or fail-closed rejected <see cref="ConfidentialEventWriteOutcome"/>.</returns>
    public static ConfidentialEventWriteOutcome ValidateEmittedEvents(
        ConfidentialOperationPolicySnapshot policy,
        IReadOnlyList<IEventPayload> events)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(events);

        if (!policy.IsPolicyValid)
        {
            return ConfidentialEventWriteOutcome.Rejected(InvalidPolicyReasonCode);
        }

        if (!policy.IsConfidentialModeActive || events.Count == 0)
        {
            return ConfidentialEventWriteOutcome.PassThrough();
        }

        bool repositoryConfidential = policy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.RepositoryName);
        bool branchConfidential = policy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.BranchRef);
        bool pathConfidential = policy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.FilePath);
        bool commitMessageConfidential = policy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.CommitMessage);

        foreach (IEventPayload payload in events)
        {
            switch (payload)
            {
                case ExistingRepositoryBindingRequested bindingRequested:
                    if (repositoryConfidential
                        && !ConfidentialCorrelationToken.TryParse(bindingRequested.ExternalRepositoryRefFingerprint, out _))
                    {
                        return ConfidentialEventWriteOutcome.Rejected(CleartextBlockedReasonCode);
                    }

                    break;

                case BranchRefPolicyConfigured branchPolicy:
                    if (branchConfidential && !AreAllBranchRefsTokenized(branchPolicy))
                    {
                        return ConfidentialEventWriteOutcome.Rejected(CleartextBlockedReasonCode);
                    }

                    break;

                case WorkspaceFileMutationAccepted fileMutation:
                    if (pathConfidential)
                    {
                        if (!ConfidentialCorrelationToken.TryParse(fileMutation.PathMetadataDigest, out _))
                        {
                            return ConfidentialEventWriteOutcome.Rejected(CleartextBlockedReasonCode);
                        }

                        if (fileMutation.MutationTargetDigest is not null
                            && !ConfidentialCorrelationToken.TryParse(fileMutation.MutationTargetDigest, out _))
                        {
                            return ConfidentialEventWriteOutcome.Rejected(CleartextBlockedReasonCode);
                        }

                        if (fileMutation.ContentBinding is not null
                            && !ConfidentialCorrelationToken.TryParse(fileMutation.ContentBinding.PathMetadataDigest, out _))
                        {
                            return ConfidentialEventWriteOutcome.Rejected(CleartextBlockedReasonCode);
                        }
                    }

                    break;

                case WorkspaceCommitSucceeded commitSucceeded:
                    if (!AreCommitFieldsTokenized(
                        commitSucceeded.BranchRefTarget,
                        commitSucceeded.CommitMessageClassification,
                        commitSucceeded.ChangedPathMetadataDigest,
                        branchConfidential,
                        commitMessageConfidential,
                        pathConfidential))
                    {
                        return ConfidentialEventWriteOutcome.Rejected(CleartextBlockedReasonCode);
                    }

                    break;

                case WorkspaceCommitFailed commitFailed:
                    if (!AreCommitFieldsTokenized(
                        commitFailed.BranchRefTarget,
                        commitFailed.CommitMessageClassification,
                        commitFailed.ChangedPathMetadataDigest,
                        branchConfidential,
                        commitMessageConfidential,
                        pathConfidential))
                    {
                        return ConfidentialEventWriteOutcome.Rejected(CleartextBlockedReasonCode);
                    }

                    break;

                case WorkspaceCommitOutcomeUnknown commitUnknown:
                    if (!AreCommitFieldsTokenized(
                        commitUnknown.BranchRefTarget,
                        commitUnknown.CommitMessageClassification,
                        commitUnknown.ChangedPathMetadataDigest,
                        branchConfidential,
                        commitMessageConfidential,
                        pathConfidential))
                    {
                        return ConfidentialEventWriteOutcome.Rejected(CleartextBlockedReasonCode);
                    }

                    break;
            }
        }

        return ConfidentialEventWriteOutcome.Tokenized(activeKeyAliasId: null);
    }

    private static bool AreAllBranchRefsTokenized(BranchRefPolicyConfigured policy)
    {
        if (!ConfidentialCorrelationToken.TryParse(policy.DefaultRef, out _))
        {
            return false;
        }

        foreach (string allowed in policy.AllowedRefPatterns)
        {
            if (!ConfidentialCorrelationToken.TryParse(allowed, out _))
            {
                return false;
            }
        }

        foreach (string protectedPattern in policy.ProtectedRefPatterns)
        {
            if (!ConfidentialCorrelationToken.TryParse(protectedPattern, out _))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreCommitFieldsTokenized(
        string branchRefTarget,
        string commitMessageClassification,
        string changedPathMetadataDigest,
        bool branchConfidential,
        bool commitMessageConfidential,
        bool pathConfidential)
    {
        if (branchConfidential && !ConfidentialCorrelationToken.TryParse(branchRefTarget, out _))
        {
            return false;
        }

        if (commitMessageConfidential && !ConfidentialCorrelationToken.TryParse(commitMessageClassification, out _))
        {
            return false;
        }

        if (pathConfidential && !ConfidentialCorrelationToken.TryParse(changedPathMetadataDigest, out _))
        {
            return false;
        }

        return true;
    }
}

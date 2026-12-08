using System.Collections.Frozen;

using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.Aggregates.Folder;

/// <summary>Folds only explicit native owner mutation identity. Delete/add and undeclared path changes never imply rename continuity.</summary>
public static class FolderFileIdentityState
{
    /// <summary>The existing isolated read-model bound, including tombstones; writes never silently drop history.</summary>
    internal const int MaximumIdentities = 10000;

    /// <summary>Checks an explicit binding without reinterpreting legacy paths, operation IDs or hashes as File identities.</summary>
    public static bool IsCanonical(string? value) => !string.IsNullOrWhiteSpace(value)
        && value == value.Trim() && value.Length <= 128 && value.All(character => character is >= '!' and <= '~');

    /// <summary>Preserves the Projects-owned reference namespace, including Unicode letters and digits.</summary>
    public static bool IsProjectReference(string? value) => !string.IsNullOrWhiteSpace(value)
        && value == value.Trim() && value.Length <= 128 && char.IsLetterOrDigit(value[0])
        && value.All(character => char.IsLetterOrDigit(character) || character is '_' or '-');

    /// <summary>Applies a native mutation and invalidates every prior incarnation that the atomic target replaces.</summary>
    public static IReadOnlyDictionary<string, FolderFileIdentity> Apply(
        IReadOnlyDictionary<string, FolderFileIdentity> current, WorkspaceFileMutationAccepted mutation)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(mutation);

        Dictionary<string, FolderFileIdentity> next = new(current, StringComparer.Ordinal);
        ApplyInto(next, mutation, batch: null);
        return next.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// Validates and applies a single file-identity transition into <paramref name="identities"/>,
    /// using <paramref name="batch"/> for O(1) active-target and project-reference index operations
    /// during batch folds.
    /// </summary>
    /// <param name="identities">The mutable file-identity map being updated.</param>
    /// <param name="mutation">The accepted file mutation event.</param>
    /// <param name="batch">Optional batch accumulator maintaining O(1) lookup indexes.</param>
    internal static void ApplyInto(
        Dictionary<string, FolderFileIdentity> identities,
        WorkspaceFileMutationAccepted mutation,
        FolderStateBatchAccumulator? batch)
    {
        ArgumentNullException.ThrowIfNull(identities);
        ArgumentNullException.ThrowIfNull(mutation);

        if (mutation.ManagedTenantId != mutation.OrganizationId || string.IsNullOrWhiteSpace(mutation.PathMetadataDigest))
        {
            throw new InvalidOperationException("Invalid File owner scope.");
        }

        bool identified = mutation.OwnerFileId is not null || mutation.ProjectFileReferenceId is not null;
        if (identified && (!IsCanonical(mutation.OwnerFileId)
            || mutation.ProjectFileReferenceId is not null && !IsProjectReference(mutation.ProjectFileReferenceId)))
        {
            throw new InvalidOperationException("Invalid File owner identity.");
        }

        if (mutation.FileOperationKind == "add" && identified
            && (identities.ContainsKey(mutation.OwnerFileId!) || identities.Count >= MaximumIdentities))
        {
            throw new InvalidOperationException("File owner identity cannot be reused or exceed its retained-history bound.");
        }

        if (mutation.FileOperationKind == "add" && identified && mutation.ProjectFileReferenceId is not null
            && IsProjectReferenceBound(identities, batch, mutation.ProjectFileReferenceId, excludedOwnerId: null))
        {
            throw new InvalidOperationException("Projects File reference is already bound.");
        }

        bool exactTarget = ConfidentialCorrelationToken.TryParse(mutation.MutationTargetDigest, out _)
            || (mutation.MutationTargetDigest is { Length: 64 } target
                && target.All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f'));
        if (!exactTarget)
        {
            // A historic event has no exact native target. Its descriptive digest cannot establish
            // continuity; conservatively invalidate retained facts rather than guessing a path.
            if (batch is not null)
            {
                batch.DeactivateAllFileIdentities();
            }
            else
            {
                foreach (FolderFileIdentity item in identities.Values.Where(static item => item.Active).ToArray())
                {
                    identities[item.OwnerFileId] = item with { Active = false };
                }
            }

            if (identified && mutation.FileOperationKind == "add")
            {
                FolderFileIdentity added = new(
                    mutation.OwnerFileId!,
                    mutation.ProjectFileReferenceId,
                    mutation.PathMetadataDigest,
                    false)
                {
                    NativeMutationId = mutation.IdempotencyKey,
                };
                identities.Add(added.OwnerFileId, added);
                batch?.OnFileIdentityAdded(added);
            }

            return;
        }

        if (identified && mutation.FileOperationKind != "add")
        {
            if (!identities.TryGetValue(mutation.OwnerFileId!, out FolderFileIdentity? prior) || !prior.Active
                || prior.MutationTargetDigest != mutation.MutationTargetDigest
                || prior.ProjectFileReferenceId is not null && prior.ProjectFileReferenceId != mutation.ProjectFileReferenceId)
            {
                throw new InvalidOperationException("File owner binding does not match the native mutation.");
            }
        }

        if (identified && mutation.FileOperationKind == "change" && mutation.ProjectFileReferenceId is not null
            && IsProjectReferenceBound(identities, batch, mutation.ProjectFileReferenceId, excludedOwnerId: mutation.OwnerFileId))
        {
            throw new InvalidOperationException("Projects File reference is already bound.");
        }

        string? keepOwnerId = mutation.FileOperationKind == "change" && identified ? mutation.OwnerFileId : null;
        if (batch is not null)
        {
            batch.DeactivateMatchingFileIdentities(mutation.MutationTargetDigest!, keepOwnerId);
        }
        else
        {
            foreach (FolderFileIdentity item in identities.Values
                .Where(item => item.Active
                    && (item.MutationTargetDigest is null || item.MutationTargetDigest == mutation.MutationTargetDigest))
                .ToArray())
            {
                if (keepOwnerId is not null && item.OwnerFileId == keepOwnerId)
                {
                    continue;
                }

                identities[item.OwnerFileId] = item with { Active = false };
            }
        }

        if (mutation.FileOperationKind == "add" && identified)
        {
            FolderFileIdentity added = new(
                mutation.OwnerFileId!,
                mutation.ProjectFileReferenceId,
                mutation.PathMetadataDigest,
                true)
            {
                NativeMutationId = mutation.IdempotencyKey,
                MutationTargetDigest = mutation.MutationTargetDigest,
            };
            identities.Add(added.OwnerFileId, added);
            batch?.OnFileIdentityAdded(added);
        }

        if (identified && mutation.FileOperationKind == "change")
        {
            FolderFileIdentity updated = identities[mutation.OwnerFileId!] with
            {
                ProjectFileReferenceId = mutation.ProjectFileReferenceId,
                PathMetadataDigest = mutation.PathMetadataDigest,
                NativeMutationId = mutation.IdempotencyKey,
            };
            identities[updated.OwnerFileId] = updated;
            batch?.OnFileIdentityUpdated(updated);
        }
    }

    private static bool IsProjectReferenceBound(
        Dictionary<string, FolderFileIdentity> identities,
        FolderStateBatchAccumulator? batch,
        string projectFileReferenceId,
        string? excludedOwnerId)
    {
        if (batch is not null)
        {
            return batch.IsProjectReferenceBound(projectFileReferenceId, excludedOwnerId);
        }

        foreach (FolderFileIdentity item in identities.Values)
        {
            if (item.ProjectFileReferenceId == projectFileReferenceId
                && (excludedOwnerId is null || item.OwnerFileId != excludedOwnerId))
            {
                return true;
            }
        }

        return false;
    }
}

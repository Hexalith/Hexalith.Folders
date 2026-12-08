using System.Text.Json;
using System.Text.Json.Nodes;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService.Content;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Server.Confidentiality;
using Hexalith.Folders.Server.Content;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Hexalith.Folders.Server;

public sealed partial class FolderDomainProcessor
{
    private async Task<DomainResult> ProcessDecoratedContentBatchAsync(CommandEnvelope envelope, CancellationToken cancellationToken)
    {
        string taskId = ReadRequiredTaskId(envelope);
        bool translated = GatewayCommandPayloadTranslator.TryTranslateMutateFilesBatch(
                envelope,
                taskId,
                out string? workspaceId,
                out string? acceptedIdempotencyKey,
                out IReadOnlyList<TranslatedFileMutationItem>? items,
                out FolderResultCode translationFailure);
        bool safeCallerKey = FolderCanonicalSegmentIdentifier.IsProcessEvidence(acceptedIdempotencyKey)
            && FolderCommandValidator.IsSafeEvidenceIdentifier(acceptedIdempotencyKey);
        string callerKey = safeCallerKey ? acceptedIdempotencyKey! : string.Empty;
        DomainResult Reject(FolderResultCode code) => Rejection(envelope, code, null, callerKey);

        if (!translated)
        {
            if (GatewayCommandPayloadTranslator.TryReadDecoratedCallerKey(envelope.Payload, out string? rejectedKey))
            {
                callerKey = rejectedKey ?? string.Empty;
            }

            return Reject(translationFailure);
        }

        if (!FolderCommandValidator.IsSafeEvidenceIdentifier(envelope.MessageId) || !safeCallerKey)
        {
            return Reject(FolderResultCode.MalformedEvidence);
        }

        if (_actorFolderRepository is not ActorFoldedFolderRepository
            || contentBatch is null
            || authoritativeContent is null
            || httpContextAccessor?.HttpContext is not { } httpContext)
        {
            return Reject(FolderResultCode.PolicyEvidenceUnavailable);
        }

        FolderState initialState = _actorFolderRepository.Load(
            FolderStreamName.Create(envelope.TenantId, envelope.AggregateId));
        if (!initialState.IsCreated)
        {
            return Reject(FolderResultCode.FolderNotFound);
        }

        if (initialState.LifecycleState != FolderLifecycleState.Active)
        {
            return Reject(FolderResultCode.AlreadyArchived);
        }

        if (initialState.RepositoryBindingState != FolderRepositoryBindingState.Bound
            || initialState.WorkspaceLifecycleState is not (FolderWorkspaceLifecycleState.Locked or FolderWorkspaceLifecycleState.ChangesStaged))
        {
            return Reject(FolderResultCode.StateTransitionInvalid);
        }

        TimeProvider clock = httpContext.RequestServices.GetRequiredService<TimeProvider>();
        IReadOnlyList<TranslatedFileMutationItem> changes = items!;
        IWorkspaceFilePolicySource policySource = httpContext.RequestServices.GetRequiredService<IWorkspaceFilePolicySource>();
        WorkspaceFilePolicySnapshot initialPolicy;
        try
        {
            initialPolicy = policySource.Capture();
        }
        catch (InvalidOperationException)
        {
            return Reject(FolderResultCode.PolicyEvidenceUnavailable);
        }

        ConfidentialOperationPreAdmissionGate confidentialGate = httpContext.RequestServices
            .GetRequiredService<ConfidentialOperationPreAdmissionGate>();
        var confidentialEvaluation = await confidentialGate.EvaluateForFolderAsync(
            envelope.TenantId,
            FoldersServerModule.MutateFilesCommandType,
            envelope.AggregateId,
            envelope.CorrelationId,
            providerBindingRef: initialState.ProviderBindingRef,
            workspaceFilePolicyProtectionMode: initialPolicy.ProtectionMode,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!confidentialEvaluation.IsAdmitted)
        {
            return Reject(FolderResultCode.PolicyEvidenceUnavailable);
        }

        httpContext.Items[WorkspaceContentAuthority.ActionItem] = "mutate_files";
        ContentScope scope = new(envelope.TenantId, FoldersServerModule.DomainName, envelope.AggregateId, workspaceId!);
        List<(string OperationId, byte[] Payload)> payloads = new(changes.Count);

        try
        {
            IWorkspacePathPolicyEvidenceProvider pathEvidence = httpContext.RequestServices
                .GetRequiredService<IWorkspacePathPolicyEvidenceProvider>();
            foreach (TranslatedFileMutationItem item in changes)
            {
                PathMetadata path = new(
                    item.PathMetadata.NormalizedPath!,
                    item.PathMetadata.DisplayName!,
                    item.PathMetadata.PathPolicyClass!,
                    item.PathMetadata.UnicodeNormalization!);
                if (!(ConfidentialCorrelationToken.TryParse(path.NormalizedPath, out _)
                        && path.PathPolicyClass is "content_allowed" or "metadata_only"
                        && confidentialGate.IsFilePathConfidential(envelope.TenantId, initialPolicy.ProtectionMode))
                    && initialPolicy.Classify(path) is "excluded" or "restricted")
                {
                    return Reject(FolderResultCode.PathPolicyDenied);
                }

                WorkspacePathPolicyEvidenceResult evidence = await pathEvidence.GetEvidenceAsync(
                    new WorkspacePathPolicyEvidenceRequest(scope.TenantId, scope.AggregateId, scope.WorkspaceId,
                        taskId, item.OperationId, WorkspacePathPolicyValidator.ComputePathMetadataDigest(path), path.PathPolicyClass)
                    { PathMetadata = path }, cancellationToken).ConfigureAwait(false);
                if (evidence.Decision != WorkspacePathPolicyEvidenceDecision.NoEscape)
                {
                    return Reject(evidence.Decision == WorkspacePathPolicyEvidenceDecision.Unavailable
                        ? FolderResultCode.PolicyEvidenceUnavailable
                        : FolderResultCode.PathPolicyDenied);
                }

                if (evidence.PolicyVersion != initialPolicy.Version || evidence.PolicyDigest != initialPolicy.Digest)
                {
                    return Reject(FolderResultCode.PolicyEvidenceUnavailable);
                }
            }

            bool tokenizeFilePaths = false;
            if (_confidentialBoundary is not null)
            {
                ConfidentialOperationPolicySnapshot confidentialPolicy = _confidentialBoundary.ResolvePolicy(envelope.TenantId);
                bool workspaceConfidentialActive = string.Equals(
                    initialPolicy.ProtectionMode,
                    ConfidentialOperationPolicySnapshot.ConfidentialCleartextRequiredProtectionMode,
                    StringComparison.Ordinal);
                tokenizeFilePaths = (confidentialPolicy.IsPolicyValid
                    && confidentialPolicy.IsConfidentialModeActive
                    && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.FilePath))
                    || workspaceConfidentialActive;
            }

            PathMetadataPayload[] effectivePathMetadata = new PathMetadataPayload[changes.Count];
            for (int index = 0; index < changes.Count; index++)
            {
                TranslatedFileMutationItem item = changes[index];
                if (tokenizeFilePaths && _confidentialBoundary is not null)
                {
                    if (!_confidentialBoundary.TryTokenizeOrVerifyField(
                        envelope.TenantId,
                        ConfidentialOperationalFieldCatalog.FilePath,
                        item.PathMetadata.NormalizedPath,
                        out string tokenizedPath,
                        out _))
                    {
                        return Reject(FolderResultCode.PolicyEvidenceUnavailable);
                    }

                    effectivePathMetadata[index] = new PathMetadataPayload(
                        tokenizedPath,
                        tokenizedPath,
                        item.PathMetadata.PathPolicyClass,
                        "NFC");
                }
                else
                {
                    effectivePathMetadata[index] = item.PathMetadata;
                }
            }

            for (int index = 0; index < changes.Count; index++)
            {
                TranslatedFileMutationItem item = changes[index];
                PathMetadataPayload itemPath = effectivePathMetadata[index];
                PathMetadata path = new(itemPath.NormalizedPath!, itemPath.DisplayName!,
                    itemPath.PathPolicyClass!, itemPath.UnicodeNormalization!);
                WorkspaceContentBinding? existing = WorkspaceContentAuthority.ValidateIngress(initialState, scope, taskId, item.OperationId,
                    item.FileOperationKind, path, item.ContentHashReference, item.ByteLength, item.MediaType,
                    item.ExpectedLockFence, item.ExpectedFileVersion, item.OwnerFileId, clock.GetUtcNow());
                string itemKey = WorkspaceContentBinding.BatchItemKey(envelope.MessageId, item.OperationId);
                if (existing is not null
                    && !(initialState.ContentPublications.TryGetValue(itemKey, out WorkspaceContentBinding? keyBinding)
                        && keyBinding == existing
                        && (string.Equals(existing.CommandId, envelope.MessageId, StringComparison.Ordinal)
                            || string.Equals(existing.CommandId, itemKey, StringComparison.Ordinal))))
                {
                    // A different command cannot reuse a published operation. Same-command replay
                    // proceeds to ExecuteContentBatchAsync for item-level fingerprint verification.
                    return Reject(FolderResultCode.AppendConflict);
                }
            }

            ContentReceipt?[] stagedReceipts = new ContentReceipt?[changes.Count];
            for (int index = 0; index < changes.Count; index++)
            {
                TranslatedFileMutationItem item = changes[index];
                string itemKey = WorkspaceContentBinding.BatchItemKey(envelope.MessageId, item.OperationId);
                if (item.StagingReference is { } stagingReference
                    && !initialState.IdempotencyFingerprints.ContainsKey(itemKey))
                {
                    ContentReceipt receipt = await authoritativeContent.VerifyUploadAsync(
                        httpContext.User, new ContentUploadVerification(scope, taskId, stagingReference),
                        cancellationToken).ConfigureAwait(false);
                    if (!MatchesContentEvidence(receipt, item, taskId))
                    {
                        return Reject(FolderResultCode.ValidationFailed);
                    }

                    stagedReceipts[index] = receipt;
                }
            }

            if (!policySource.IsCurrent(initialPolicy))
            {
                return Reject(FolderResultCode.PolicyEvidenceUnavailable);
            }

            for (int index = 0; index < changes.Count; index++)
            {
                TranslatedFileMutationItem item = changes[index];
                ContentReceipt? receipt = stagedReceipts[index];
                string itemKey = WorkspaceContentBinding.BatchItemKey(envelope.MessageId, item.OperationId);
                if (item.DecodedInlineBytes is { } inlineBytes
                    && !initialState.IdempotencyFingerprints.ContainsKey(itemKey))
                {
                    using MemoryStream contentStream = new(inlineBytes, writable: false);
                    receipt = await authoritativeContent.UploadAsync(
                        httpContext.User,
                        new ContentUploadRequest(scope, taskId, item.ContentHashReference![8..],
                            inlineBytes.LongLength, item.MediaType!, item.OperationId)
                        {
                            LeaseFence = item.ExpectedLockFence,
                        },
                        contentStream, cancellationToken).ConfigureAwait(false);
                    if (!MatchesContentEvidence(receipt, item, taskId))
                    {
                        return Reject(FolderResultCode.ValidationFailed);
                    }
                }

                FileMutationPayload translatedPayload = new(
                    RequestSchemaVersion: "v1",
                    WorkspaceId: workspaceId,
                    OperationId: item.OperationId,
                    FileOperationKind: item.FileOperationKind,
                    TransportOperation: item.TransportOperation,
                    PathMetadata: effectivePathMetadata[index],
                    ContentHashReference: item.ContentHashReference,
                    ByteLength: item.ByteLength,
                    MediaType: item.MediaType,
                    TransportEvidenceKind: item.TransportEvidenceKind,
                    ObservedByteLength: item.ObservedByteLength,
                    TaskId: taskId)
                {
                    AcceptedSdkKey = callerKey,
                    ContentReceiptId = receipt?.Id,
                    ExpectedFileVersion = item.ExpectedFileVersion,
                    ExpectedLockFence = item.ExpectedLockFence,
                    OwnerFileId = item.OwnerFileId,
                };
                payloads.Add((item.OperationId, JsonSerializer.SerializeToUtf8Bytes(translatedPayload, PayloadJsonOptions)));
            }
        }
        catch (ContentConflictException)
        {
            return Reject(FolderResultCode.AppendConflict);
        }
        catch (UnauthorizedAccessException)
        {
            return Reject(FolderResultCode.FolderAclDenied);
        }
        catch (WorkspaceContentPolicyException exception)
        {
            return Reject(exception.ResultCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return Reject(FolderResultCode.PolicyEvidenceUnavailable);
        }

        if (!policySource.IsCurrent(initialPolicy))
        {
            return Reject(FolderResultCode.PolicyEvidenceUnavailable);
        }

        return await ExecuteContentBatchAsync(
            envelope,
            httpContext,
            payloads,
            taskId,
            callerKey,
            includeAcceptedPayload: true,
            ProcessSingleFileMutationAsync,
            initialPolicy,
            cancellationToken).ConfigureAwait(false);
    }

    private static bool MatchesContentEvidence(ContentReceipt receipt, TranslatedFileMutationItem item, string taskId)
        => string.Equals("hashref_" + receipt.Sha256, item.ContentHashReference, StringComparison.Ordinal)
            && receipt.ByteLength == item.ByteLength && string.Equals(receipt.MediaType, item.MediaType, StringComparison.Ordinal)
            && string.Equals(receipt.TaskId, taskId, StringComparison.Ordinal);

    private async Task<DomainResult> ProcessContentBatchAsync(CommandEnvelope envelope, JsonElement root, JsonElement items, CancellationToken cancellationToken)
    {
        if (_actorFolderRepository is not ActorFoldedFolderRepository
            || contentBatch is null || authoritativeContent is null || httpContextAccessor?.HttpContext is null
            || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > 100
            || !root.TryGetProperty("workspaceId", out JsonElement workspace) || workspace.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("requestSchemaVersion", out JsonElement schema) || schema.ValueKind != JsonValueKind.String || schema.GetString() != "v1"
            || !root.TryGetProperty("taskId", out var task) || task.ValueKind != JsonValueKind.String || task.GetString() != ReadRequiredTaskId(envelope)
            || root.EnumerateObject().Any(property => property.Name is not ("items" or "workspaceId" or "taskId" or "requestSchemaVersion")))
            return Rejection(envelope, FolderResultCode.ValidationFailed, null);
        var paths = new List<string>();
        var operations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var payloads = new List<(string OperationId, byte[] Payload)>();
        long totalBytes = 0;
        try
        {
            foreach (JsonElement item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) return Rejection(envelope, FolderResultCode.ValidationFailed, null);
                var node = JsonNode.Parse(item.GetRawText())!.AsObject();
                node["workspaceId"] = workspace.GetString(); node["requestSchemaVersion"] = "v1";
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(node);
                FileMutationPayload mutation = JsonSerializer.Deserialize<FileMutationPayload>(payload, PayloadJsonOptions)!;
                string path = mutation.PathMetadata?.NormalizedPath ?? string.Empty;
                if (mutation.OperationId is null || !operations.Add(mutation.OperationId))
                    return Rejection(envelope, FolderResultCode.ValidationFailed, null);
                if (paths.Any(existing =>
                    existing.Equals(path, StringComparison.OrdinalIgnoreCase)
                    || existing.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(existing + "/", StringComparison.OrdinalIgnoreCase)))
                    return Rejection(envelope, FolderResultCode.PathPolicyDenied, null);
                foreach (string existing in paths)
                {
                    string[] left = existing.Split('/'), right = path.Split('/');
                    for (int index = 0; index < Math.Min(left.Length, right.Length); index++)
                    {
                        if (!left[index].Equals(right[index], StringComparison.OrdinalIgnoreCase)) break;
                        if (left[index] != right[index]) return Rejection(envelope, FolderResultCode.PathPolicyDenied, null);
                    }
                }
                paths.Add(path); payloads.Add((mutation.OperationId, payload));
                if (mutation.FileOperationKind != "remove") totalBytes = checked(totalBytes + (mutation.ByteLength ?? -10485761));
                if (totalBytes is < 0 or > 10485760) return Rejection(envelope, FolderResultCode.ValidationFailed, null);
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or OverflowException)
        { return Rejection(envelope, FolderResultCode.ValidationFailed, null); }
        return await ExecuteContentBatchAsync(
            envelope,
            httpContextAccessor.HttpContext,
            payloads,
            ReadRequiredTaskId(envelope),
            callerIdempotencyKey: null,
            includeAcceptedPayload: false,
            ProcessSingleFileMutationAsync,
            initialPolicy: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes an ordered batch of file mutation items within a single <see cref="WorkspaceContentBatch"/>,
    /// handling verified item-level idempotent replays, enforcing 1:1 staged-change and event parity for fresh
    /// items, and failing closed on any non-replay rejection or unexpected no-op without publishing content.
    /// </summary>
    /// <param name="envelope">The outer batch command envelope.</param>
    /// <param name="httpContext">The active HTTP context for authorization, policy, and clock services.</param>
    /// <param name="payloads">The ordered item operation identifiers and translated payloads.</param>
    /// <param name="taskId">The validated task identifier for the batch.</param>
    /// <param name="callerIdempotencyKey">The validated caller idempotency key for decorated batches, or <see langword="null"/> for legacy batches.</param>
    /// <param name="includeAcceptedPayload">Whether accepted fresh/mixed decisions wrap events in a <see cref="PayloadDomainResult"/>.</param>
    /// <param name="processItem">The per-item mutation executor.</param>
    /// <param name="initialPolicy">Optional initial workspace file policy snapshot pinned at ingress; when supplied, policy version or digest rotation before commit rejects the batch.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The transactional <see cref="DomainResult"/> for the batch.</returns>
    internal async Task<DomainResult> ExecuteContentBatchAsync(
        CommandEnvelope envelope,
        HttpContext httpContext,
        IReadOnlyList<(string OperationId, byte[] Payload)> payloads,
        string taskId,
        string? callerIdempotencyKey,
        bool includeAcceptedPayload,
        Func<CommandEnvelope, CancellationToken, string?, Task<DomainResult>> processItem,
        WorkspaceFilePolicySnapshot? initialPolicy = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(payloads);
        ArgumentNullException.ThrowIfNull(processItem);

        DomainResult Reject(FolderResultCode code) => Rejection(envelope, code, null, callerIdempotencyKey);

        if (payloads.Count == 0
            || _actorFolderRepository is not ActorFoldedFolderRepository
            || contentBatch is null
            || authoritativeContent is null)
        {
            return Reject(FolderResultCode.ValidationFailed);
        }

        string? effectiveIdempotencyKey = callerIdempotencyKey ?? ResultIdempotencyKey(envelope, envelope.MessageId);
        contentBatch.Begin();
        try
        {
            List<IEventPayload> events = [];
            int replayedItems = 0;
            foreach ((string operationId, byte[] payload) in payloads)
            {
                CommandEnvelope single = envelope with
                {
                    MessageId = WorkspaceContentBinding.BatchItemKey(envelope.MessageId, operationId),
                    Payload = payload,
                };
                int stagedBefore = contentBatch.Changes?.Count ?? 0;
                DomainResult result = await processItem(single, cancellationToken, callerIdempotencyKey).ConfigureAwait(false);
                int stagedAfter = contentBatch.Changes?.Count ?? 0;
                if (result.IsNoOp && IsIdempotentReplay(result.ResultPayload))
                {
                    if (stagedAfter != stagedBefore)
                    {
                        return Reject(FolderResultCode.ValidationFailed);
                    }

                    replayedItems++;
                    continue;
                }

                if (!result.IsSuccess)
                {
                    return Reject(ExtractBatchFailureCode(result));
                }

                if (result.Events.Count != 1 || stagedAfter != stagedBefore + 1)
                {
                    return Reject(FolderResultCode.ValidationFailed);
                }

                events.AddRange(result.Events);
            }

            if (events.Count == 0)
            {
                if (replayedItems != payloads.Count || contentBatch.Request is not null || contentBatch.Changes is not { Count: 0 })
                {
                    return Reject(FolderResultCode.ValidationFailed);
                }

                FolderProcessResultPayload replayPayload = new(
                    Status: "accepted",
                    IdempotentReplay: true,
                    CorrelationId: FolderCanonicalSegmentIdentifier.IsValid(envelope.CorrelationId) ? envelope.CorrelationId : null,
                    TaskId: FolderCanonicalSegmentIdentifier.IsValid(taskId) ? taskId : null,
                    IdempotencyKey: effectiveIdempotencyKey);
                return new PayloadDomainResult(JsonSerializer.Serialize(replayPayload, PayloadJsonOptions), []);
            }

            int freshItems = payloads.Count - replayedItems;
            ContentPublicationRequest publication = contentBatch.Complete();
            if (publication.Changes.Count != freshItems || events.Count != freshItems)
            {
                return Reject(FolderResultCode.ValidationFailed);
            }

            FolderStreamName stream = FolderStreamName.Create(publication.Scope.TenantId, publication.Scope.AggregateId);
            if (!CanFoldContentBatch(_actorFolderRepository.Load(stream), publication.Scope, events))
            {
                return Reject(FolderResultCode.AppendConflict);
            }

            await authoritativeContent.PrepareAsync(httpContext.User, publication, cancellationToken).ConfigureAwait(false);
            _ = await authoritativeContent.ListAsync(httpContext.User, publication.Scope, cancellationToken).ConfigureAwait(false);
            IWorkspaceFilePolicySource policySource = httpContext.RequestServices.GetRequiredService<IWorkspaceFilePolicySource>();
            WorkspaceFilePolicySnapshot finalPolicy = policySource.Capture();
            if (publication.Changes.Any(change => change.ResourceMetadata?.GetValueOrDefault("policyDigest") != finalPolicy.Digest)
                || (initialPolicy is not null
                    && (!string.Equals(finalPolicy.Version, initialPolicy.Version, StringComparison.Ordinal)
                        || !string.Equals(finalPolicy.Digest, initialPolicy.Digest, StringComparison.Ordinal)))
                || !policySource.IsCurrent(finalPolicy))
            {
                return Reject(FolderResultCode.PolicyEvidenceUnavailable);
            }

            FolderState finalState = _actorFolderRepository.Load(stream);
            if (finalState.WorkspaceLockFence != publication.LockFence
                || finalState.WorkspaceLockHolderTaskId != publication.TaskId
                || finalState.IsTaskClosed(publication.Scope.WorkspaceId, publication.TaskId))
            {
                return Reject(FolderResultCode.LockNotOwned);
            }

            TimeProvider clock = httpContext.RequestServices.GetRequiredService<TimeProvider>();
            if (finalState.WorkspaceLockExpiresAt is null || finalState.WorkspaceLockExpiresAt <= clock.GetUtcNow())
            {
                return Reject(FolderResultCode.LockExpired);
            }

            // EventStore appends the complete actor decision transactionally. No preparation is visible beforehand.
            if (!includeAcceptedPayload)
            {
                return new DomainResult(events);
            }

            FolderProcessResultPayload responsePayload = new(
                Status: "accepted",
                IdempotentReplay: false,
                CorrelationId: FolderCanonicalSegmentIdentifier.IsValid(envelope.CorrelationId) ? envelope.CorrelationId : null,
                TaskId: FolderCanonicalSegmentIdentifier.IsValid(taskId) ? taskId : null,
                IdempotencyKey: effectiveIdempotencyKey);
            return new PayloadDomainResult(JsonSerializer.Serialize(responsePayload, PayloadJsonOptions), events);
        }
        catch (ContentConflictException)
        {
            return Reject(FolderResultCode.AppendConflict);
        }
        catch (UnauthorizedAccessException)
        {
            return Reject(FolderResultCode.FolderAclDenied);
        }
        catch (WorkspaceContentPolicyException exception)
        {
            return Reject(exception.ResultCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return Reject(FolderResultCode.PolicyEvidenceUnavailable);
        }
        finally
        {
            contentBatch.End();
        }
    }

    /// <summary>
    /// Extracts a validated, non-accepted <see cref="FolderResultCode"/> from a non-success batch item
    /// <see cref="DomainResult"/>, failing closed to <see cref="FolderResultCode.AppendConflict"/> when the
    /// item is a non-replay no-op or carries an undefined, numeric, or accepted code.
    /// </summary>
    /// <param name="result">The non-success item result returned for a batch member.</param>
    /// <returns>The validated failure code, or <see cref="FolderResultCode.AppendConflict"/>.</returns>
    internal static FolderResultCode ExtractBatchFailureCode(DomainResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Events.FirstOrDefault() is FolderCommandRejected failure
            && Enum.TryParse<FolderResultCode>(failure.Code, out FolderResultCode failureCode)
            && Enum.IsDefined(failureCode)
            && string.Equals(failureCode.ToString(), failure.Code, StringComparison.Ordinal)
            && !FolderResult.IsAcceptedCode(failureCode)
            ? failureCode
            : FolderResultCode.AppendConflict;
    }

    private static bool CanFoldContentBatch(FolderState state, ContentScope scope, IReadOnlyList<IEventPayload> events)
    {
        try
        {
            _ = state.Apply(events.Cast<IFolderEvent>(), FolderStreamName.Create(scope.TenantId, scope.AggregateId));
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

}

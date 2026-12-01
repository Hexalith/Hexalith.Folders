using System.Text.Json;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.DomainService.Content;
using Hexalith.Folders.Aggregates.Folder;
using Microsoft.AspNetCore.Http;

namespace Hexalith.Folders.Server.Content;

/// <summary>Serializes irreversible receipt disposal after the SDK reserves a revocable claim against references and store-owned holds.</summary>
internal static class WorkspaceContentErasure
{
    internal static bool IsCanonicalRequest(WorkspaceContentErasureRequest request)
        => FolderCanonicalSegmentIdentifier.IsValid(request.WorkspaceId)
            && request.ReceiptId is { Length: 72 } receipt && receipt.StartsWith("content_", StringComparison.Ordinal)
            && receipt.AsSpan(8).IndexOfAnyExcept("0123456789abcdef") < 0
            && (request.AssignedTaskId is null || FolderCanonicalSegmentIdentifier.IsValid(request.AssignedTaskId))
            && request.ExpectedGeneration is >= 0 and < long.MaxValue;

    internal static bool HasActiveTask(FolderState state) => state.WorkspaceTaskId is { } task
        && (state.WorkspaceId is null || !state.IsTaskClosed(state.WorkspaceId, task));

    internal static bool HasActiveTask(FolderStateTransitionView view) => view.WorkspaceTaskId is { } task
        && (view.WorkspaceId is null || !view.IsTaskClosed(view.WorkspaceId, task));

    /// <summary>Captures the O(1) disposition tuple tracked across accumulator-backed transitions for a receipt.</summary>
    internal static (long LockFence, bool HasActiveTask, bool AssignedTaskClosed, bool HasLiveReference) CaptureDisposition(
        FolderStateTransitionView view,
        ContentScope scope,
        ContentReceipt receipt)
        => (
            view.WorkspaceLockFence,
            HasActiveTask(view),
            receipt.TaskId is { } task && view.IsTaskClosed(scope.WorkspaceId, task),
            view.HasLiveContentReference(receipt.Id));

    internal static bool HasLiveReference(FolderState state, string receiptId)
        => state.CommittedContentReferences.Values.Contains(receiptId, StringComparer.Ordinal)
            || state.ContentPublications.Values.Any(binding => binding.ReceiptId == receiptId
                && state.FileIdentities.TryGetValue(binding.FileId, out var file) && file.Active
                && state.ContentPublications.Values.Where(value => value.FileId == binding.FileId).Max(value => value.Version) == binding.Version);

    /// <summary>Detects transitions that break a receipt's continuous eligibility, including work that resumes and closes between reads.</summary>
    internal static bool DispositionChanged(FolderState before, FolderState after, ContentScope scope, ContentReceipt receipt)
        => before.WorkspaceLockFence != after.WorkspaceLockFence
            || HasActiveTask(before) != HasActiveTask(after)
            || receipt.TaskId is { } task && before.IsTaskClosed(scope.WorkspaceId, task) != after.IsTaskClosed(scope.WorkspaceId, task)
            || (!ReferenceEquals(before.ContentPublications, after.ContentPublications)
                || !ReferenceEquals(before.FileIdentities, after.FileIdentities)
                || !ReferenceEquals(before.CommittedContentReferences, after.CommittedContentReferences))
                && HasLiveReference(before, receipt.Id) != HasLiveReference(after, receipt.Id);

    /// <summary>Rechecks the receipt's current eligibility against the epoch observed by the SDK.</summary>
    internal static bool IsEligible(WorkspaceContentState current, ContentScope scope, ContentReceipt receipt, long generation)
        => current.DispositionGeneration == generation && !HasActiveTask(current.State) && !HasLiveReference(current.State, receipt.Id)
            && (receipt.TaskId is null || current.State.IsTaskClosed(scope.WorkspaceId, receipt.TaskId));

    internal static async Task<bool> AuthorizeAsync(IEventStoreGatewayClient gateway, WorkspaceContentStateReader source,
        ContentScope scope, ContentReceipt receipt, long generation, HttpContext? http, CancellationToken token)
    {
        var current = await source.ReadAsync(scope, token, receipt).ConfigureAwait(false);
        if (http is null || !IsEligible(current, scope, receipt, generation)) return false;
        // Older source grants permanently prevent references. If the SDK needs to retry its
        // revocable claim, submit a fresh source proof at the current head.
        long expectedHead = current.Head;
        http.Items["Folders:ContentRetentionAuthorized"] = true;
        string id = "erase-" + receipt.Id.Replace('_', '-') + "-" + expectedHead.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string correlation = http.Items[WorkspaceContentRetentionEndpoints.CorrelationItem] as string
            ?? throw new ContentUnavailableException();
        var submitted = await gateway.SubmitCommandAsync(new(id, scope.TenantId, "folders", scope.AggregateId,
            FoldersServerModule.AuthorizeContentErasureCommandType,
            JsonSerializer.SerializeToElement(new WorkspaceContentErasureRequest(scope.WorkspaceId, receipt.Id, receipt.TaskId, expectedHead), JsonSerializerOptions.Web),
            CorrelationId: correlation, Extensions: new Dictionary<string, string> { ["taskId"] = id }, IdempotencyKey: id), token).ConfigureAwait(false);
        string commandId = submitted.MessageId ?? id;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            current = await source.ReadAsync(scope, timeout.Token, receipt).ConfigureAwait(false);
            if (!IsEligible(current, scope, receipt, generation)) return false;
            if (current.State.ContentErasureGrants.TryGetValue(receipt.Id, out long existing) && existing == expectedHead)
                return true;
            var status = await gateway.GetCommandStatusAsync(commandId, timeout.Token).ConfigureAwait(false);
            if (WorkspaceContentAuthority.IsTerminalNonAcceptance(status, scope, commandId))
                throw new ContentUnavailableException();
            await Task.Delay(100, timeout.Token).ConfigureAwait(false);
        }
    }
}

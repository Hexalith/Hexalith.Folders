using System.Text.Json;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Client.Convenience;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>Links one racing upload to its retained decision and the corresponding EventStore status.</summary>
internal static class WorkspaceContentRaceEvidence
{
    /// <summary>Names the retained Folders domain rejection on the stream wire.</summary>
    internal const string RejectionType = "Hexalith.Folders.Server.FolderCommandRejected";

    /// <summary>Returns the verified execution key and outcome, or null until the decision is retained.</summary>
    internal static (string MessageId, bool Rejected)? FindDecision(StreamReadPage page, string tenant,
        FileUploadDescriptor upload, string task, string correlation)
    {
        if (page.Tenant != tenant || page.Domain != "folders" || page.AggregateId != upload.FolderId || page.Metadata.IsTruncated)
            throw new InvalidOperationException("The race requires a complete read of the expected folder stream.");

        StreamReadEvent? decision = page.Events.SingleOrDefault(item => item.CorrelationId == correlation
            && (item.EventTypeName == typeof(WorkspaceFileMutationAccepted).FullName || item.EventTypeName == RejectionType));
        if (decision is null) return null;

        using JsonDocument payload = JsonDocument.Parse(decision.Payload);
        JsonElement root = payload.RootElement;
        string? Field(string name) => (root.TryGetProperty(name, out var value)
            || root.TryGetProperty(char.ToUpperInvariant(name[0]) + name[1..], out value)) ? value.GetString() : null;

        // Single-file mutations retain the execution message ID in both causation and the domain idempotency key.
        if (!MessageIdGrammar.IsValid(decision.CausationId, version: 1) || Field("idempotencyKey") != decision.CausationId
            || Field("taskId") != task || Field("correlationId") != correlation)
            throw new InvalidOperationException("The retained decision does not identify this command.");

        bool rejected = decision.EventTypeName == RejectionType;
        if (rejected ? Field("commandType") != MutateWorkspaceFile.CommandTypeName
            : Field("workspaceId") != upload.WorkspaceId || Field("operationId") != upload.OperationId)
            throw new InvalidOperationException("The retained decision does not identify this mutation.");
        return (decision.CausationId, rejected);
    }

    /// <summary>Requires the terminal result to match both the command identity and the retained decision.</summary>
    internal static bool IsTerminal(CommandStatusQueryResponse status, (string MessageId, bool Rejected) decision, string correlation)
    {
        if (status.MessageId != decision.MessageId || status.CorrelationId != correlation)
            throw new InvalidOperationException("The returned status belongs to a different command.");
        if (status.Status is "Failed" or "PublishFailed" or "TimedOut"
            || (status.Status == "Rejected" && !status.IsRejected))
            throw new InvalidOperationException("Concurrent command did not reach a verifiable domain result.");
        if (status.Status != "Completed" && !status.IsRejected) return false;
        if (status.IsRejected != decision.Rejected)
            throw new InvalidOperationException("Command status contradicts the retained decision.");
        return true;
    }
}

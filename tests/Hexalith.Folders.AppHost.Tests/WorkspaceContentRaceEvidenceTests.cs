using System.Text.Json;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Client.Convenience;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>Exercises the identity checks for concurrent uploads against a shared folder stream.</summary>
public sealed class WorkspaceContentRaceEvidenceTests
{
    private static readonly FileUploadDescriptor Upload = new()
    {
        FolderId = "folder",
        WorkspaceId = "workspace",
        OperationId = "operation",
        MediaType = "application/octet-stream",
        PathMetadata = new(),
    };

    /// <summary>Distinguishes execution, event and correlation IDs for both domain outcomes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StatusUsesExecutionIdentityForEitherRetainedOutcome(bool rejected)
    {
        var decision = WorkspaceContentRaceEvidence.FindDecision(Page(Event(rejected)), "tenant", Upload, "task", "trace");
        decision.ShouldBe(("execution", rejected));
        var status = new CommandStatusQueryResponse("trace", rejected ? "Rejected" : "Completed",
            (int)(rejected ? CommandStatus.Rejected : CommandStatus.Completed),
            rejected ? WorkspaceContentRaceEvidence.RejectionType : null, "execution");
        WorkspaceContentRaceEvidence.IsTerminal(status, decision!.Value, "trace").ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => WorkspaceContentRaceEvidence.IsTerminal(
            status with { MessageId = "trace" }, decision.Value, "trace"));
        Should.Throw<InvalidOperationException>(() => WorkspaceContentRaceEvidence.IsTerminal(
            status, ("execution", !rejected), "trace"));
    }

    /// <summary>Keeps waiting when the stream or the command status is still catching up.</summary>
    [Fact]
    public void AnUnrelatedDecisionDoesNotFinishTheWait()
    {
        var page = Page(Event(false) with { CorrelationId = "other" });
        WorkspaceContentRaceEvidence.FindDecision(page, "tenant", Upload, "task", "trace").ShouldBeNull();
        WorkspaceContentRaceEvidence.IsTerminal(new("trace", "Processing", (int)CommandStatus.Processing, MessageId: "execution"),
            ("execution", false), "trace").ShouldBeFalse();
    }

    /// <summary>Rejects ambiguous decisions and mismatches before issuing a status lookup.</summary>
    [Theory]
    [InlineData("ambiguous")]
    [InlineData("tenant")]
    [InlineData("workspace")]
    [InlineData("operation")]
    [InlineData("task")]
    [InlineData("causation")]
    [InlineData("rejection")]
    public void UnverifiedEvidenceCannotSelectAStatusKey(string fault)
    {
        StreamReadPage page = fault switch
        {
            "ambiguous" => Page(Event(false), Event(true)),
            "tenant" => Page(Event(false)) with { Tenant = "other" },
            "causation" => Page(Event(false) with { CausationId = "other" }),
            "rejection" => Page(Event(true, "other")),
            _ => Page(Event(false)),
        };
        var upload = fault switch
        {
            "workspace" => Upload with { WorkspaceId = "other" },
            "operation" => Upload with { OperationId = "other" },
            _ => Upload,
        };
        Should.Throw<InvalidOperationException>(() => WorkspaceContentRaceEvidence.FindDecision(
            page, "tenant", upload, fault == "task" ? "other" : "task", "trace"));
    }

    private static StreamReadPage Page(params StreamReadEvent[] events)
        => new("tenant", "folders", "folder", events, new(0, null, events.Length, events.Length, events.Length, false, null));

    private static StreamReadEvent Event(bool rejected, string commandType = MutateWorkspaceFile.CommandTypeName)
        => new(1, rejected ? WorkspaceContentRaceEvidence.RejectionType : typeof(WorkspaceFileMutationAccepted).FullName!,
            rejected
                ? JsonSerializer.SerializeToUtf8Bytes(new { commandType, taskId = "task", correlationId = "trace", idempotencyKey = "execution" })
                : JsonSerializer.SerializeToUtf8Bytes(new
                {
                    WorkspaceId = "workspace",
                    OperationId = "operation",
                    TaskId = "task",
                    CorrelationId = "trace",
                    IdempotencyKey = "execution"
                }),
            "json", 1, "event", "trace", "execution", DateTimeOffset.UnixEpoch, "actor");
}

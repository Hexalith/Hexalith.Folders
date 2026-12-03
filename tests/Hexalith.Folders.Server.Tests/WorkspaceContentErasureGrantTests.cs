using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Parity.Testing;
using Hexalith.Folders.Testing.Paths;
using Hexalith.Folders.Testing;
using Microsoft.Extensions.DependencyInjection;
using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.DomainService.Content;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Server.Content;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class WorkspaceContentErasureGrantTests
{
    [Theory]
    [InlineData(false, null, null)]
    [InlineData(true, null, null)]
    [InlineData(true, "tenant-a", null)]
    [InlineData(true, "tenant-a", "same-grant")]
    [InlineData(true, "tenant-a", "newer-grant")]
    [InlineData(true, "tenant-a", "live-reference")]
    [InlineData(true, "tenant-a", "active-task")]
    [InlineData(true, "tenant-a", "unclosed-assigned-task")]
    [InlineData(true, "tenant-a", "head-mismatch")]
    public async Task ProcessorSerializesOnlyTheExactCurrentErasureGrant(bool created, string? organizationId, string? conflict)
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder(new Microsoft.AspNetCore.Builder.WebApplicationOptions { EnvironmentName = "Test" });
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.RemoveAll<IFolderRepository>();
        builder.Services.AddScoped<IFolderRepository, ActorFoldedFolderRepository>();
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var processor = scope.ServiceProvider.GetServices<IDomainProcessor>().OfType<FolderDomainProcessor>().Single();
        FolderState state = created ? FolderState.Empty with
        {
            IsCreated = true,
            ManagedTenantId = "tenant-a",
            OrganizationId = organizationId,
            FolderId = "folder-a",
        } : FolderState.Empty;
        long head = created ? 1 : 0;
        string receiptId = "content_" + new string('a', 64);
        state = conflict switch
        {
            "same-grant" => state with { ContentErasureGrants = new Dictionary<string, long> { [receiptId] = head } },
            "newer-grant" => state with { ContentErasureGrants = new Dictionary<string, long> { [receiptId] = head + 1 } },
            "live-reference" => state with { CommittedContentReferences = new Dictionary<string, string> { ["file-a"] = receiptId } },
            "active-task" => state with { WorkspaceId = "workspace-a", WorkspaceTaskId = "task-active" },
            _ => state,
        };
        var request = new WorkspaceContentErasureRequest("workspace-a", receiptId,
            AssignedTaskId: conflict == "unclosed-assigned-task" ? "task-without-terminal-proof" : null,
            conflict == "head-mismatch" ? head - 1 : head);
        var command = new CommandEnvelope("erase-message", "tenant-a", "folders", "folder-a",
            FoldersServerModule.AuthorizeContentErasureCommandType,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(request, System.Text.Json.JsonSerializerOptions.Web),
            "correlation-a", null, "user-a", new Dictionary<string, string> { ["taskId"] = "task-a" });
        DomainServiceCurrentState current = new(
            created ? System.Text.Json.JsonSerializer.SerializeToElement(state) : null, [], head, head);
        using var actor = FolderActorSequenceScope.Enter(command.TenantId, command.AggregateId, head);

        var result = await processor.ProcessAsync(command, current);

        if (organizationId is null)
        {
            result.IsRejection.ShouldBeTrue();
            result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>().Code.ShouldBe(nameof(FolderResultCode.FolderNotFound));
            return;
        }
        if (conflict == "same-grant")
        {
            result.IsNoOp.ShouldBeTrue();
            return;
        }
        if (conflict is not null)
        {
            result.IsRejection.ShouldBeTrue();
            result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>().Code.ShouldBe(nameof(FolderResultCode.AppendConflict));
            return;
        }

        result.IsSuccess.ShouldBeTrue();
        var grant = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkspaceContentErasureAuthorized>();
        grant.OrganizationId.ShouldBe(state.OrganizationId);
        FolderState folded = state.Apply([grant], FolderStreamName.Create(command.TenantId, command.AggregateId));
        folded.ContentErasureGrants.ShouldContainKeyAndValue(receiptId, head);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommittedReceiptRemainsProtectedAfterNewStagedContentOrRemovalAndTerminalP7D(bool removal)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "committed A").ConfigureAwait(true);
        fixture.Commit(); fixture.Resume();
        _ = await fixture.PublishAsync("docs/a.txt", removal ? "" : "staged B", accepted, remove: removal).ConfigureAwait(true);
        fixture.FailTask();
        var state = fixture.State;
        string receipt = accepted.ContentBinding!.ReceiptId!;
        state.CommittedContentReferences[accepted.OwnerFileId!].ShouldBe(receipt);
        state.FileIdentities[accepted.OwnerFileId!].Active.ShouldBe(!removal);
        WorkspaceContentErasure.HasActiveTask(state).ShouldBeFalse();
        WorkspaceContentErasure.HasLiveReference(state, receipt).ShouldBeTrue();
        using var scope = fixture.Scope();
        var authority = scope.ServiceProvider.GetRequiredService<IContentAuthority>();
        var disposition = await authority.GetDispositionAsync(fixture.ContentScope, new(receipt, accepted.ContentHashReference![8..], accepted.ByteLength!.Value, "text/plain", "task-a"), TestContext.Current.CancellationToken).ConfigureAwait(true);
        disposition.Terminal.ShouldBeTrue(); disposition.HasLiveReference.ShouldBeTrue();
        var store = scope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
        (await store.ApplyDispositionAsync(fixture.Principal, fixture.ContentScope, receipt, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeFalse();
        fixture.Clock.Now = fixture.Clock.Now.AddDays(8);
        (await store.ApplyDispositionAsync(fixture.Principal, fixture.ContentScope, receipt, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeFalse();
        string key = fixture.Dapr.TrySaveByteOperations.First(write => write.Key.EndsWith(receipt, StringComparison.Ordinal)).Key;
        fixture.ContentScope.ShouldBe(new ContentScope("tenant-a", "folders", "folder-a", "workspace-a"));
        string scopeKey = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(fixture.ContentScope)));
        key.ShouldBe("authoritative-content:body:" + scopeKey + ":" + receipt);
        var (persisted, etag) = await fixture.Dapr.GetByteStateAndETagAsync("statestore", key, Dapr.Client.ConsistencyMode.Strong, null!, TestContext.Current.CancellationToken).ConfigureAwait(true);
        etag.ShouldNotBeNullOrWhiteSpace();
        persisted.IsEmpty.ShouldBeFalse();
        var body = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(persisted.Span);
        body.GetProperty("receipt").GetProperty("id").GetString().ShouldBe(receipt);
        body.GetProperty("erased").GetBoolean().ShouldBeFalse();
        System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(body.GetProperty("bytes").GetString()!)).ShouldBe("committed A");
        if (removal)
        {
            var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>().QueryAsync(fixture.RangeRequest(0, 1), TestContext.Current.CancellationToken).ConfigureAwait(true);
            result.Status.ShouldBe(WorkspaceFileContextSourceStatus.NotFoundSafe);
        }
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("{\"workspaceId\":\"workspace-a\",\"taskId\":\"task-a\",\"requestSchemaVersion\":1,\"items\":[{}]}")]
    [InlineData("{\"workspaceId\":\"workspace-a\",\"taskId\":\"task-a\",\"requestSchemaVersion\":\"v1\",\"items\":[null]}")]
    public async Task MutationProcessorRejectsNonObjectAndMalformedBatchShapes(string json)
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder(new Microsoft.AspNetCore.Builder.WebApplicationOptions { EnvironmentName = "Test" });
        builder.Services.AddFoldersServerTestDefaults(); builder.Services.AddFoldersServer(); builder.Services.AddInMemoryFolderRepository();
        builder.Services.RemoveAll<IFolderRepository>(); builder.Services.AddScoped<IFolderRepository, ActorFoldedFolderRepository>();
        await using var app = builder.Build(); using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var processor = scope.ServiceProvider.GetServices<Hexalith.EventStore.Client.Handlers.IDomainProcessor>().OfType<FolderDomainProcessor>().Single();
        var command = new Hexalith.EventStore.Contracts.Commands.CommandEnvelope("shape-message", "tenant-a", "folders", "folder-a",
            FoldersServerModule.MutateFilesCommandType, System.Text.Encoding.UTF8.GetBytes(json), "correlation-a", null, "user-a", new Dictionary<string, string> { ["taskId"] = "task-a" });
        var result = await processor.ProcessAsync(command, null);
        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>().Code.ShouldBe(nameof(FolderResultCode.ValidationFailed));
    }

    [Fact]
    public void ReceiptEligibilityIgnoresUnrelatedHeadsAndRejectsResumedOrUnclosedWork()
    {
        var scope = new ContentScope("tenant", "folders", "folder", "workspace");
        var receipt = new ContentReceipt("content_" + new string('a', 64), new string('b', 64), 1, "text/plain");
        var state = FolderState.Empty with
        {
            WorkspaceId = "workspace",
            ContentErasureGrants = new Dictionary<string, long> { [receipt.Id] = 10 },
        };
        var granted = new WorkspaceContentState(state, 11, [], false, DispositionGeneration: 3);
        WorkspaceContentErasure.IsEligible(granted, scope, receipt, 3).ShouldBeTrue();
        WorkspaceContentErasure.IsEligible(granted with { Head = 12 }, scope, receipt, 3).ShouldBeTrue();
        WorkspaceContentErasure.IsEligible(granted with { DispositionGeneration = 4 }, scope, receipt, 3).ShouldBeFalse();
        WorkspaceContentErasure.IsEligible(granted with { State = state with { WorkspaceTaskId = "resumed-task" } }, scope, receipt, 3).ShouldBeFalse();
        WorkspaceContentErasure.IsEligible(granted, scope, receipt with { TaskId = "unclosed-task" }, 3).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MatureDispositionSurvivesAnUnrelatedGrantButResumedAndReclosedWorkRestartsIt(bool resume)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var receipt = await fixture.StageAsync("retired payload"u8.ToArray());
        var neighbor = await fixture.StageAsync("another retired payload"u8.ToArray());
        await fixture.PublishAsync("docs/live.txt", "active content");
        fixture.Commit();
        using var client = fixture.App.GetTestClient();
        var token = TestContext.Current.CancellationToken;

        async Task<bool> ApplyAsync(string receiptId)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/content/disposition")
            { Content = JsonContent.Create(new { receiptId, operation = "apply" }) };
            request.Headers.Add("X-Correlation-Id", "operator_correlation_0123456");
            using var response = await client.SendAsync(request, token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(token).ConfigureAwait(true));
            var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(token).ConfigureAwait(true);
            return body.GetProperty("erased").GetBoolean();
        }

        (await ApplyAsync(receipt.Id)).ShouldBeFalse();
        (await ApplyAsync(neighbor.Id)).ShouldBeFalse();
        fixture.Clock.Now = fixture.Clock.Now.AddDays(7);
        (await ApplyAsync(neighbor.Id)).ShouldBeTrue();
        if (resume)
        {
            fixture.Resume();
            await fixture.PublishAsync("docs/resumed.txt", "new work");
            fixture.FailTask();
        }
        (await ApplyAsync(receipt.Id)).ShouldBe(!resume);
        if (resume)
        {
            fixture.Clock.Now = fixture.Clock.Now.AddDays(7);
            (await ApplyAsync(receipt.Id)).ShouldBeTrue();
        }

        fixture.Gateway.LastSubmission!.CorrelationId.ShouldBe("operator_correlation_0123456");
        fixture.Gateway.LastSubmission.Payload.GetProperty("expectedGeneration").GetInt64()
            .ShouldBe(fixture.Gateway.Events.Count - 1);
        string scopeHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(fixture.ContentScope)));
        string key = "authoritative-content:body:" + scopeHash + ":" + receipt.Id;
        var (bodyBytes, etag) = await fixture.Dapr.GetByteStateAndETagAsync("statestore", key, Dapr.Client.ConsistencyMode.Strong, null!, token);
        etag.ShouldNotBeNullOrWhiteSpace();
        var body = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(bodyBytes.Span);
        body.GetProperty("erased").GetBoolean().ShouldBeTrue();
        body.GetProperty("bytes").GetBytesFromBase64().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("hold", true, true, true, HttpStatusCode.OK)]
    [InlineData("release", true, true, true, HttpStatusCode.OK)]
    [InlineData("abandon", false, true, true, HttpStatusCode.OK)]
    [InlineData("abandon", true, true, true, HttpStatusCode.Conflict)]
    [InlineData("apply", true, true, true, HttpStatusCode.OK)]
    [InlineData("invalid", true, true, true, HttpStatusCode.BadRequest)]
    [InlineData("hold", true, true, false, HttpStatusCode.BadRequest)]
    [InlineData("hold", true, false, true, HttpStatusCode.NotFound)]
    public async Task ContentDispositionUsesItsOwnAuthorizedTransport(string operation, bool assigned, bool allowed, bool valid, HttpStatusCode status)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var receipt = await fixture.StageAsync("disposition test"u8.ToArray(), assigned);
        fixture.Permissions.Allowed = allowed;
        using var client = fixture.App.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/content/disposition")
        {
            Content = JsonContent.Create(new { receiptId = valid ? receipt.Id : "content_" + new string('G', 64), operation }),
        };
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        if (allowed && valid && operation is "hold" or "release" or "abandon" or "apply")
            fixture.Validator.Requests.ShouldContain(item => item.SafeContext.ActionToken == "manage_folder_access");
        fixture.Gateway.Submissions.ShouldBe(0);
    }
    [Fact]
    public void ErasureShapeUsesTheOwningV1CanonicalIdentifierGrammar()
    {
        WorkspaceContentErasure.IsCanonicalRequest(new("workspace-a", "content_" + new string('a', 64), "task-a", 0)).ShouldBeTrue();
        WorkspaceContentErasure.IsCanonicalRequest(new("workspace-a", "content_" + new string('A', 64), "task-a", 0)).ShouldBeFalse();
        WorkspaceContentErasure.IsCanonicalRequest(new("workspace-a", "content_" + new string('a', 64), "unsafe/task", 0)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, "workspace_0123456789", 0L)]
    [InlineData("content_ABCDEF", "workspace_0123456789", 0L)]
    [InlineData("content_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaag", "workspace_0123456789", 0L)]
    [InlineData("content_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", null, 0L)]
    [InlineData("content_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "../unsafe", 0L)]
    [InlineData("content_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "workspace_0123456789", -1L)]
    public async Task ProcessorRejectsMalformedErasureShapeWithoutThrowing(string? receipt, string? workspace, long generation)
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder(new Microsoft.AspNetCore.Builder.WebApplicationOptions { EnvironmentName = "Test" });
        builder.Services.AddFoldersServerTestDefaults(); builder.Services.AddFoldersServer(); builder.Services.AddInMemoryFolderRepository();
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var processor = scope.ServiceProvider.GetServices<Hexalith.EventStore.Client.Handlers.IDomainProcessor>().OfType<FolderDomainProcessor>().Single();
        var command = new Hexalith.EventStore.Contracts.Commands.CommandEnvelope("erase-message", "tenant-a", "folders", "folder-a",
            FoldersServerModule.AuthorizeContentErasureCommandType,
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { workspaceId = workspace, receiptId = receipt, expectedGeneration = generation }),
            "correlation-a", null, "user-a", new Dictionary<string, string> { ["taskId"] = "task-a" });
        var result = await processor.ProcessAsync(command, null);
        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>().Code.ShouldBe(nameof(FolderResultCode.ValidationFailed));
    }

    [Fact]
    public async Task WorkspaceContentStateReaderFoldsLargeHistoryWithDispositionReceiptInLinearAllocationsAndExactParity()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        DateTimeOffset baseTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        ContentScope scope = new("tenant-a", "folders", "folder-a", "workspace-a");
        string trackedReceiptId = "content_" + Sha256Hex("tracked-v1");
        ContentReceipt trackedReceipt = new(trackedReceiptId, Sha256Hex("tracked-v1"), 42, "text/plain", "task-a");

        static string Sha256Hex(string seed)
            => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed)));

        WorkspaceFileMutationAccepted CreateMutation(
            string path,
            string fileId,
            string operationId,
            string commandId,
            string kind,
            long version,
            long lockFence,
            string taskId,
            string? receiptSeed)
        {
            PathMetadata metadata = CanonicalPathTestData.Derived(path, "content_allowed");
            string pathDigest = WorkspacePathPolicyValidator.ComputePathMetadataDigest(metadata);
            string targetDigest = WorkspacePathPolicyValidator.ComputeMutationTargetDigest("workspace-a", metadata);
            bool remove = kind == "remove";
            string? receiptId = remove ? null : "content_" + Sha256Hex(receiptSeed!);
            string? hashRef = remove ? null : "hashref_" + Sha256Hex(receiptSeed!);
            long? byteLength = remove ? null : 42;
            string? mediaType = remove ? null : "text/plain";
            WorkspaceContentBinding binding = new(
                "tenant-a",
                "folder-a",
                "workspace-a",
                taskId,
                commandId,
                operationId,
                fileId,
                version,
                ExpectedVersion: version - 1,
                lockFence,
                receiptId,
                hashRef,
                byteLength,
                mediaType,
                PolicyVersion: "1.1.0",
                PolicyDigest: "policy-digest-1",
                kind,
                pathDigest,
                ContentReadable: !remove);

            return new WorkspaceFileMutationAccepted(
                "tenant-a",
                "tenant-a",
                "folder-a",
                "workspace-a",
                FolderWorkspaceLifecycleEvent.FileMutated,
                operationId,
                kind,
                remove ? "RemoveFile" : "PutFileInline",
                "content_allowed",
                pathDigest,
                hashRef,
                byteLength,
                mediaType,
                remove ? null : "inline_decoded",
                byteLength,
                "user-a",
                "corr-1",
                taskId,
                commandId,
                $"fp-{commandId}",
                baseTime.AddSeconds(version))
            {
                ContentBinding = binding,
                OwnerFileId = fileId,
                MutationTargetDigest = targetDigest,
            };
        }

        List<IFolderEvent> BuildHistory(int extraFileCount)
        {
            List<IFolderEvent> events =
            [
                new FolderCreated("tenant-a", "tenant-a", "folder-a", "Disposition Folder", null, null, [],
                    FolderLifecycleState.Active, FolderRepositoryBindingState.Unbound,
                    "user-a", "corr-1", "task-a", "created", "fp-created", baseTime),
                new RepositoryBindingRequested("tenant-a", "tenant-a", "folder-a", "binding-a", "provider-a", "profile-a",
                    "policy-a", "user-a", "corr-1", "task-a", "binding-req", "fp-binding-req", baseTime),
                new RepositoryBound("tenant-a", "tenant-a", "folder-a", "binding-a", "provider-a",
                    "corr-1", "task-a", "binding-done", "fp-binding-done", baseTime),
                new FolderWorkspaceLifecycleEventRecorded("tenant-a", "tenant-a", "folder-a", "workspace-a",
                    FolderWorkspaceLifecycleEvent.WorkspacePrepared, null, "prepare-1", "corr-1", "task-a",
                    "prepared", "fp-prepared", baseTime),
                new WorkspaceLockAcquired("tenant-a", "tenant-a", "folder-a", "workspace-a",
                    FolderWorkspaceLifecycleEvent.WorkspaceLocked, "lock-1", "exclusive_write", 300, "task-a",
                    baseTime, baseTime, baseTime.AddSeconds(300), "lease_until_expiry",
                    "user-a", "corr-1", "task-a", "lock-key-1", "fp-lock-1", baseTime)
                { LockFence = 1 },
                // Stage tracked receipt on file-tracked, then commit it, then supersede and re-commit in a second task.
                CreateMutation("docs/tracked.txt", "file-tracked", "op-tr-1", "cmd-tr-1", "add", 1, 1, "task-a", "tracked-v1"),
            ];

            for (int fileIndex = 0; fileIndex < extraFileCount; fileIndex++)
            {
                string fileId = $"file-{fileIndex:D4}";
                string path = $"docs/dir-{fileIndex / 100:D2}/file-{fileIndex:D4}.txt";
                events.Add(CreateMutation(path, fileId, $"op-{fileIndex:D4}-1", $"cmd-{fileIndex:D4}-1", "add", 1, 1, "task-a", $"seed-{fileIndex:D4}-1"));
                events.Add(CreateMutation(path, fileId, $"op-{fileIndex:D4}-2", $"cmd-{fileIndex:D4}-2", "change", 2, 1, "task-a", $"seed-{fileIndex:D4}-2"));
                if (fileIndex % 2 == 0)
                {
                    events.Add(CreateMutation(path, fileId, $"op-{fileIndex:D4}-3", $"cmd-{fileIndex:D4}-3", "remove", 3, 1, "task-a", null));
                }
            }

            events.Add(new WorkspaceCommitSucceeded("tenant-a", "tenant-a", "folder-a", "workspace-a",
                FolderWorkspaceLifecycleEvent.CommitSucceeded, "commit-1", "sha-commit-1", "success",
                "author-ref", "main", "standard", "digest-commit-1", "user-a", "corr-1", "task-a",
                "commit-key-1", "fp-commit-1", baseTime.AddMinutes(1)));
            events.Add(new WorkspaceLockReleased("tenant-a", "tenant-a", "folder-a", "workspace-a",
                FolderWorkspaceLifecycleEvent.WorkspaceLockReleased, "lock-1", "task-a", "caller_completed", "lease_until_expiry",
                baseTime, baseTime, baseTime.AddSeconds(300), "user-a", "corr-1", "task-a",
                "release-key-1", "fp-release-1", baseTime.AddMinutes(2)));
            events.Add(new WorkspaceLockAcquired("tenant-a", "tenant-a", "folder-a", "workspace-a",
                FolderWorkspaceLifecycleEvent.WorkspaceLocked, "lock-2", "exclusive_write", 300, "task-b",
                baseTime.AddMinutes(3), baseTime.AddMinutes(3), baseTime.AddMinutes(8), "lease_until_expiry",
                "user-a", "corr-2", "task-b", "lock-key-2", "fp-lock-2", baseTime.AddMinutes(3))
            { LockFence = 2 });
            events.Add(CreateMutation("docs/tracked.txt", "file-tracked", "op-tr-2", "cmd-tr-2", "change", 2, 2, "task-b", "tracked-v2"));
            events.Add(new WorkspaceCommitSucceeded("tenant-a", "tenant-a", "folder-a", "workspace-a",
                FolderWorkspaceLifecycleEvent.CommitSucceeded, "commit-2", "sha-commit-2", "success",
                "author-ref", "main", "standard", "digest-commit-2", "user-a", "corr-2", "task-b",
                "commit-key-2", "fp-commit-2", baseTime.AddMinutes(4)));
            return events;
        }

        Type[] folderEventTypes = typeof(IFolderEvent).Assembly
            .GetTypes()
            .Where(static type => type.IsClass && !type.IsAbstract && typeof(IFolderEvent).IsAssignableFrom(type))
            .ToArray();
        FolderEventReplay replay = new(new Hexalith.EventStore.Client.Events.EventPayloadEvolutionRegistry(folderEventTypes, []));

        // 1. Exact DispositionGeneration parity against legacy Action<FolderState, FolderState> observer.
        List<IFolderEvent> parityEvents = BuildHistory(extraFileCount: 10);
        long expectedGeneration = long.MinValue;
        FolderState legacyFolded = FolderStateApply.ApplyBatch(
            FolderState.Empty,
            parityEvents,
            FolderStreamName.Create("tenant-a", "folder-a"),
            (before, after) =>
            {
                if (WorkspaceContentErasure.DispositionChanged(before, after, scope, trackedReceipt))
                {
                    expectedGeneration = checked(expectedGeneration + 1);
                }
            });

        WorkspaceContentProductionGateway parityGateway = new();
        parityGateway.Events.AddRange(parityEvents);
        WorkspaceContentStateReader parityReader = new(new InMemoryFolderRepository(), parityGateway, replay, TimeProvider.System);
        WorkspaceContentState parityState = await parityReader.ReadAsync(scope, cancellationToken, trackedReceipt).ConfigureAwait(true);
        parityState.DispositionGeneration.ShouldBe(expectedGeneration);
        parityState.State.ContentPublications.Count.ShouldBe(legacyFolded.ContentPublications.Count);
        parityState.State.CommittedContentReferences.ShouldBe(legacyFolded.CommittedContentReferences, ignoreOrder: true);
        WorkspaceContentErasure.HasLiveReference(parityState.State, trackedReceiptId).ShouldBeFalse();

        // 2. Linear O(n) allocation scaling across 5x stream size (200 vs 1,000 extra files) with dispositionReceipt.
        WorkspaceContentProductionGateway smallGateway = new();
        smallGateway.Events.AddRange(BuildHistory(extraFileCount: 200));
        WorkspaceContentStateReader smallReader = new(new InMemoryFolderRepository(), smallGateway, replay, TimeProvider.System);
        WorkspaceContentState smallResult = await smallReader.ReadAsync(scope, cancellationToken, trackedReceipt).ConfigureAwait(true);

        WorkspaceContentProductionGateway largeGateway = new();
        largeGateway.Events.AddRange(BuildHistory(extraFileCount: 1_000));
        WorkspaceContentStateReader largeReader = new(new InMemoryFolderRepository(), largeGateway, replay, TimeProvider.System);
        WorkspaceContentState largeResult = await largeReader.ReadAsync(scope, cancellationToken, trackedReceipt).ConfigureAwait(true);

        smallResult.DispositionGeneration.ShouldBe(expectedGeneration);
        largeResult.DispositionGeneration.ShouldBe(expectedGeneration);
        largeResult.State.ContentPublications.Count.ShouldBe(2_502);

        // Measure the synchronous fold path directly on the current thread so async thread hops never skew GC counters.
        Hexalith.EventStore.Contracts.Identity.AggregateIdentity identity = new(scope.TenantId, scope.Domain, scope.AggregateId);
        Hexalith.EventStore.Contracts.Streams.AuthoritativeEventStream smallStream = (await new Hexalith.EventStore.Client.Streams.AuthoritativeEventStreamReader(
            smallGateway, TimeProvider.System, TimeSpan.FromSeconds(2)).ReadAsync(identity, cancellationToken).ConfigureAwait(true)).Stream.ShouldNotBeNull();
        Hexalith.EventStore.Contracts.Streams.AuthoritativeEventStream largeStream = (await new Hexalith.EventStore.Client.Streams.AuthoritativeEventStreamReader(
            largeGateway, TimeProvider.System, TimeSpan.FromSeconds(2)).ReadAsync(identity, cancellationToken).ConfigureAwait(true)).Stream.ShouldNotBeNull();

        // Warm JIT before measuring allocations.
        _ = WorkspaceContentStateReader.FoldCommittedStreamWithDisposition(replay, smallStream, scope, trackedReceipt);

        long smallBefore = GC.GetAllocatedBytesForCurrentThread();
        (_, long? smallSyncGeneration) = WorkspaceContentStateReader.FoldCommittedStreamWithDisposition(replay, smallStream, scope, trackedReceipt);
        long smallAllocated = GC.GetAllocatedBytesForCurrentThread() - smallBefore;

        long largeBefore = GC.GetAllocatedBytesForCurrentThread();
        (FolderState largeSyncFolded, long? largeSyncGeneration) = WorkspaceContentStateReader.FoldCommittedStreamWithDisposition(replay, largeStream, scope, trackedReceipt);
        long largeAllocated = GC.GetAllocatedBytesForCurrentThread() - largeBefore;

        smallSyncGeneration.ShouldBe(expectedGeneration);
        largeSyncGeneration.ShouldBe(expectedGeneration);
        largeSyncFolded.ContentPublications.Count.ShouldBe(2_502);
        smallAllocated.ShouldBeGreaterThan(0);
        double scalingRatio = (double)largeAllocated / smallAllocated;
        scalingRatio.ShouldBeLessThan(10.0);
        largeAllocated.ShouldBeLessThan(64L * 1024 * 1024);
    }
}

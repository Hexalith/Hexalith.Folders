using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapr.Client;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService.Content;
using Hexalith.EventStore.Client.Tests.Projections;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Server.Content;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;
using Shouldly;
using Xunit;
using PathMetadata = Hexalith.Folders.Aggregates.Folder.PathMetadata;

namespace Hexalith.Folders.Server.Tests;

public sealed class WorkspaceContentProductionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("fence")]
    [InlineData("head")]
    [InlineData("lease")]
    [InlineData("grant")]
    public async Task ProductionAuthorityFencesPreparationAndRecoversTheCommittedDecision(string? stale)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync(actorAuthority: true).ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var (accepted, publication) = await fixture.PrepareEvidenceAsync("docs/authority.txt", "publication evidence");
        var token = TestContext.Current.CancellationToken;
        var actorState = fixture.State;
        if (stale == "grant") actorState = actorState with
        {
            ContentErasureGrants = new Dictionary<string, long> { [publication.Changes[0].ReceiptId!] = 1 },
        };
        using (var actorScope = fixture.Scope())
        {
            var services = actorScope.ServiceProvider;
            var actor = services.GetRequiredService<IFolderRepository>().ShouldBeOfType<ActorFoldedFolderRepository>();
            actor.Begin(publication.Scope.TenantId, publication.Scope.AggregateId,
                new DomainServiceCurrentState(JsonSerializer.SerializeToElement(actorState), [], publication.ExpectedVersion, publication.ExpectedVersion));
            var store = services.GetRequiredService<IAuthoritativeContentStore>();
            var request = stale switch
            {
                "head" => publication with { ExpectedVersion = publication.ExpectedVersion - 1 },
                "fence" => publication with { LockFence = publication.LockFence + 1 },
                _ => publication,
            };
            if (stale == "lease") fixture.Clock.Now = fixture.Clock.Now.AddHours(2);
            if (stale is not null)
            {
                string before = SnapshotPersistedContent(fixture);
                await Should.ThrowAsync<ContentConflictException>(() => store.PrepareAsync(fixture.Principal, request, token));
                SnapshotPersistedContent(fixture).ShouldBe(before);
                return;
            }

            await store.PrepareAsync(fixture.Principal, request, token);
            (await store.RecoverAsync(fixture.Principal, publication.Scope, publication.CommandId, token)).ShouldBe(ContentPublicationOutcome.Pending);
            (await store.ListAsync(fixture.Principal, publication.Scope, token)).ShouldBeEmpty();
        }

        fixture.Gateway.Events.Add(accepted);
        using var recoveredScope = fixture.Scope();
        var recovered = recoveredScope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
        (await recovered.RecoverAsync(fixture.Principal, publication.Scope, publication.CommandId, token)).ShouldBe(ContentPublicationOutcome.Accepted);
        var file = (await recovered.ListAsync(fixture.Principal, publication.Scope, token)).ShouldHaveSingleItem();
        file.Change.FileId.ShouldBe(accepted.OwnerFileId);
        file.Receipt.Id.ShouldBe(accepted.ContentBinding!.ReceiptId);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(nameof(CommandStatus.Rejected), true)]
    [InlineData(nameof(CommandStatus.TimedOut), true)]
    [InlineData(nameof(CommandStatus.PublishFailed), false)]
    [InlineData("foreign", false)]
    [InlineData("retryable", false)]
    [InlineData("committed", false)]
    public async Task RecoveryRequiresExactTerminalNonAcceptance(string? status, bool rejected)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var (_, publication) = await fixture.PrepareEvidenceAsync("docs/recovery.txt", "pending publication");
        var token = TestContext.Current.CancellationToken;
        if (status is not null)
        {
            CommandStatus terminal = Enum.TryParse(status, out CommandStatus parsed) ? parsed : CommandStatus.TimedOut;
            fixture.Gateway.Statuses[publication.CommandId] = new("correlation-a", terminal.ToString(), (int)terminal, MessageId: publication.CommandId)
            {
                TenantId = publication.Scope.TenantId,
                Domain = publication.Scope.Domain,
                AggregateId = status == "foreign" ? "other-folder" : publication.Scope.AggregateId,
                FailureReason = "FailedBeforeAppend",
                Retryable = status == "retryable",
                CommittedEventSequence = status == "committed" ? publication.ExpectedVersion + 1 : null,
            };
        }

        using var scope = fixture.Scope();
        var authority = scope.ServiceProvider.GetRequiredService<IContentAuthority>();
        (await authority.GetPublicationOutcomeAsync(publication, token))
            .ShouldBe(rejected ? ContentPublicationOutcome.Rejected : ContentPublicationOutcome.Pending);
    }

    [Fact]
    public async Task MissingLedgerForAnActiveBoundVersionFailsClosed()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "live receipt");
        var token = TestContext.Current.CancellationToken;
        string ledger = fixture.Dapr.TrySaveByteOperations.Select(write => write.Key)
            .First(key => key.StartsWith("authoritative-content:metadata:", StringComparison.Ordinal));
        string exactScopeDigest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(fixture.ContentScope)));
        ledger.ShouldBe("authoritative-content:metadata:" + exactScopeDigest);
        var (stored, etag) = await fixture.Dapr.GetByteStateAndETagAsync("statestore", ledger, ConsistencyMode.Strong, null!, token);
        stored.IsEmpty.ShouldBeFalse();
        (await fixture.Dapr.TryDeleteStateAsync("statestore", ledger, etag, new StateOptions { Concurrency = ConcurrencyMode.FirstWrite }, null!, token)).ShouldBeTrue();
        fixture.State.FileIdentities[accepted.OwnerFileId!].Active.ShouldBeTrue();

        using var scope = fixture.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>()
            .QueryAsync(fixture.RangeRequest(0, 1), token);
        result.Status.ShouldBe(WorkspaceFileContextSourceStatus.Unavailable);
        result.ContentBytes.ShouldBeNull();
    }

    [Theory]
    [InlineData(null, WorkspaceFileContextSourceStatus.Available, false)]
    [InlineData("advanced", WorkspaceFileContextSourceStatus.Unavailable, false)]
    [InlineData("foreign", WorkspaceFileContextSourceStatus.Unavailable, false)]
    [InlineData(null, WorkspaceFileContextSourceStatus.Available, true)]
    [InlineData("foreign", WorkspaceFileContextSourceStatus.Unavailable, true)]
    public async Task RangeFoldsOnceAndFencesTheBodyReadWithAnExactCurrentHead(string? change,
        WorkspaceFileContextSourceStatus expected, bool pendingPublication)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        await fixture.PublishAsync("docs/a.txt", "live receipt", recoverPublication: !pendingPublication);
        fixture.Gateway.EventPageReads = 0;
        int heads = 0;
        int headAfterReadingBody = pendingPublication ? 5 : 4;
        fixture.Gateway.ObserveHead = page => ++heads == headAfterReadingBody ? change switch
        {
            "advanced" => page with { Metadata = page.Metadata with { LatestSequence = page.Metadata.LatestSequence + 1 } },
            "foreign" => page with { AggregateId = "foreign-folder" },
            _ => page,
        } : page;

        using var scope = fixture.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>()
            .QueryAsync(fixture.RangeRequest(0, 1), TestContext.Current.CancellationToken);

        fixture.Gateway.EventPageReads.ShouldBe(1);
        heads.ShouldBe(expected == WorkspaceFileContextSourceStatus.Available ? headAfterReadingBody + 1 : headAfterReadingBody);
        result.Status.ShouldBe(expected);
        result.ContentBytes.ShouldBe(expected == WorkspaceFileContextSourceStatus.Available ? "bA==" : null);
    }

    [Fact]
    public async Task AChangedSourceHeadDuringClassificationReturnsSourceUnavailability()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "original");
        fixture.Sensitivity.After = () =>
        {
            fixture.Gateway.Events.Add(new WorkspaceContentErasureAuthorized("tenant-a", "tenant-a", "folder-a",
                "workspace-a", "content_" + new string('e', 64), fixture.Gateway.Events.Count, "user-a",
                "unrelated", "retention-task", "unrelated-grant", "fingerprint", fixture.Clock.Now));
            return Task.CompletedTask;
        };
        using var scope = fixture.Scope();
        var request = fixture.RangeRequest(0, 1) with { Kind = WorkspaceFileContextQueryKind.Tree, Paths = [], Limit = 10 };
        var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>()
            .QueryAsync(request, TestContext.Current.CancellationToken);
        result.Status.ShouldBe(WorkspaceFileContextSourceStatus.Unavailable);
        result.Items.ShouldBeEmpty();
        fixture.State.ContentPublications.Values.ShouldHaveSingleItem().ShouldBe(accepted.ContentBinding);
    }

    [Fact]
    public async Task ReplayIsScopedAndDuplicatesConflictWithoutSelectingAnIncarnation()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "existing file");
        var binding = accepted.ContentBinding!;
        var state = fixture.State;
        WorkspaceContentBinding? Replay(FolderState current, ContentScope scope, string task)
            => WorkspaceContentAuthority.ValidateIngress(current, scope, task, accepted.OperationId, "add",
                WorkspaceContentProductionFixture.Path("docs/a.txt"), binding.ContentHashReference, binding.ByteLength,
                binding.MediaType, binding.LockFence, 0, "caller-supplied-owner", fixture.Clock.Now);
        Replay(state, fixture.ContentScope, accepted.TaskId).ShouldBe(binding);
        var newTaskAndWorkspace = state with { WorkspaceId = "workspace-b", WorkspaceLockHolderTaskId = "task-b" };
        Replay(newTaskAndWorkspace, fixture.ContentScope with { WorkspaceId = "workspace-b" }, "task-b").ShouldBeNull();
        var duplicate = state with
        {
            ContentPublications = new Dictionary<string, WorkspaceContentBinding>(state.ContentPublications)
            { ["second"] = binding with { CommandId = "second" } },
        };
        Should.Throw<ContentConflictException>(() => Replay(duplicate, fixture.ContentScope, accepted.TaskId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PathPolicyDenialPrecedesStaleFenceForMutationAndRead(bool authorityDenied)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "original");
        if (authorityDenied) fixture.Permissions.Allowed = false;
        else fixture.Sensitivity.Decision = WorkspaceFileSensitivityDecision.Redacted;
        using var client = fixture.App.GetTestClient();
        var token = TestContext.Current.CancellationToken;
        using var upload = WorkspaceContentProductionFixture.UploadRequest(accepted, "original"u8.ToArray(), expectedFence: 10);
        using var mutation = await client.SendAsync(upload, token);
        using var query = fixture.QueryRequest("range", new
        {
            requestSchemaVersion = "v1",
            path = WorkspaceContentProductionFixture.Path("docs/a.txt"),
            startOffset = 100,
            endOffset = 101,
        });
        int priorSourceReads = fixture.Gateway.EventPageReads;
        using var read = await client.SendAsync(query, token);
        fixture.Gateway.EventPageReads.ShouldBe(priorSourceReads);
        foreach (var response in new[] { mutation, read })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            var problem = JsonConvert.DeserializeObject<FileSafeResourceUnavailableProblem>(await response.Content.ReadAsStringAsync(token));
            problem.ShouldNotBeNull();
        }
        fixture.Gateway.Submissions.ShouldBe(0);
    }

    [Theory]
    [InlineData("Docs/a.txt")]
    [InlineData("docs/a.txt/child")]
    [InlineData("docs")]
    public async Task CurrentNamespaceRejectsAliasAndFileDirectoryCollisions(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "original");
        using var client = fixture.App.GetTestClient();
        var token = TestContext.Current.CancellationToken;
        using var upload = WorkspaceContentProductionFixture.UploadRequest(accepted, "original"u8.ToArray(), path: path);
        using var mutation = await client.SendAsync(upload, token);
        mutation.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var scope = fixture.Scope();
        var read = fixture.RangeRequest(0, 1) with
        {
            Paths = [new(WorkspaceContentProductionFixture.Path(path), "digest", "content_allowed", "tenant_sensitive", "not_redacted")],
        };
        var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>().QueryAsync(read, token);
        result.Status.ShouldBe(WorkspaceFileContextSourceStatus.PathValidationFailed);
        fixture.Gateway.Submissions.ShouldBe(0);
    }

    [Theory]
    [InlineData(false, 262145, HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(false, 1048577, HttpStatusCode.UnprocessableEntity)]
    [InlineData(true, 262145, HttpStatusCode.BadRequest)]
    public async Task ContentSizeRoutingPrecedesMismatchAndJsonDescriptorsCannotStage(bool descriptorOnly, int length, HttpStatusCode expected)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "original");
        using var request = WorkspaceContentProductionFixture.UploadRequest(accepted, new byte[length], descriptorOnly: descriptorOnly);
        using var client = fixture.App.GetTestClient();
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(expected);
        if (expected == HttpStatusCode.RequestEntityTooLarge)
            response.Headers.GetValues("X-Hexalith-Retry-Transport").ShouldBe(["stream"]);
        fixture.Gateway.Submissions.ShouldBe(0);
    }

    [Theory]
    [InlineData(409, "folder-command-rejected", "AppendConflict", 409, "concurrency_conflict")]
    [InlineData(409, "folder-command-rejected", null, 400, "validation_error")]
    [InlineData(403, null, null, 404, "resource_unavailable")]
    [InlineData(404, null, null, 404, "resource_unavailable")]
    [InlineData(503, null, null, 503, "file_policy_unavailable")]
    public async Task GatewayDenialUsesVerifiedRetainedOrCanonicalSafeOutcome(
        int gatewayStatus, string? reason, string? rejectionCode, int expectedStatus, string expectedCode)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        fixture.Gateway.SubmissionFailure = new EventStoreGatewayException(gatewayStatus, "Synthetic rejection", reasonCode: reason);
        if (rejectionCode is not null)
        {
            const string correlation = "correlation_0123456789";
            const string execution = "protected-execution";
            var rejected = FolderCommandRejected.Create(rejectionCode, FoldersServerModule.MutateFilesCommandType,
                "tenant-a", "tenant-a", "folder-a", "user-a", correlation, "task-a", execution);
            fixture.Gateway.RetainedRejections.Add(new StreamReadEvent(fixture.Gateway.Events.Count + 1,
                typeof(FolderCommandRejected).FullName!, JsonSerializer.SerializeToUtf8Bytes(rejected), "json", 1,
                "rejection-event", correlation, execution, fixture.Clock.Now, "user-a"));
        }
        using var client = fixture.App.GetTestClient();
        using var request = fixture.NewUploadRequest();
        var token = TestContext.Current.CancellationToken;
        using var response = await client.SendAsync(request, token);
        string json = await response.Content.ReadAsStringAsync(token);
        ((int)response.StatusCode).ShouldBe(expectedStatus, json);
        var problem = Newtonsoft.Json.Linq.JObject.Parse(json);
        problem.Value<string>("code").ShouldBe(expectedCode);
        problem.Value<bool>("retryable").ShouldBe(expectedStatus == 503);
        fixture.Gateway.Submissions.ShouldBe(1);
        fixture.State.ContentPublications.ShouldBeEmpty();
    }

    [Fact]
    public async Task MalformedMultipartHeadersReturnABounded400WithoutAdmission()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        using var client = fixture.App.GetTestClient();
        using var request = fixture.NewUploadRequest();
        request.Content!.Dispose();
        request.Content = new StringContent("--test-boundary\r\nX-Oversized: " + new string('a', 17000) + "\r\n\r\n\r\n--test-boundary--");
        request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("multipart/form-data; boundary=test-boundary");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        fixture.Gateway.Submissions.ShouldBe(0);
        fixture.Dapr.TrySaveByteOperations.ShouldBeEmpty();
    }

    [Fact]
    public async Task BatchLeaseExpiryAfterPreparationRejectsTheFinalMetadataDecision()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync(expireAfterPreparation: true).ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        byte[] bytes = Encoding.UTF8.GetBytes("batch bytes");
        var receipt = await fixture.StageAsync(bytes).ConfigureAwait(true);
        using var scope = fixture.Scope();
        var services = scope.ServiceProvider;
        var authorization = await services.GetRequiredService<LayeredFolderAuthorizationService>().AuthorizeAsync(new("tenant-a", "user-a", "user-a", "mutate_files",
            LayeredFolderOperationPolicy.Mutation(), EventStoreClaimTransformEvidence.Allowed("tenant-a", "user-a", ["mutate_files"]), "folder-a", "correlation-a", "task-a", null, null), TestContext.Current.CancellationToken).ConfigureAwait(true);
        services.GetRequiredService<Hexalith.Folders.Server.Authorization.ILayeredFolderAuthorizationResultAccessor>().BeginScope(authorization);
        var command = new CommandEnvelope("batch-message", "tenant-a", "folders", "folder-a", FoldersServerModule.MutateFilesCommandType,
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                requestSchemaVersion = "v1",
                workspaceId = "workspace-a",
                taskId = "task-a",
                items = new[] { new {
                operationId = "operation-batch", fileOperationKind = "add", transportOperation = "PutFileInline", pathMetadata = WorkspaceContentProductionFixture.Path("docs/a.txt"),
                contentHashReference = "hashref_" + receipt.Sha256, byteLength = bytes.Length, mediaType = "text/plain", transportEvidenceKind = "inline_decoded", observedByteLength = bytes.Length,
                contentReceiptId = receipt.Id, expectedLockFence = 1, expectedFileVersion = 0 } }
            }), "correlation-a", null, "user-a", new Dictionary<string, string> { ["taskId"] = "task-a" });
        var current = new DomainServiceCurrentState(JsonSerializer.SerializeToElement(fixture.State), [], 5, 5);
        var processor = services.GetServices<Hexalith.EventStore.Client.Handlers.IDomainProcessor>().OfType<FolderDomainProcessor>().Single();
        var result = await processor.ProcessAsync(command, current).ConfigureAwait(true);
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>().Code.ShouldBe(nameof(FolderResultCode.LockExpired));
        var store = (WorkspaceContentExpiringStore)services.GetRequiredService<IAuthoritativeContentStore>();
        store.Prepared.ShouldBeTrue();
        (await store.ListAsync(fixture.Principal, fixture.ContentScope, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EquivalentReplayUsesAcceptedEvidenceAfterLeaseExpiryOrTaskClosure(bool closed)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "original").ConfigureAwait(true);
        if (closed) fixture.Commit(); else fixture.Clock.Now = fixture.Clock.Now.AddHours(2);
        using var client = fixture.App.GetTestClient();
        using var response = await client.SendAsync(WorkspaceContentProductionFixture.UploadRequest(accepted, Encoding.UTF8.GetBytes("original")), TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        fixture.Gateway.Submissions.ShouldBe(1);
        // Removal/physical disposal never lets equivalent replay recreate a readable body.
        if (closed) fixture.Resume();
        var removed = await fixture.PublishAsync("docs/a.txt", "", accepted, remove: true).ConfigureAwait(true);
        using var scope = fixture.Scope();
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext!.Items[WorkspaceContentRetentionEndpoints.CorrelationItem]
            = "operator_correlation_0123456";
        var store = scope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
        var receipt = accepted.ContentBinding!.ReceiptId!;
        fixture.FailTask();
        (await store.ApplyDispositionAsync(fixture.Principal, fixture.ContentScope, receipt, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeFalse();
        fixture.Clock.Now = fixture.Clock.Now.AddDays(8);
        // A committed receipt remains protected even after staged removal.
        if (!closed) (await store.ApplyDispositionAsync(fixture.Principal, fixture.ContentScope, receipt, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeTrue();
        using var replay = await client.SendAsync(WorkspaceContentProductionFixture.UploadRequest(accepted, Encoding.UTF8.GetBytes("original")), TestContext.Current.CancellationToken).ConfigureAwait(true);
        replay.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>().QueryAsync(fixture.RangeRequest(0, 1), TestContext.Current.CancellationToken).ConfigureAwait(true);
        result.Status.ShouldBe(WorkspaceFileContextSourceStatus.NotFoundSafe);
    }

    [Fact]
    public async Task MultipartReplayVerifiesActualBytesBeforeAcceptedSourceShortcut()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        string content = new('a', 262145);
        var accepted = await fixture.PublishAsync("docs/a.txt", content).ConfigureAwait(true);
        using var client = fixture.App.GetTestClient();
        byte[] changed = Encoding.UTF8.GetBytes(content); changed[^1] = (byte)'b';
        using var response = await client.SendAsync(WorkspaceContentProductionFixture.UploadRequest(accepted, changed, multipart: true), TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        fixture.Gateway.Submissions.ShouldBe(0);
    }

    [Theory]
    [InlineData(WorkspaceFileSensitivityDecision.Redacted, HttpStatusCode.NotFound)]
    [InlineData(WorkspaceFileSensitivityDecision.Unavailable, HttpStatusCode.ServiceUnavailable)]
    public async Task MutationSensitivityFailsBeforeBodyWritesOrAdmission(WorkspaceFileSensitivityDecision decision, HttpStatusCode status)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        fixture.Sensitivity.Decision = decision;
        using var client = fixture.App.GetTestClient();
        using var response = await client.SendAsync(fixture.NewUploadRequest(), TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        fixture.Dapr.TrySaveByteOperations.ShouldBeEmpty(); fixture.Gateway.Submissions.ShouldBe(0);
    }

    [Theory]
    [InlineData("revoke")]
    [InlineData("remove")]
    [InlineData("policy")]
    [InlineData("watermark")]
    public async Task RangeCannotDisclose416AfterCurrentStateChangesDuringSensitivityAwait(string change)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "original").ConfigureAwait(true);
        fixture.Sensitivity.After = async () =>
        {
            if (change == "revoke") fixture.Permissions.Allowed = false;
            else if (change == "watermark") fixture.Permissions.Watermark = null;
            else if (change == "remove") _ = await fixture.PublishAsync("docs/a.txt", "", accepted, remove: true).ConfigureAwait(true);
            else fixture.App.Configuration["Folders:WorkspaceFilePolicy:Excludes:0"] = "docs/**";
        };
        using var scope = fixture.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>().QueryAsync(fixture.RangeRequest(100, 101), TestContext.Current.CancellationToken).ConfigureAwait(true);
        result.Status.ShouldNotBe(WorkspaceFileContextSourceStatus.RangeUnsatisfiable);
        result.Status.ShouldNotBe(WorkspaceFileContextSourceStatus.Available);
        result.Range.ShouldBeNull(); result.Items.ShouldBeEmpty(); result.ContentBytes.ShouldBeNull();
        if (change == "watermark")
        {
            result.Status.ShouldBe(WorkspaceFileContextSourceStatus.Unavailable);
            fixture.State.ContentPublications.ShouldContain(pair => pair.Value.ReceiptId == accepted.ContentBinding!.ReceiptId);
            fixture.State.FileIdentities[accepted.OwnerFileId!].Active.ShouldBeTrue();
        }
    }

    /// <summary>Fences every awaited namespace classification against current complete authorization.</summary>
    /// <param name="incompleteEvidence">Whether the current permission watermark is lost instead of access being revoked.</param>
    /// <param name="sensitivity">The classification returned after authority changes.</param>
    [Theory]
    [InlineData(false, WorkspaceFileSensitivityDecision.Allowed)]
    [InlineData(false, WorkspaceFileSensitivityDecision.Redacted)]
    [InlineData(false, WorkspaceFileSensitivityDecision.Unavailable)]
    [InlineData(true, WorkspaceFileSensitivityDecision.Allowed)]
    [InlineData(true, WorkspaceFileSensitivityDecision.Redacted)]
    [InlineData(true, WorkspaceFileSensitivityDecision.Unavailable)]
    public async Task NamespaceClassificationRechecksAuthorityBeforeConsumingEachAwaitedResult(
        bool incompleteEvidence, WorkspaceFileSensitivityDecision sensitivity)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var first = await fixture.PublishAsync("docs/a.txt", "alpha").ConfigureAwait(true);
        var second = await fixture.PublishAsync("docs/b.txt", "beta").ConfigureAwait(true);
        string persistedBefore = SnapshotPersistedContent(fixture);
        fixture.Sensitivity.Decision = sensitivity;
        fixture.Sensitivity.After = () =>
        {
            if (incompleteEvidence) fixture.Permissions.Watermark = null;
            else fixture.Permissions.Allowed = false;
            return Task.CompletedTask;
        };
        using var scope = fixture.Scope();
        var request = fixture.RangeRequest(0, 1) with
        {
            Kind = WorkspaceFileContextQueryKind.Tree,
            Paths = [],
            Limit = 10,
            StartOffset = null,
            EndOffset = null,
        };
        var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>()
            .QueryAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);
        result.Status.ShouldBe(incompleteEvidence
            ? WorkspaceFileContextSourceStatus.Unavailable : WorkspaceFileContextSourceStatus.NotFoundSafe);
        fixture.Sensitivity.Calls.ShouldBe(1);
        result.Items.ShouldBeEmpty(); result.ContentBytes.ShouldBeNull(); result.Range.ShouldBeNull();
        fixture.State.ContentPublications.ShouldContain(pair => pair.Value.ReceiptId == first.ContentBinding!.ReceiptId);
        fixture.State.ContentPublications.ShouldContain(pair => pair.Value.ReceiptId == second.ContentBinding!.ReceiptId);
        fixture.State.FileIdentities[first.OwnerFileId!].Active.ShouldBeTrue();
        fixture.State.FileIdentities[second.OwnerFileId!].Active.ShouldBeTrue();
        SnapshotPersistedContent(fixture).ShouldBe(persistedBefore);
    }

    /// <summary>Discards accumulated namespace output when authority changes during a later pending classification.</summary>
    /// <param name="incompleteEvidence">Whether the permission watermark is removed instead of access being revoked.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingSecondClassificationRechecksAuthorityBeforeObservingThirdEntry(bool incompleteEvidence)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var first = await fixture.PublishAsync("docs/a.txt", "alpha").ConfigureAwait(true);
        var second = await fixture.PublishAsync("docs/b.txt", "beta").ConfigureAwait(true);
        var third = await fixture.PublishAsync("docs/c.txt", "gamma").ConfigureAwait(true);
        string persistedBefore = SnapshotPersistedContent(fixture);
        TaskCompletionSource secondPending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sensitivity.BeforeResult = (call, cancellationToken) =>
        {
            if (call != 2) return Task.CompletedTask;
            secondPending.SetResult();
            return releaseSecond.Task.WaitAsync(cancellationToken);
        };
        using var scope = fixture.Scope();
        var request = fixture.RangeRequest(0, 1) with
        {
            Kind = WorkspaceFileContextQueryKind.Tree,
            Paths = [],
            Limit = 10,
            StartOffset = null,
            EndOffset = null,
        };
        Task<WorkspaceFileContextSourceResult> pending = scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>()
            .QueryAsync(request, TestContext.Current.CancellationToken);
        try
        {
            await secondPending.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
            pending.IsCompleted.ShouldBeFalse();
            fixture.Sensitivity.Calls.ShouldBe(2);
            if (incompleteEvidence) fixture.Permissions.Watermark = null;
            else fixture.Permissions.Allowed = false;
        }
        finally
        {
            releaseSecond.TrySetResult();
        }

        var result = await pending.ConfigureAwait(true);
        result.Status.ShouldBe(incompleteEvidence
            ? WorkspaceFileContextSourceStatus.Unavailable : WorkspaceFileContextSourceStatus.NotFoundSafe);
        fixture.Sensitivity.Calls.ShouldBe(2);
        result.Items.ShouldBeEmpty(); result.ContentBytes.ShouldBeNull(); result.Range.ShouldBeNull();
        foreach (var accepted in new[] { first, second, third })
        {
            fixture.State.ContentPublications.ShouldContain(pair => pair.Value.ReceiptId == accepted.ContentBinding!.ReceiptId);
            fixture.State.FileIdentities[accepted.OwnerFileId!].Active.ShouldBeTrue();
        }
        SnapshotPersistedContent(fixture).ShouldBe(persistedBefore);
    }

    private static string SnapshotPersistedContent(WorkspaceContentProductionFixture fixture)
        => JsonSerializer.Serialize(new
        {
            Folder = fixture.State,
            Content = fixture.Dapr.TrySaveByteOperations.Select(operation => operation.Key)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                .ToDictionary(key => key, key => fixture.Dapr.ByteStoreValue(key), StringComparer.Ordinal),
        });

    [Fact]
    public async Task DirectLegacyContentReauthorizationPreservesTheRequestTaskInValidatorContexts()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var accepted = await fixture.PublishAsync("docs/a.txt", "original").ConfigureAwait(true);
        using var scope = fixture.Scope();
        fixture.Validator.Requests.Clear();
        var result = await scope.ServiceProvider.GetRequiredService<IWorkspaceFileContextSource>()
            .QueryAsync(fixture.RangeRequest(0, 1), TestContext.Current.CancellationToken).ConfigureAwait(true);
        result.Status.ShouldBe(WorkspaceFileContextSourceStatus.Available);
        fixture.Validator.Requests.ShouldNotBeEmpty();
        foreach (var request in fixture.Validator.Requests)
        {
            request.SafeContext.TaskId.ShouldBe(accepted.TaskId);
            request.SafeContext.OperationScope.ShouldBe("folder-a");
            request.SafeContext.ActionToken.ShouldBe("mutate_files");
        }
        fixture.State.ContentPublications.ShouldContain(pair => pair.Value.ReceiptId == accepted.ContentBinding!.ReceiptId);
    }

    [Fact]
    public async Task ProducedRangeSearchAndGlobWireShapesDeserializeWithCanonicalWatermarksAndTruncation()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        var added = await fixture.PublishAsync("docs/a.txt", "needle alpha").ConfigureAwait(true);
        await fixture.PublishAsync("docs/b.txt", "needle beta").ConfigureAwait(true);
        await fixture.PublishAsync("other/c.txt", "unrelated").ConfigureAwait(true);
        using var client = fixture.App.GetTestClient();
        using var search = fixture.QueryRequest("search", new { requestSchemaVersion = "v1", queryFamily = "search", queryText = "needle", limit = 1 });
        using var response = await client.SendAsync(search, TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        var wire = JsonConvert.DeserializeObject<FileSearchResult>(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        var item = wire.Items.ShouldHaveSingleItem();
        item.Path.NormalizedPath.ShouldBe("docs/a.txt");
        item.FileId.ShouldBe(added.OwnerFileId);
        item.Version.ShouldBe(1);
        wire.Page.IsTruncated.ShouldBeTrue();
        using var glob = fixture.QueryRequest("glob", new { requestSchemaVersion = "v1", queryFamily = "glob", globPattern = "docs/*.txt", limit = 10 });
        using var globResponse = await client.SendAsync(glob, TestContext.Current.CancellationToken).ConfigureAwait(true);
        globResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tree = JsonConvert.DeserializeObject<FileTreeResult>(await globResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        tree.Items.Select(value => value.Path.NormalizedPath).ShouldBe(["docs/a.txt", "docs/b.txt"]);
        using var range = fixture.QueryRequest("range", new { requestSchemaVersion = "v1", path = WorkspaceContentProductionFixture.Path("docs/a.txt"), startOffset = 0, endOffset = 1 });
        using var rangeResponse = await client.SendAsync(range, TestContext.Current.CancellationToken).ConfigureAwait(true);
        rangeResponse.StatusCode.ShouldBe(HttpStatusCode.OK, await rangeResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        JsonConvert.DeserializeObject<FileRangeReadCompleteResult>(await rangeResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
    }

    /// <summary>Verifies that redelivering a MutateFiles batch whose items all replay returns clean empty-event replay matching single-item replay.</summary>
    /// <param name="itemCount">The number of items in the batch.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AllReplayedContentBatchReturnsCleanEmptyEventReplay(int itemCount)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync(actorAuthority: true).ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        CancellationToken token = TestContext.Current.CancellationToken;

        var items = new List<object>(itemCount);
        for (int index = 0; index < itemCount; index++)
        {
            byte[] bytes = Encoding.UTF8.GetBytes($"batch-replay-item-{index}");
            ContentReceipt receipt = await fixture.StageAsync(bytes).ConfigureAwait(true);
            items.Add(CreateBatchItem($"operation-replay-{index}", $"docs/replay-{index}.txt", bytes, receipt));
        }

        CommandEnvelope batchCommand = CreateBatchCommand($"batch-replay-{itemCount}", items);
        var firstResult = await ExecuteProcessCommandAsync(fixture, batchCommand, token).ConfigureAwait(true);
        firstResult.IsRejection.ShouldBeFalse();
        firstResult.IsSuccess.ShouldBeTrue();
        firstResult.Events.Count.ShouldBe(itemCount);
        foreach (WorkspaceFileMutationAccepted accepted in firstResult.Events.Cast<WorkspaceFileMutationAccepted>())
        {
            fixture.Gateway.Events.Add(accepted);
        }

        using (var recoverScope = fixture.Scope())
        {
            var store = recoverScope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
            (await store.RecoverAsync(fixture.Principal, fixture.ContentScope, batchCommand.MessageId, token).ConfigureAwait(true))
                .ShouldBe(ContentPublicationOutcome.Accepted);
        }

        string persistedBefore = SnapshotPersistedContent(fixture);
        int writesBefore = fixture.Dapr.TrySaveByteOperations.Count;

        var replayResult = await ExecuteProcessCommandAsync(fixture, batchCommand, token).ConfigureAwait(true);
        replayResult.IsRejection.ShouldBeFalse();
        replayResult.IsNoOp.ShouldBeTrue();
        replayResult.Events.ShouldBeEmpty();
        using (JsonDocument replayDoc = JsonDocument.Parse(replayResult.ResultPayload.ShouldNotBeNull()))
        {
            replayDoc.RootElement.GetProperty("status").GetString().ShouldBe("accepted");
            replayDoc.RootElement.GetProperty("idempotentReplay").GetBoolean().ShouldBeTrue();
            replayDoc.RootElement.GetProperty("correlationId").GetString().ShouldBe("correlation-a");
            replayDoc.RootElement.GetProperty("taskId").GetString().ShouldBe("task-a");
            replayDoc.RootElement.GetProperty("idempotencyKey").GetString().ShouldBe(batchCommand.MessageId);
        }

        fixture.Dapr.TrySaveByteOperations.Count.ShouldBe(writesBefore);
        SnapshotPersistedContent(fixture).ShouldBe(persistedBefore);
    }

    /// <summary>Verifies that a mixed batch with one replayed item and one fresh item publishes only the fresh item and emits only its event regardless of item ordering.</summary>
    /// <param name="freshFirst">Whether the fresh item appears before the replayed item in the batch.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedContentBatchReplaysAppliedItemAndPublishesOnlyFreshItem(bool freshFirst)
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync(actorAuthority: true).ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        CancellationToken token = TestContext.Current.CancellationToken;

        string batchMessageId = freshFirst ? "batch-mixed-fresh-first" : "batch-mixed";
        byte[] replayedBytes = Encoding.UTF8.GetBytes("already-applied-first-item");
        ContentReceipt replayedReceipt = await fixture.StageAsync(replayedBytes).ConfigureAwait(true);
        byte[] freshBytes = Encoding.UTF8.GetBytes("fresh-second-item");
        ContentReceipt freshReceipt = await fixture.StageAsync(freshBytes).ConfigureAwait(true);

        // Seed the replayed item via single-item MutateFiles using the batch item's deterministic idempotency key.
        string replayedItemKey = WorkspaceContentBinding.BatchItemKey(batchMessageId, "op-replayed");
        CommandEnvelope singleSeed = new(
            replayedItemKey,
            "tenant-a",
            "folders",
            "folder-a",
            FoldersServerModule.MutateFilesCommandType,
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                requestSchemaVersion = "v1",
                workspaceId = "workspace-a",
                taskId = "task-a",
                operationId = "op-replayed",
                fileOperationKind = "add",
                transportOperation = "PutFileInline",
                pathMetadata = WorkspaceContentProductionFixture.Path("docs/first.txt"),
                contentHashReference = "hashref_" + replayedReceipt.Sha256,
                byteLength = replayedBytes.Length,
                mediaType = "text/plain",
                transportEvidenceKind = "inline_decoded",
                observedByteLength = replayedBytes.Length,
                contentReceiptId = replayedReceipt.Id,
                expectedLockFence = 1,
                expectedFileVersion = 0,
            }),
            "correlation-a",
            null,
            "user-a",
            new Dictionary<string, string> { ["taskId"] = "task-a" });
        var seedResult = await ExecuteProcessCommandAsync(fixture, singleSeed, token).ConfigureAwait(true);
        seedResult.IsSuccess.ShouldBeTrue();
        WorkspaceFileMutationAccepted firstAccepted = seedResult.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkspaceFileMutationAccepted>();
        fixture.Gateway.Events.Add(firstAccepted);

        using (var recoverSeedScope = fixture.Scope())
        {
            var store = recoverSeedScope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
            (await store.RecoverAsync(fixture.Principal, fixture.ContentScope, replayedItemKey, token).ConfigureAwait(true))
                .ShouldBe(ContentPublicationOutcome.Accepted);
        }

        object replayedItem = CreateBatchItem("op-replayed", "docs/first.txt", replayedBytes, replayedReceipt);
        object freshItem = CreateBatchItem("op-fresh", "docs/second.txt", freshBytes, freshReceipt);
        object[] orderedItems = freshFirst ? [freshItem, replayedItem] : [replayedItem, freshItem];
        CommandEnvelope mixedBatch = CreateBatchCommand(batchMessageId, orderedItems);
        var mixedResult = await ExecuteProcessCommandAsync(fixture, mixedBatch, token).ConfigureAwait(true);
        mixedResult.IsRejection.ShouldBeFalse();
        mixedResult.IsSuccess.ShouldBeTrue();
        WorkspaceFileMutationAccepted freshAccepted = mixedResult.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkspaceFileMutationAccepted>();
        freshAccepted.OperationId.ShouldBe("op-fresh");
        freshAccepted.IdempotencyKey.ShouldBe(WorkspaceContentBinding.BatchItemKey(batchMessageId, "op-fresh"));
        freshAccepted.ContentBinding.ShouldNotBeNull();
        freshAccepted.ContentBinding!.CommandId.ShouldBe(batchMessageId);
        fixture.Gateway.Events.Add(freshAccepted);

        using var verifyScope = fixture.Scope();
        var authoritativeStore = verifyScope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
        (await authoritativeStore.RecoverAsync(fixture.Principal, fixture.ContentScope, batchMessageId, token).ConfigureAwait(true))
            .ShouldBe(ContentPublicationOutcome.Accepted);
        var visibleFiles = await authoritativeStore.ListAsync(fixture.Principal, fixture.ContentScope, token).ConfigureAwait(true);
        visibleFiles.Count.ShouldBe(2);
        visibleFiles.ShouldContain(file => file.Change.FileId == firstAccepted.OwnerFileId && file.Receipt.Id == replayedReceipt.Id);
        visibleFiles.ShouldContain(file => file.Change.FileId == freshAccepted.OwnerFileId && file.Receipt.Id == freshReceipt.Id);
    }

    /// <summary>Verifies that redelivering a MutateFiles batch containing change and remove items returns clean empty-event replay without mutating persisted state.</summary>
    [Fact]
    public async Task ChangeAndRemoveContentBatchReplaysCleanlyWithoutMutatingPersistedState()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync(actorAuthority: true).ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        CancellationToken token = TestContext.Current.CancellationToken;

        WorkspaceFileMutationAccepted changeTarget = await fixture.PublishAsync("docs/change-target.txt", "before-change").ConfigureAwait(true);
        WorkspaceFileMutationAccepted removeTarget = await fixture.PublishAsync("docs/remove-target.txt", "before-remove").ConfigureAwait(true);

        byte[] changedBytes = Encoding.UTF8.GetBytes("after-change-content");
        ContentReceipt changedReceipt = await fixture.StageAsync(changedBytes).ConfigureAwait(true);

        CommandEnvelope batchCommand = CreateBatchCommand(
            "batch-change-remove",
            [
                new
                {
                    operationId = "op-change",
                    fileOperationKind = "change",
                    transportOperation = "PutFileInline",
                    pathMetadata = WorkspaceContentProductionFixture.Path("docs/change-target.txt"),
                    contentHashReference = "hashref_" + changedReceipt.Sha256,
                    byteLength = changedBytes.Length,
                    mediaType = "text/plain",
                    transportEvidenceKind = "inline_decoded",
                    observedByteLength = changedBytes.Length,
                    contentReceiptId = changedReceipt.Id,
                    ownerFileId = changeTarget.OwnerFileId,
                    expectedLockFence = 1,
                    expectedFileVersion = 1,
                },
                new
                {
                    operationId = "op-remove",
                    fileOperationKind = "remove",
                    transportOperation = "metadataOnlyRemoval",
                    pathMetadata = WorkspaceContentProductionFixture.Path("docs/remove-target.txt"),
                    ownerFileId = removeTarget.OwnerFileId,
                    expectedLockFence = 1,
                    expectedFileVersion = 1,
                },
            ]);

        var firstResult = await ExecuteProcessCommandAsync(fixture, batchCommand, token).ConfigureAwait(true);
        firstResult.IsRejection.ShouldBeFalse();
        firstResult.IsSuccess.ShouldBeTrue();
        WorkspaceFileMutationAccepted[] acceptedEvents = firstResult.Events.Cast<WorkspaceFileMutationAccepted>().ToArray();
        acceptedEvents.Length.ShouldBe(2);
        acceptedEvents.ShouldContain(e => e.OperationId == "op-change" && e.FileOperationKind == "change");
        acceptedEvents.ShouldContain(e => e.OperationId == "op-remove" && e.FileOperationKind == "remove");
        foreach (WorkspaceFileMutationAccepted accepted in acceptedEvents)
        {
            fixture.Gateway.Events.Add(accepted);
        }

        using (var recoverScope = fixture.Scope())
        {
            var store = recoverScope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
            (await store.RecoverAsync(fixture.Principal, fixture.ContentScope, batchCommand.MessageId, token).ConfigureAwait(true))
                .ShouldBe(ContentPublicationOutcome.Accepted);
            var visibleFiles = await store.ListAsync(fixture.Principal, fixture.ContentScope, token).ConfigureAwait(true);
            var remainingFile = visibleFiles.ShouldHaveSingleItem();
            remainingFile.Change.FileId.ShouldBe(changeTarget.OwnerFileId);
            remainingFile.Receipt.Id.ShouldBe(changedReceipt.Id);
        }

        string persistedBefore = SnapshotPersistedContent(fixture);
        int writesBefore = fixture.Dapr.TrySaveByteOperations.Count;

        var replayResult = await ExecuteProcessCommandAsync(fixture, batchCommand, token).ConfigureAwait(true);
        replayResult.IsRejection.ShouldBeFalse();
        replayResult.IsNoOp.ShouldBeTrue();
        replayResult.Events.ShouldBeEmpty();
        using (JsonDocument replayDoc = JsonDocument.Parse(replayResult.ResultPayload.ShouldNotBeNull()))
        {
            replayDoc.RootElement.GetProperty("status").GetString().ShouldBe("accepted");
            replayDoc.RootElement.GetProperty("idempotentReplay").GetBoolean().ShouldBeTrue();
            replayDoc.RootElement.GetProperty("correlationId").GetString().ShouldBe("correlation-a");
            replayDoc.RootElement.GetProperty("taskId").GetString().ShouldBe("task-a");
            replayDoc.RootElement.GetProperty("idempotencyKey").GetString().ShouldBe(batchCommand.MessageId);
        }

        fixture.Dapr.TrySaveByteOperations.Count.ShouldBe(writesBefore);
        SnapshotPersistedContent(fixture).ShouldBe(persistedBefore);
    }

    /// <summary>Verifies that a redelivered batch with a conflicting payload rejects with IdempotencyConflict and leaks no uncommitted content.</summary>
    [Fact]
    public async Task RedeliveredContentBatchWithConflictingPayloadRejectsWithIdempotencyConflictAndLeaksNoContent()
    {
        var fixture = await WorkspaceContentProductionFixture.CreateAsync(actorAuthority: true).ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        CancellationToken token = TestContext.Current.CancellationToken;

        const string batchMessageId = "batch-conflict";
        byte[] originalBytes = Encoding.UTF8.GetBytes("original-content");
        ContentReceipt originalReceipt = await fixture.StageAsync(originalBytes).ConfigureAwait(true);
        byte[] siblingBytes = Encoding.UTF8.GetBytes("fresh-sibling-must-not-publish");
        ContentReceipt siblingReceipt = await fixture.StageAsync(siblingBytes).ConfigureAwait(true);
        byte[] conflictingBytes = Encoding.UTF8.GetBytes("conflicting-content-different-bytes");
        ContentReceipt conflictingReceipt = await fixture.StageAsync(conflictingBytes).ConfigureAwait(true);

        CommandEnvelope initialBatch = CreateBatchCommand(
            batchMessageId,
            [CreateBatchItem("op-conflict", "docs/original.txt", originalBytes, originalReceipt)]);
        var initialResult = await ExecuteProcessCommandAsync(fixture, initialBatch, token).ConfigureAwait(true);
        initialResult.IsSuccess.ShouldBeTrue();
        WorkspaceFileMutationAccepted initialAccepted = initialResult.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkspaceFileMutationAccepted>();
        fixture.Gateway.Events.Add(initialAccepted);

        using (var recoverScope = fixture.Scope())
        {
            var store = recoverScope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
            (await store.RecoverAsync(fixture.Principal, fixture.ContentScope, batchMessageId, token).ConfigureAwait(true))
                .ShouldBe(ContentPublicationOutcome.Accepted);
        }

        string persistedBefore = SnapshotPersistedContent(fixture);
        int writesBefore = fixture.Dapr.TrySaveByteOperations.Count;

        // First item is a fresh sibling that stages into the in-memory batch; second item conflicts on the existing key.
        CommandEnvelope conflictingBatch = CreateBatchCommand(
            batchMessageId,
            [
                CreateBatchItem("op-sibling", "docs/sibling.txt", siblingBytes, siblingReceipt),
                CreateBatchItem("op-conflict", "docs/original.txt", conflictingBytes, conflictingReceipt),
            ]);
        var conflictResult = await ExecuteProcessCommandAsync(fixture, conflictingBatch, token).ConfigureAwait(true);
        conflictResult.IsRejection.ShouldBeTrue();
        conflictResult.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>()
            .Code.ShouldBe(nameof(FolderResultCode.IdempotencyConflict));

        fixture.Dapr.TrySaveByteOperations.Count.ShouldBe(writesBefore);
        SnapshotPersistedContent(fixture).ShouldBe(persistedBefore);

        using var verifyScope = fixture.Scope();
        var authoritativeStore = verifyScope.ServiceProvider.GetRequiredService<IAuthoritativeContentStore>();
        var visibleFiles = await authoritativeStore.ListAsync(fixture.Principal, fixture.ContentScope, token).ConfigureAwait(true);
        var onlyFile = visibleFiles.ShouldHaveSingleItem();
        onlyFile.Change.FileId.ShouldBe(initialAccepted.OwnerFileId);
        onlyFile.Receipt.Id.ShouldBe(originalReceipt.Id);
    }

    private static object CreateBatchItem(string operationId, string path, byte[] bytes, ContentReceipt receipt)
        => new
        {
            operationId,
            fileOperationKind = "add",
            transportOperation = "PutFileInline",
            pathMetadata = WorkspaceContentProductionFixture.Path(path),
            contentHashReference = "hashref_" + receipt.Sha256,
            byteLength = bytes.Length,
            mediaType = "text/plain",
            transportEvidenceKind = "inline_decoded",
            observedByteLength = bytes.Length,
            contentReceiptId = receipt.Id,
            expectedLockFence = 1,
            expectedFileVersion = 0,
        };

    private static CommandEnvelope CreateBatchCommand(string messageId, IReadOnlyList<object> items)
        => new(
            messageId,
            "tenant-a",
            "folders",
            "folder-a",
            FoldersServerModule.MutateFilesCommandType,
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                requestSchemaVersion = "v1",
                workspaceId = "workspace-a",
                taskId = "task-a",
                items,
            }),
            "correlation-a",
            null,
            "user-a",
            new Dictionary<string, string> { ["taskId"] = "task-a" });

    private static async Task<Hexalith.EventStore.Contracts.Results.DomainResult> ExecuteProcessCommandAsync(
        WorkspaceContentProductionFixture fixture,
        CommandEnvelope command,
        CancellationToken cancellationToken)
    {
        using var scope = fixture.Scope();
        var services = scope.ServiceProvider;
        var authorization = await services.GetRequiredService<LayeredFolderAuthorizationService>().AuthorizeAsync(
            new(
                "tenant-a",
                "user-a",
                "user-a",
                "mutate_files",
                LayeredFolderOperationPolicy.Mutation(),
                EventStoreClaimTransformEvidence.Allowed("tenant-a", "user-a", ["mutate_files"]),
                "folder-a",
                "correlation-a",
                "task-a",
                null,
                null),
            cancellationToken).ConfigureAwait(true);
        services.GetRequiredService<Hexalith.Folders.Server.Authorization.ILayeredFolderAuthorizationResultAccessor>()
            .BeginScope(authorization);
        long sequence = fixture.Gateway.Events.Count;
        var current = new DomainServiceCurrentState(JsonSerializer.SerializeToElement(fixture.State), [], sequence, sequence);
        var processor = services.GetServices<Hexalith.EventStore.Client.Handlers.IDomainProcessor>()
            .OfType<FolderDomainProcessor>()
            .Single();
        return await processor.ProcessAsync(command, current).ConfigureAwait(true);
    }
}


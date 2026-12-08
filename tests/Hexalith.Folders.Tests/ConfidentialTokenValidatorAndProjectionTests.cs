using System.Text.Json;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Queries.ContextSearch;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Queries.OpsConsole;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Tests;

/// <summary>
/// Story 12.7-D — verifies domain validators, operational-status projections, semantic-indexing evidence,
/// OpsConsole factories, and observability preserve canonical <c>pd8_v1_</c> correlation tokens without
/// unkeyed SHA-256 re-hashing, emit explicit <c>withheld</c> disclosure metadata, and preserve
/// non-confidential behavior unchanged.
/// </summary>
public sealed class ConfidentialTokenValidatorAndProjectionTests
{
    private const string TenantId = "tenant-a";
    private const string FolderId = "folder-a";
    private const string WorkspaceId = "workspace-a";

    private static readonly ConfidentialCorrelationToken RepoToken = ParseToken("pd8_v1_" + new string('1', 64));

    private static readonly ConfidentialCorrelationToken BranchToken = ParseToken("pd8_v1_" + new string('2', 64));

    private static readonly ConfidentialCorrelationToken PathToken = ParseToken("pd8_v1_" + new string('3', 64));

    private static readonly ConfidentialCorrelationToken CommitToken = ParseToken("pd8_v1_" + new string('4', 64));

    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 9, 30, 0, TimeSpan.Zero);

    private static ConfidentialCorrelationToken ParseToken(string value)
    {
        ConfidentialCorrelationToken.TryParse(value, out ConfidentialCorrelationToken? parsed).ShouldBeTrue();
        return parsed!;
    }

    [Fact]
    public void ValidatorsPreserveCanonicalPd8TokensWithoutUnkeyedRehashingAndKeepNonConfidentialUnchanged()
    {
        // 1. Repository ref fingerprint preserves canonical pd8_v1_ token verbatim (never re-hashed).
        BindRepository confidentialBind = new(
            TenantId, TenantId, FolderId, "v1", "repo-1", "binding-github", RepoToken.Value,
            "branch-policy-1", "provider_binding", "actor-1", "corr-1", "task-1", "msg-1", null);
        FolderCommandValidator.ExternalRepositoryRefFingerprint(confidentialBind).ShouldBe(RepoToken.Value);

        BindRepository plainBind = confidentialBind with { ExternalRepositoryRef = "acme/non-confidential-repo" };
        string plainRepoFingerprint = FolderCommandValidator.ExternalRepositoryRefFingerprint(plainBind);
        plainRepoFingerprint.Length.ShouldBe(64);
        plainRepoFingerprint.ShouldNotStartWith("pd8_v1_");

        // 2. Branch ref validators accept canonical pd8_v1_ tokens.
        FolderCommandValidator.IsValidBranchRefToken(BranchToken.Value).ShouldBeTrue();
        FolderCommandValidator.AreValidBranchRefPatterns([BranchToken.Value], required: true).ShouldBeTrue();

        // 3. WorkspacePathPolicyValidator validates canonical pd8_v1_ tokens and preserves token as digest.
        PathMetadata confidentialPath = new(PathToken.Value, PathToken.Value, "content_allowed", "NFC");
        WorkspacePathPolicyValidator.Validate(confidentialPath).IsAccepted.ShouldBeTrue();
        WorkspacePathPolicyValidator.ComputePathMetadataDigest(confidentialPath).ShouldBe(PathToken.Value);
        WorkspacePathPolicyValidator.ComputeMutationTargetDigest(WorkspaceId, confidentialPath).ShouldBe(PathToken.Value);

        // Non-confidential path still computes deterministic pathmeta_ + 64-hex SHA-256 digest.
        PathMetadata plainPath = new("docs/readme.md", "readme.md", "content_allowed", "NFC");
        WorkspacePathPolicyValidator.Validate(plainPath).IsAccepted.ShouldBeTrue();
        string plainDigest = WorkspacePathPolicyValidator.ComputePathMetadataDigest(plainPath);
        plainDigest.ShouldStartWith("pathmeta_");
        plainDigest.Length.ShouldBe(73);
        plainDigest.ShouldNotStartWith("pd8_v1_");

        // 4. Commit command validator accepts canonical pd8_v1_ tokens for branch target, path digest, and commit message classification.
        CommitWorkspace command = new(
            TenantId,
            TenantId,
            FolderId,
            "v1",
            WorkspaceId,
            "op-commit-1",
            "authorref_service",
            BranchToken.Value,
            CommitToken.Value,
            PathToken.Value,
            "actor-1",
            "corr-1",
            "task-1",
            "msg-1",
            null);
        FolderCommandValidator.Validate(command).IsAccepted.ShouldBeTrue();
    }

    [Fact]
    public void OperationalStatusFoldAndSemanticIndexingEvidenceSurfaceWithheldDisclosureForCanonicalTokens()
    {
        // 1. OperationalStatusFold sets DisclosureState = "withheld" on confidential WorkspaceCommitSucceeded.
        FolderCreated created = new(
            TenantId, TenantId, FolderId, "Folder A", null, FolderId, [],
            FolderLifecycleState.Active, FolderRepositoryBindingState.Unbound,
            "actor-1", "corr-1", "task-1", "msg-1", "fp-1", T0);
        ExistingRepositoryBindingRequested bindingRequested = new(
            TenantId, TenantId, FolderId, "repo-1", "binding-github", RepoToken.Value, "branch-policy-1",
            "actor-1", "corr-1b", "task-1", "msg-1b", "fp-1b", T0.AddSeconds(2));
        RepositoryBound repoBound = new(
            TenantId, TenantId, FolderId, "repo-1", "binding-github",
            "corr-1c", "task-1", "msg-1c", "fp-1c", T0.AddSeconds(4));
        WorkspacePreparationRequested prepRequested = new(
            TenantId, TenantId, FolderId, WorkspaceId, "repo-1", "branch-policy-1", "ws-policy-1",
            "actor-1", "corr-2a", "task-1", "msg-2a", "fp-2a", T0.AddSeconds(6));
        FolderWorkspaceLifecycleEventRecorded prepared = new(
            TenantId, TenantId, FolderId, WorkspaceId, FolderWorkspaceLifecycleEvent.WorkspacePrepared,
            null, WorkspaceId, "corr-2b", "task-1", "msg-2b", "fp-2b", T0.AddSeconds(10), "actor-1");
        DateTimeOffset lockAt = T0.AddSeconds(20);
        WorkspaceLockAcquired locked = new(
            TenantId, TenantId, FolderId, WorkspaceId, FolderWorkspaceLifecycleEvent.WorkspaceLocked,
            "lock-1", "exclusive_write", 600, "task-1", lockAt, lockAt, lockAt.AddSeconds(600),
            "lease_fence", "actor-1", "corr-3", "task-1", "msg-3", "fp-3", lockAt);
        WorkspaceFileMutationAccepted accepted = new(
            TenantId, TenantId, FolderId, WorkspaceId, FolderWorkspaceLifecycleEvent.FileMutated,
            "op-file-1", "add", "inline_small_file", "content_allowed", PathToken.Value,
            "hashref_" + new string('a', 64), 128, "text/plain",
            "inline_payload", 128, "actor-1", "corr-3b", "task-1", "msg-3b", "fp-3b", T0.AddSeconds(30));
        WorkspaceCommitSucceeded commitSucceeded = new(
            TenantId, TenantId, FolderId, WorkspaceId, FolderWorkspaceLifecycleEvent.CommitSucceeded,
            "op-commit-1", "commitref_1", "success", "authorref_service", BranchToken.Value,
            "withheld", PathToken.Value,
            "actor-1", "corr-4", "task-1", "msg-4", "fp-4", T0.AddMinutes(1));

        OperationalStatusEvent[] prefix =
        [
            new(1, "msg-1", T0, new string('a', 64), created),
            new(2, "msg-1b", T0.AddSeconds(2), new string('1', 64), bindingRequested),
            new(3, "msg-1c", T0.AddSeconds(4), new string('2', 64), repoBound),
            new(4, "msg-2a", T0.AddSeconds(6), new string('3', 64), prepRequested),
            new(5, "msg-2b", T0.AddSeconds(10), new string('b', 64), prepared),
            new(6, "msg-3", T0.AddSeconds(20), new string('c', 64), locked),
            new(7, "msg-3b", T0.AddSeconds(30), new string('f', 64), accepted),
        ];

        OperationalStatusFoldResult folded = OperationalStatusFold.Apply(
            TenantId,
            FolderId,
            current: null,
            [.. prefix, new OperationalStatusEvent(8, "msg-4", T0.AddMinutes(1), new string('d', 64), commitSucceeded)]);

        OperationalWorkspaceStatus workspace = folded.Workspaces[WorkspaceId];
        workspace.Workspace.ProviderOutcome.ChangedPathMetadataDigest.ShouldBe(PathToken.Value);
        workspace.Workspace.ProviderOutcome.DisclosureState.ShouldBe(ConfidentialDisclosureStateExtensions.WithheldWireValue);

        // Non-confidential commit keeps DisclosureState null (backward-compatible serialization).
        WorkspaceFileMutationAccepted plainAccepted = accepted with
        {
            OperationId = "op-file-plain",
            PathMetadataDigest = "digest_workspace_plain",
            CorrelationId = "corr-3c",
            IdempotencyKey = "msg-3c",
            IdempotencyFingerprint = "fp-3c",
        };
        WorkspaceCommitSucceeded plainCommit = new(
            TenantId, TenantId, FolderId, WorkspaceId, FolderWorkspaceLifecycleEvent.CommitSucceeded,
            "op-commit-plain", "commitref_2", "success", "authorref_service", "branchref_main",
            "generated_summary", "digest_workspace_plain",
            "actor-1", "corr-5", "task-1", "msg-5", "fp-5", T0.AddMinutes(2));
        ExistingRepositoryBindingRequested plainBindingRequested = bindingRequested with
        {
            ExternalRepositoryRefFingerprint = new string('9', 64),
        };
        OperationalStatusFoldResult plainFolded = OperationalStatusFold.Apply(
            TenantId,
            FolderId,
            current: null,
            [
                prefix[0],
                new OperationalStatusEvent(2, "msg-1b", T0.AddSeconds(2), new string('1', 64), plainBindingRequested),
                prefix[2],
                prefix[3],
                prefix[4],
                prefix[5],
                new OperationalStatusEvent(7, "msg-3c", T0.AddSeconds(30), new string('9', 64), plainAccepted),
                new OperationalStatusEvent(8, "msg-5", T0.AddMinutes(2), new string('e', 64), plainCommit),
            ]);
        plainFolded.Workspaces[WorkspaceId].Workspace.ProviderOutcome.DisclosureState.ShouldBeNull();
        JsonSerializer.Serialize(plainFolded.Workspaces[WorkspaceId].Workspace.ProviderOutcome)
            .ShouldNotContain("disclosureState");

        // 2. SemanticIndexingEvidence.FromMutation captures DisclosureState = "withheld" + PathCorrelationToken.
        SemanticIndexingEvidence evidence = SemanticIndexingEvidence.FromMutation(accepted);
        evidence.DisclosureState.ShouldBe("withheld");
        evidence.PathCorrelationToken.ShouldBe(PathToken.Value);

        // 3. OpsConsole & Observability withheld factories produce distinct withheld state and bucket duration.
        RedactionMetadataView withheldMeta = RedactionMetadataView.Withheld();
        withheldMeta.Visibility.ShouldBe("withheld");
        withheldMeta.ReasonCode.ShouldBe("withheld");

        ChangedPathEvidenceView withheldPathView = ChangedPathEvidenceView.Withheld(PathToken);
        withheldPathView.EvidenceKind.ShouldBe("withheld");
        withheldPathView.Reference.ShouldBe(PathToken.Value);

        RedactableDiagnosticIdentifierView withheldIdView = RedactableDiagnosticIdentifierView.Withheld(PathToken);
        withheldIdView.Value.ShouldBe(PathToken.Value);
        withheldIdView.Redaction.Visibility.ShouldBe("withheld");

        FolderAuditObservation withheldAudit = FolderAuditSanitizer.Create(
            new FolderAuditObservationBuilder
            {
                OperationKind = FolderAuditOperationKind.ProcessCommand,
                Result = FolderAuditResult.Success,
                TenantId = TenantId,
                Timestamp = T0,
                Duration = TimeSpan.FromMilliseconds(42),
                RedactionState = FolderAuditRedactionState.Withheld,
            });
        withheldAudit.DurationEvidence.ShouldBe("100ms");
    }

    [Fact]
    public async Task FolderIndexingStatusQueryHandlerSurfacesWithheldSensitivityAndCorrelationToken()
    {
        InMemoryFolderTenantAccessProjectionStore tenantStore = new();
        await tenantStore.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = TenantId,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-1"] = new FolderTenantPrincipalEvidence("user-1", "Member"),
                },
                Watermark = 1,
                LastEventTimestamp = T0,
                ProjectionWatermark = "wm-1",
            },
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        FixedUtcClock clock = new(T0);
        LayeredFolderAuthorizationService auth = new(
            new TenantAccessAuthorizer(tenantStore, clock, new TenantAccessOptions()),
            new StubPermissionEvidenceProvider(TenantId),
            new StubEventStoreValidator(),
            new StubDaprPolicyProvider(),
            clock);

        SemanticIndexingFileVersionIdentity identity = new(
            TenantId,
            TenantId,
            FolderId,
            WorkspaceId,
            "op-1",
            PathToken.Value,
            "fv-confidential-1",
            "hashref_" + new string('b', 64),
            $"folders://{TenantId}/organizations/{TenantId}/folders/{FolderId}/workspaces/{WorkspaceId}/file-versions/fv-confidential-1");
        SemanticIndexingBridgeEntry entry = new(
            identity,
            SemanticIndexingBridgeStatus.Indexed,
            "memories_accepted",
            retryable: false,
            "corr-idx-1",
            "task-idx-1",
            T0,
            new SemanticIndexingEvidence(
                publishedEventId: identity.SourceUri,
                pathPolicyClass: "content_allowed",
                byteLength: 256,
                mediaType: "text/plain",
                disclosureState: "withheld",
                pathCorrelationToken: PathToken.Value));

        StubBridgeReadModel bridge = new([entry]);
        FolderIndexingStatusQueryHandler handler = new(auth, bridge, clock);

        FolderIndexingStatusQueryResult result = await handler.HandleAsync(
            new FolderIndexingStatusQuery(
                FolderId,
                TenantId,
                "user-1",
                EventStoreClaimTransformEvidence.Allowed(TenantId, "user-1", [ContextSearchQueryHandler.ActionToken]),
                "corr-idx-1",
                "task-idx-1",
                null,
                null),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Code.ShouldBe(FolderIndexingStatusResultCode.Allowed);
        FolderIndexingStatusItem item = result.Items.ShouldHaveSingleItem();
        item.Sensitivity.ShouldBe("withheld");
        item.Redaction.ShouldBe("not_redacted");
        item.CorrelationToken.ShouldBe(PathToken.Value);
    }

    [Fact]
    public async Task FolderScopedDiagnosticsQueryHandlerNormalizesConfidentialTokensToWithheldWhilePreservingRedacted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemoryFolderTenantAccessProjectionStore tenantStore = new();
        await tenantStore.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = TenantId,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-1"] = new FolderTenantPrincipalEvidence("user-1", "Member"),
                },
                Watermark = 1,
                LastEventTimestamp = T0,
                ProjectionWatermark = "wm-1",
            },
            ct).ConfigureAwait(true);

        FixedUtcClock clock = new(T0);
        LayeredFolderAuthorizationService auth = new(
            new TenantAccessAuthorizer(tenantStore, clock, new TenantAccessOptions()),
            new StubPermissionEvidenceProvider(TenantId),
            new StubEventStoreValidator(),
            new StubDaprPolicyProvider(),
            clock);

        DiagnosticTrustEvidenceView trust = new("fresh", 0, "none", "none");
        DiagnosticReadFreshness freshness = new("eventually_consistent", T0, "wm-1", false);

        DirtyStateDiagnosticsView confidentialDirty = new(
            TenantId,
            FolderId,
            WorkspaceId,
            "operator",
            "dirty",
            "ok",
            trust,
            [new DiagnosticFieldClassificationView("changedPathEvidence", "operator_sanitized")],
            new ChangedPathEvidenceView("digest", PathToken.Value, null, "operator_sanitized"),
            freshness);
        LockDiagnosticsView confidentialLock = new(
            TenantId,
            FolderId,
            WorkspaceId,
            "operator",
            "locked",
            "ok",
            trust,
            [new DiagnosticFieldClassificationView("lockReference", "operator_sanitized")],
            new RedactableDiagnosticIdentifierView(PathToken.Value, "operator_sanitized", new RedactionMetadataView("metadata_only", "not_redacted")),
            freshness);

        FolderScopedDiagnosticsQueryHandler handler = new(auth, new StubOpsConsoleReadModel(confidentialDirty, confidentialLock));
        DiagnosticReadRequest request = new(
            TenantId,
            "user-1",
            EventStoreClaimTransformEvidence.Allowed(TenantId, "user-1", [FolderScopedDiagnosticsQueryHandler.ActionToken]),
            FolderId,
            "corr_diag_1",
            "task_diag_1",
            null,
            null);

        OpsConsoleDiagnosticReadResult<DirtyStateDiagnosticsView> dirtyResult = await handler
            .GetDirtyStateAsync(request, WorkspaceId, ct).ConfigureAwait(true);
        dirtyResult.Code.ShouldBe(DiagnosticReadResultCode.Allowed);
        dirtyResult.Payload!.ChangedPathEvidence.EvidenceKind.ShouldBe("withheld");
        dirtyResult.Payload.ChangedPathEvidence.Digest.ShouldBeNull();
        dirtyResult.Payload.ChangedPathEvidence.Reference.ShouldBe(PathToken.Value);

        OpsConsoleDiagnosticReadResult<LockDiagnosticsView> lockResult = await handler
            .GetLockAsync(request, WorkspaceId, ct).ConfigureAwait(true);
        lockResult.Code.ShouldBe(DiagnosticReadResultCode.Allowed);
        lockResult.Payload!.LockReference.Value.ShouldBe(PathToken.Value);
        lockResult.Payload.LockReference.Redaction.Visibility.ShouldBe("withheld");
        lockResult.Payload.LockReference.Redaction.ReasonCode.ShouldBe("withheld");

        // Redacted views remain redacted (never downgraded to withheld).
        DirtyStateDiagnosticsView redactedDirty = confidentialDirty with
        {
            ChangedPathEvidence = new ChangedPathEvidenceView("redacted", null, null, "operator_sanitized"),
        };
        LockDiagnosticsView redactedLock = confidentialLock with
        {
            LockReference = new RedactableDiagnosticIdentifierView(null, "operator_sanitized", new RedactionMetadataView("redacted", "policy_redacted")),
        };
        FolderScopedDiagnosticsQueryHandler redactedHandler = new(auth, new StubOpsConsoleReadModel(redactedDirty, redactedLock));

        OpsConsoleDiagnosticReadResult<DirtyStateDiagnosticsView> redactedDirtyResult = await redactedHandler
            .GetDirtyStateAsync(request, WorkspaceId, ct).ConfigureAwait(true);
        redactedDirtyResult.Code.ShouldBe(DiagnosticReadResultCode.Allowed);
        redactedDirtyResult.Payload!.ChangedPathEvidence.EvidenceKind.ShouldBe("redacted");

        OpsConsoleDiagnosticReadResult<LockDiagnosticsView> redactedLockResult = await redactedHandler
            .GetLockAsync(request, WorkspaceId, ct).ConfigureAwait(true);
        redactedLockResult.Code.ShouldBe(DiagnosticReadResultCode.Allowed);
        redactedLockResult.Payload!.LockReference.Redaction.Visibility.ShouldBe("redacted");
        redactedLockResult.Payload.LockReference.Value.ShouldBeNull();
    }

    private sealed class StubOpsConsoleReadModel(
        DirtyStateDiagnosticsView dirty,
        LockDiagnosticsView lockView) : IOpsConsoleDiagnosticsReadModel
    {
        public Task<ReadinessDiagnosticsView?> GetReadinessAsync(string managedTenantId, CancellationToken cancellationToken = default)
            => Task.FromResult<ReadinessDiagnosticsView?>(null);

        public Task<LockDiagnosticsView?> GetLockAsync(string managedTenantId, string folderId, string workspaceId, CancellationToken cancellationToken = default)
            => Task.FromResult<LockDiagnosticsView?>(lockView);

        public Task<DirtyStateDiagnosticsView?> GetDirtyStateAsync(string managedTenantId, string folderId, string workspaceId, CancellationToken cancellationToken = default)
            => Task.FromResult<DirtyStateDiagnosticsView?>(dirty);

        public Task<FailedOperationDiagnosticsView?> GetFailedOperationAsync(string managedTenantId, string folderId, string workspaceId, CancellationToken cancellationToken = default)
            => Task.FromResult<FailedOperationDiagnosticsView?>(null);

        public Task<ProviderStatusDiagnosticsView?> GetProviderStatusAsync(string managedTenantId, string folderId, CancellationToken cancellationToken = default)
            => Task.FromResult<ProviderStatusDiagnosticsView?>(null);

        public Task<SyncStatusDiagnosticsView?> GetSyncStatusAsync(string managedTenantId, string folderId, string workspaceId, CancellationToken cancellationToken = default)
            => Task.FromResult<SyncStatusDiagnosticsView?>(null);

        public Task<ProjectionFreshnessDiagnosticsView?> GetProjectionFreshnessAsync(string managedTenantId, CancellationToken cancellationToken = default)
            => Task.FromResult<ProjectionFreshnessDiagnosticsView?>(null);
    }

    private sealed class FixedUtcClock(DateTimeOffset now) : IUtcClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class StubPermissionEvidenceProvider(string organizationId) : IFolderPermissionEvidenceProvider
    {
        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(FolderPermissionEvidenceResult.Allowed("wm-1", organizationId));
    }

    private sealed class StubEventStoreValidator : IEventStoreAuthorizationValidator
    {
        public Task<EventStoreAuthorizationValidationResult> ValidateAsync(
            EventStoreAuthorizationValidationRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(EventStoreAuthorizationValidationResult.Allowed("validator-1"));
    }

    private sealed class StubDaprPolicyProvider : IDaprPolicyEvidenceProvider
    {
        public Task<DaprPolicyEvidenceResult> GetEvidenceAsync(
            DaprPolicyEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(DaprPolicyEvidenceResult.Allowed("folders", "service_invocation_v1"));
    }

    private sealed class StubBridgeReadModel(IReadOnlyList<SemanticIndexingBridgeEntry> entries) : ISemanticIndexingBridgeReadModel
    {
        public bool IsAvailable => true;

        public Task<SemanticIndexingBridgeEntry?> GetFileVersionAsync(
            SemanticIndexingFileVersionIdentity identity,
            CancellationToken cancellationToken = default)
            => Task.FromResult(entries.FirstOrDefault(e => e.Identity.ReadModelKey == identity.ReadModelKey));

        public Task<SemanticIndexingBridgeEntry?> GetFileVersionByIdAsync(
            string managedTenantId,
            string folderId,
            string fileVersionId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(entries.FirstOrDefault(e => e.Identity.FileVersionId == fileVersionId));

        public Task<IReadOnlyList<SemanticIndexingBridgeEntry>> ListFolderAsync(
            string managedTenantId,
            string folderId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(entries);

        public Task<SemanticIndexingBridgeFolderListing> ListFolderWithMetadataAsync(
            string managedTenantId,
            string folderId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new SemanticIndexingBridgeFolderListing(entries, HasEvictedTombstones: false));
    }
}

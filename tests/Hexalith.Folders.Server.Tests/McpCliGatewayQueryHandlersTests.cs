using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Hexalith.EventStore.Contracts.Queries;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.FolderList;
using Hexalith.Folders.Projections.SemanticIndexing;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Queries.ContextSearch;
using Hexalith.Folders.Queries.FolderAccess;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Queries.Gateway;
using Hexalith.Folders.Queries.ProviderReadiness;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;

using static Hexalith.Folders.Server.Tests.McpCliGatewayQueryFixture;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Qualifies the signed public Gateway queries against production handlers and persisted source projections.</summary>
public sealed class McpCliGatewayQueryHandlersTests
{
    private const string SyntheticCredentialShapeBranchRef = "branch_ref_ghp_abcdefghijklmnopqrstuvwxyz";

    /// <summary>Checks registered operations, deny-before-access, paging, freshness, scope and redaction over HTTP.</summary>
    [Fact]
    public async Task SignedCallbacksServeOnlyAuthorizedDurableMetadata()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token).ConfigureAwait(true);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        string actor = ProviderBindingActorId.Create(ProviderBinding);
        object folder = new { folderId = Folder };
        object workspace = new { folderId = Folder, workspaceId = Workspace };
        object taskWorkspace = new { folderId = Folder, workspaceId = Workspace, taskId = TaskId };
        object commit = new { folderId = Folder, workspaceId = Workspace, operationId = CommitOperation };
        object indexing = new { folderId = Folder, taskId = TaskId };
        object providerBinding = new { providerBindingRef = ProviderBinding };
        object readiness = new { providerBindingRef = ProviderBinding, requestedCapability = "repository_creation" };
        object search = new { folderId = Folder, workspaceId = Workspace, taskId = TaskId, queryFamily = "semantic_reference_pending", queryText = "private raw query" };

        (QueryEnvelope Query, string Projection, string Freshness, string Field, string? Value)[] cases =
        [
            (Query("GetBranchRefPolicy", "read_branch_ref_policy", folder), "get-branch-ref-policy", "eventually_consistent", "policyRef", "branch_policy_gateway"),
            (Query("GetCommitEvidence", "query_status", commit) with { EntityId = CommitOperation },
                "get-commit-evidence", "eventually_consistent", "operationId", CommitOperation),
            (Query("GetEffectivePermissions", "read_metadata", indexing) with { EntityId = TaskId },
                "get-effective-permissions", "read_your_writes", "folderId", Folder),
            (Query("GetFolderIndexingStatus", "read_context_search", indexing), "get-folder-indexing-status", "eventually_consistent", "items", null),
            (Query("GetFolderLifecycleStatus", "read_metadata", folder), "get-folder-lifecycle-status", "eventually_consistent", "folderId", Folder),
            (Query("GetProviderBinding", "tenant-context-and-provider-binding-read", providerBinding, actor) with { EntityId = ProviderBinding },
                "get-provider-binding", "eventually_consistent", "providerBindingRef", ProviderBinding),
            (Query("GetProviderOutcome", "query_status", commit) with { EntityId = CommitOperation },
                "get-provider-outcome", "eventually_consistent", "operationId", CommitOperation),
            (Query("GetReconciliationStatus", "query_status", new { folderId = Folder, workspaceId = Workspace, reconciliationId = Reconciliation })
                with { EntityId = Reconciliation },
                "get-reconciliation-status", "eventually_consistent", "reconciliationId", Reconciliation),
            (Query("GetRepositoryBinding", "read_metadata", new { folderId = Folder, repositoryBindingId = Binding }) with { EntityId = Binding },
                "get-repository-binding", "eventually_consistent", "repositoryBindingId", Binding),
            (Query("GetTaskStatus", "query_status", indexing), "get-task-status", "eventually_consistent", "taskId", TaskId),
            (Query("GetWorkspaceCleanupStatus", "read_workspace_cleanup_status", taskWorkspace),
                "get-workspace-cleanup-status", "read_your_writes", "correlationId", Correlation),
            (Query("GetWorkspaceLock", "read_workspace_lock", workspace), "get-workspace-lock", "read_your_writes", "lockState", "locked"),
            (Query("GetWorkspaceRetryEligibility", "read_workspace_status", taskWorkspace),
                "get-workspace-retry-eligibility", "eventually_consistent", "taskId", TaskId),
            (Query("GetWorkspaceStatus", "read_workspace_status", workspace) with { EntityId = Workspace },
                "get-workspace-status", "read_your_writes", "workspaceId", Workspace),
            (Query("ListFolderAclEntries", "manage_folder_access", folder), "list-folder-acl-entries", "eventually_consistent", "items", null),
            (Query("SearchFolderIndexedFiles", "read_context_search", search), "search-folder-indexed-files", "eventually_consistent", "items", null),
            (Query("ValidateProviderReadiness", "create_folder", readiness, actor) with { EntityId = ProviderBinding },
                "validate-provider-readiness", "snapshot_per_task", "providerBindingRef", ProviderBinding),
        ];
        foreach (var item in cases)
        {
            QueryResult result = await SuccessAsync(fixture, item.Query, token);
            result.ProjectionType.ShouldBe(item.Projection);
            result.Metadata.ShouldNotBeNull().Provenance.ShouldBe(QueryResponseProvenance.ProjectionBacked);
            result.Metadata.IsStale.ShouldBe(false);
            JsonElement payload = result.GetPayload();
            JsonElement freshness = payload.GetProperty("freshness");
            AssertFreshness(freshness, item.Freshness);
            result.Metadata.ServedAt.ShouldBe(freshness.GetProperty("observedAt").GetDateTimeOffset());
            JsonElement field = payload.GetProperty(item.Field);
            if (item.Value is not null)
            {
                field.GetString().ShouldBe(item.Value);
            }
            else
            {
                field.GetArrayLength().ShouldBeGreaterThan(0);
            }

            string json = payload.GetRawText();
            json.ShouldNotContain(Credential);
            json.ShouldNotContain("credentialReferenceId");
            json.ShouldNotContain("foreign-private-file");
            json.ShouldNotContain("private raw query");
        }

        var commitEvidence = await SuccessAsync(fixture, cases[1].Query with { EntityId = Workspace }, token);
        commitEvidence.GetPayload().GetProperty("changedPathMetadataDigest").GetString().ShouldBe("digest_path_metadata");
        var workspaceStatus = await SuccessAsync(fixture, cases[13].Query, token);
        workspaceStatus.Metadata.ShouldNotBeNull().ServedAt.ShouldBe(fixture.SourceObservedAt);
        JsonElement outcome = workspaceStatus.GetPayload().GetProperty("providerOutcome");
        AssertFreshness(outcome.GetProperty("freshness"), "read_your_writes");
        outcome.TryGetProperty("changedPathMetadataDigest", out _).ShouldBeFalse();
        outcome.TryGetProperty("commitReferenceClassification", out _).ShouldBeFalse();
        outcome.TryGetProperty("reconciliationReference", out _).ShouldBeFalse();

        JsonElement workspaceLock = (await SuccessAsync(fixture, cases[11].Query, token)).GetPayload();
        workspaceLock.GetProperty("workspaceReference").GetProperty("classification").GetString().ShouldBe("operator_sanitized");
        AssertFreshness(workspaceLock.GetProperty("retryEligibility").GetProperty("freshness"), "read_your_writes");
        JsonElement retry = (await SuccessAsync(fixture, cases[12].Query with { CorrelationId = "request-correlation" }, token)).GetPayload();
        retry.GetProperty("correlationId").GetString().ShouldBe(Correlation);
        JsonElement branchPolicy = (await SuccessAsync(fixture, cases[0].Query with { EntityId = Folder }, token)).GetPayload();
        branchPolicy.TryGetProperty("protectedRefPatterns", out _).ShouldBeFalse();

        var historicalTask = await SuccessAsync(fixture, Query("GetTaskStatus", "query_status",
            new { folderId = Folder, taskId = HistoricalTaskId }) with
        { EntityId = HistoricalTaskId }, token);
        historicalTask.GetPayload().GetProperty("taskId").GetString().ShouldBe(HistoricalTaskId);

        string tenantBindingActor = ProviderBindingActorId.Create(Tenant);
        foreach (QueryEnvelope providerRead in new[]
        {
            Query("GetProviderBinding", "tenant-context-and-provider-binding-read", new { providerBindingRef = Tenant }, tenantBindingActor),
            Query("ValidateProviderReadiness", "create_folder", new { providerBindingRef = Tenant, requestedCapability = "repository_creation" }, tenantBindingActor),
        })
        {
            (await SuccessAsync(fixture, providerRead, token)).GetPayload().GetProperty("providerBindingRef").GetString().ShouldBe(Tenant);
        }

        var unscoped = await SuccessAsync(fixture, Query("GetEffectivePermissions", "read_metadata", folder), token);
        unscoped.GetPayload().GetProperty("permissions").EnumerateArray().Select(level => level.GetString()).ShouldBe(["read", "administer"]);
        var mismatchedAction = await SuccessAsync(fixture, cases[2].Query with
        {
            CallerAuthority = new("authenticated-caller", [], ["read_metadata", "archive_folder"]),
        }, token);
        mismatchedAction.GetPayload().GetProperty("permissions").EnumerateArray().Select(level => level.GetString()).ShouldBe(["read"]);
        var matchingAction = await SuccessAsync(fixture, cases[2].Query with
        {
            CallerAuthority = new("authenticated-caller", [], ["read_metadata", "manage_folder_access"]),
        }, token);
        matchingAction.GetPayload().GetProperty("permissions").EnumerateArray().Select(level => level.GetString()).ShouldBe(["read", "administer"]);
        matchingAction.GetPayload().TryGetProperty("taskId", out _).ShouldBeFalse();

        QueryEnvelope lifecycle = cases[4].Query;
        QueryEnvelope searchQuery = cases[15].Query;
        QueryEnvelope providerQuery = cases[5].Query;
        int searchCalls = fixture.SearchCalls;
        int providerCalls = fixture.ProviderCalls;
        fixture.Store.Reads.Clear();
        string denied = await DenialAsync(fixture, lifecycle with { CallerAuthority = null }, token, sign: false);
        (await DenialAsync(fixture, lifecycle with { CallerAuthority = null }, token, sign: false, withIdempotency: true)).ShouldBe(denied);
        foreach (QueryEnvelope delegated in new[] { lifecycle, searchQuery, providerQuery })
        {
            (await DenialAsync(fixture, delegated with { IsDelegated = true, DelegationId = OtherUser }, token)).ShouldBe(denied);
        }
        (await DenialAsync(fixture, providerQuery with { DelegationId = OtherUser }, token)).ShouldBe(denied);
        (await DenialAsync(fixture, cases[16].Query with
        {
            CallerAuthority = new("authenticated-caller", [], ["provider_readiness_read"]),
        }, token)).ShouldBe(denied);
        fixture.Store.Reads.ShouldBeEmpty();
        foreach (QueryEnvelope input in new[] { lifecycle, cases[2].Query, searchQuery })
        {
            (await DenialAsync(fixture, input with { AggregateId = OtherFolder }, token)).ShouldBe(denied);
        }
        fixture.Store.Reads.ShouldBeEmpty();
        foreach (QueryEnvelope input in new[]
        {
            lifecycle with { UserId = "forged-user", OriginalActorId = "forged-user" },
            searchQuery,
            providerQuery,
            lifecycle,
        })
        {
            QueryEnvelope foreign = input with { TenantId = "other-tenant" };
            // EventStore rejects a mismatched signed tenant at the callback boundary before Folders runs.
            using HttpResponseMessage response = await fixture.PostAsync(input, token, signedEnvelope: foreign);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, input.QueryType);
            (await response.Content.ReadAsByteArrayAsync(token)).Length.ShouldBe(0);
        }
        fixture.Store.Reads.ShouldBeEmpty();
        (await DenialAsync(fixture, lifecycle with { UserId = RevokedUser, OriginalActorId = RevokedUser }, token)).ShouldBe(denied);
        (await DenialAsync(fixture, lifecycle with { CallerAuthority = new("authenticated-caller", [], ["write_only"]) }, token)).ShouldBe(denied);
        (await DenialAsync(fixture, Query("GetFolderLifecycleStatus", "read_metadata", new { folderId = "opaque_MissingFolder" }, "opaque_MissingFolder"), token)).ShouldBe(denied);
        fixture.Store.Reads.ShouldAllBe(key => key.StartsWith("projection:folders:tenant-access:", StringComparison.Ordinal)
            || key.StartsWith("projection:folders:folder-permissions:", StringComparison.Ordinal)
            || key.StartsWith("projection:folders:organization-permissions:", StringComparison.Ordinal));
        fixture.SearchCalls.ShouldBe(searchCalls);
        fixture.ProviderCalls.ShouldBe(providerCalls);

        foreach (QueryEnvelope invalid in new[]
        {
            lifecycle with { Payload = """{"folderId":null}"""u8.ToArray() },
            lifecycle with { Payload = JsonSerializer.SerializeToUtf8Bytes(new { folderId = Folder, idempotencyKey = Correlation }) },
            lifecycle with { Payload = JsonSerializer.SerializeToUtf8Bytes(new { folderId = Folder, unsupported = true }) },
            lifecycle with { Payload = JsonSerializer.SerializeToUtf8Bytes(new { folderId = Folder, freshness = "read_your_writes" }) },
            lifecycle with { Paging = new() },
            lifecycle with { EntityId = OtherFolder },
            cases[2].Query with { EntityId = ForeignTaskId },
            cases[13].Query with { EntityId = "opaque_ForeignWorkspace00" },
            providerQuery with { EntityId = "opaque_UnrelatedProvider" },
            Query("GetTaskStatus", "query_status", folder),
            Query("GetTaskStatus", "query_status", new { folderId = Folder, taskId = "short" }),
            providerQuery with { AggregateId = Tenant },
            providerQuery with { AggregateId = ProviderBinding },
            providerQuery with { AggregateId = ProviderBindingActorId.Create("opaque_OtherProvider") },
            cases[16].Query with { AggregateId = Tenant },
            cases[16].Query with { Payload = JsonSerializer.SerializeToUtf8Bytes(new { providerBindingRef = ProviderBinding, requestedCapability = 0 }) },
        })
        {
            fixture.Store.Reads.Clear();
            await FailureAsync(fixture, invalid, HttpStatusCode.BadRequest, QueryAdapterFailureReason.InvalidEnvelope, token);
            fixture.Store.Reads.ShouldBeEmpty();
        }
        await FailureAsync(fixture, lifecycle, HttpStatusCode.BadRequest, QueryAdapterFailureReason.InvalidEnvelope, token, withIdempotency: true);
        fixture.Store.Reads.ShouldBeEmpty();

        const string wrong = "opaque_UnrelatedEvidence";
        object wrongOperation = new { folderId = Folder, workspaceId = Workspace, operationId = wrong };
        foreach (QueryEnvelope input in new[]
        {
            Query("GetCommitEvidence", "query_status", wrongOperation),
            Query("GetProviderOutcome", "query_status", wrongOperation),
            Query("GetReconciliationStatus", "query_status", new { folderId = Folder, workspaceId = Workspace, reconciliationId = wrong }),
            Query("GetRepositoryBinding", "read_metadata", new { folderId = Folder, repositoryBindingId = wrong }),
        })
        {
            (await DenialAsync(fixture, input with { EntityId = wrong }, token)).ShouldBe(denied);
        }

        (await DenialAsync(fixture, Query("GetFolderIndexingStatus", "read_context_search",
            new { folderId = Folder, taskId = "opaque_ForeignTask00" }), token)).ShouldBe(denied);
        (await DenialAsync(fixture, Query("GetWorkspaceCleanupStatus", "read_workspace_cleanup_status",
            new { folderId = Folder, workspaceId = "opaque_ForeignWorkspace00", taskId = TaskId }), token)).ShouldBe(denied);
        (await SuccessAsync(fixture, Query("GetTaskStatus", "query_status",
            new { folderId = OtherFolder, taskId = ForeignTaskId }, OtherFolder), token)).GetPayload()
            .GetProperty("taskId").GetString().ShouldBe(ForeignTaskId);
        (await DenialAsync(fixture, Query("GetTaskStatus", "query_status",
            new { folderId = Folder, taskId = ForeignTaskId }), token)).ShouldBe(denied);

        (await SuccessAsync(fixture, Query("GetFolderIndexingStatus", "read_context_search", folder, user: OtherUser), token))
            .GetPayload().GetProperty("items").GetArrayLength().ShouldBeGreaterThan(0);
        fixture.Store.Reads.Clear();
        (await DenialAsync(fixture, Query("GetFolderIndexingStatus", "read_context_search", indexing, user: OtherUser), token)).ShouldBe(denied);
        fixture.Store.Reads.ShouldNotContain(key => key.Contains(":semantic-indexing:", StringComparison.Ordinal));
        (await DenialAsync(fixture, Query("SearchFolderIndexedFiles", "read_context_search", new
        {
            folderId = Folder,
            workspaceId = "opaque_ForeignWorkspace00",
            queryFamily = "semantic_reference_pending",
            queryText = "needle",
        }), token)).ShouldBe(denied);

        string missingBinding = "opaque_MissingProvider";
        int evidenceCount = fixture.ReadinessEvidenceCount;
        (await DenialAsync(fixture, Query("ValidateProviderReadiness", "create_folder",
            new { providerBindingRef = missingBinding, requestedCapability = "repository_creation" },
            ProviderBindingActorId.Create(missingBinding)), token)).ShouldBe(denied);
        fixture.ReadinessEvidenceCount.ShouldBe(evidenceCount);
        fixture.ProviderCalls.ShouldBe(providerCalls);
        fixture.SearchCalls.ShouldBe(searchCalls);

        QueryEnvelope aclPage = Query("ListFolderAclEntries", "manage_folder_access", new { folderId = Folder, limit = 1 });
        QueryResult aclFirst = await SuccessAsync(fixture, aclPage, token);
        var paging = aclFirst.Metadata.ShouldNotBeNull().Paging.ShouldNotBeNull();
        paging.PageSize.ShouldBe(1);
        paging.HasMore.ShouldBe(true);
        string cursor = paging.NextCursor.ShouldNotBeNull();
        QueryResult aclNext = await SuccessAsync(fixture,
            aclPage with { Paging = new(PageSize: 1, Cursor: cursor) }, token);
        aclNext.Metadata.ShouldNotBeNull().Paging.ShouldNotBeNull().NextCursor.ShouldNotBe(cursor);
        QueryResult aclMatch = await SuccessAsync(fixture, Query("ListFolderAclEntries", "manage_folder_access",
            new { folderId = Folder, cursor, limit = 1 }, paging: new(PageSize: 1, Cursor: cursor)), token);
        aclMatch.GetPayload().GetProperty("items").GetRawText().ShouldBe(aclNext.GetPayload().GetProperty("items").GetRawText());
        await FailureAsync(fixture, aclPage with { Paging = new(Cursor: "opaque_TamperedAclCursor") },
            HttpStatusCode.BadRequest, QueryAdapterFailureReason.InvalidCursor, token);

        QueryResult searchPage = await SuccessAsync(fixture, searchQuery with { Paging = new(PageSize: 1) }, token);
        searchPage.GetPayload().GetProperty("items")[0].GetProperty("fileVersionReference").GetString().ShouldBe(fixture.FileVersion);
        var searchPaging = searchPage.Metadata.ShouldNotBeNull().Paging.ShouldNotBeNull();
        searchPaging.PageSize.ShouldBe(1);
        searchPaging.NextCursor.ShouldBeNull();
        searchPaging.HasMore.ShouldBe(false);
        fixture.SetSearchTail(foreign: false, visible: false);
        QueryResult singleMatch = await SuccessAsync(fixture, searchQuery with { Paging = new(PageSize: 1) }, token);
        searchPage.GetPayload().GetProperty("limits").GetRawText().ShouldBe(singleMatch.GetPayload().GetProperty("limits").GetRawText());
        searchPage.Metadata.Paging.ShouldBe(singleMatch.Metadata.ShouldNotBeNull().Paging);

        fixture.SetSearchTail(foreign: true, visible: true);
        QueryResult visibleSearchPage = await SuccessAsync(fixture, searchQuery with { Paging = new(PageSize: 1) }, token);
        searchPaging = visibleSearchPage.Metadata.ShouldNotBeNull().Paging.ShouldNotBeNull();
        searchPaging.NextCursor.ShouldNotBeNull();
        searchPaging.HasMore.ShouldBe(true);
        QueryResult searchNext = await SuccessAsync(fixture, searchQuery with { Paging = new(PageSize: 1, Cursor: searchPaging.NextCursor) }, token);
        searchNext.GetPayload().GetProperty("items")[0].GetProperty("fileVersionReference").GetString().ShouldBe(fixture.NextFileVersion);
        searchNext.Metadata.ShouldNotBeNull().Paging.ShouldNotBeNull().HasMore.ShouldBe(false);
        QueryEnvelope typedSearchPage = Query("SearchFolderIndexedFiles", "read_context_search", new
        {
            folderId = Folder,
            workspaceId = Workspace,
            taskId = TaskId,
            queryFamily = "semantic_reference_pending",
            queryText = "private raw query",
            limit = 1,
            cursor = searchPaging.NextCursor,
        });
        QueryResult equalSearchPage = await SuccessAsync(fixture, typedSearchPage with
        {
            Paging = new(PageSize: 1, Cursor: searchPaging.NextCursor),
        }, token);
        equalSearchPage.GetPayload().GetProperty("items").GetRawText()
            .ShouldBe(searchNext.GetPayload().GetProperty("items").GetRawText());

        fixture.SearchContinuationStatus = FolderSearchSourceStatus.Timeout;
        await FailureAsync(fixture, searchQuery with { Paging = new(PageSize: 1) }, HttpStatusCode.OK,
            QueryAdapterFailureReason.ReadModelUnavailable, token);
        fixture.SearchContinuationStatus = FolderSearchSourceStatus.Unavailable;
        await FailureAsync(fixture, searchQuery with { Paging = new(PageSize: 1) }, HttpStatusCode.OK,
            QueryAdapterFailureReason.ReadModelUnavailable, token);
        fixture.SearchContinuationStatus = FolderSearchSourceStatus.Available;

        foreach ((QueryEnvelope input, string reason) in new (QueryEnvelope, string)[]
        {
            (aclPage with { Paging = new(PageSize: 2) }, QueryAdapterFailureReason.InvalidEnvelope),
            (aclPage with { Paging = new(Offset: 0) }, QueryAdapterFailureReason.InvalidEnvelope),
            (aclPage with { Paging = new(PageSize: 0) }, QueryAdapterFailureReason.InvalidEnvelope),
            (cases[14].Query with { Paging = new(PageSize: 1001) }, QueryAdapterFailureReason.InvalidEnvelope),
            (Query("ListFolderAclEntries", "manage_folder_access", new { folderId = Folder, filter = "subject=user" }), QueryAdapterFailureReason.InvalidEnvelope),
            (Query("ListFolderAclEntries", "manage_folder_access", new { folderId = Folder, cursor }, paging: new(Cursor: "conflict")), QueryAdapterFailureReason.InvalidCursor),
            (searchQuery with { Paging = new(Offset: 0) }, QueryAdapterFailureReason.InvalidEnvelope),
            (searchQuery with { Paging = new(PageSize: 501) }, QueryAdapterFailureReason.InvalidEnvelope),
            (searchQuery with { Paging = new(Cursor: "tampered") }, QueryAdapterFailureReason.InvalidCursor),
            (typedSearchPage with { Paging = new(PageSize: 2) }, QueryAdapterFailureReason.InvalidEnvelope),
            (typedSearchPage with { Paging = new(Cursor: "memories-search:3") }, QueryAdapterFailureReason.InvalidCursor),
        })
        {
            fixture.Store.Reads.Clear();
            await FailureAsync(fixture, input, HttpStatusCode.BadRequest, reason, token);
            fixture.Store.Reads.ShouldBeEmpty();
        }

        string unavailable = QueryAdapterFailureReason.ReadModelUnavailable;
        fixture.Source.Heads[(Tenant, actor)]++;
        await FailureAsync(fixture, providerQuery, HttpStatusCode.OK, unavailable, token);
        fixture.Source.Heads[(Tenant, actor)]--;
        fixture.Source.Heads[(Tenant, Folder)]++;
        await FailureAsync(fixture, cases[0].Query, HttpStatusCode.OK, unavailable, token);
        fixture.Source.Heads[(Tenant, Folder)]--;
        await fixture.SetTenantFreshnessAsync(stale: true, token);
        await FailureAsync(fixture, lifecycle, HttpStatusCode.OK, unavailable, token);
        await fixture.SetTenantFreshnessAsync(stale: false, token);
        fixture.Store.UnavailableKey = EventStoreProviderReadinessBindingReadModel.Key(Tenant, actor);
        await FailureAsync(fixture, providerQuery, HttpStatusCode.OK, unavailable, token);
        fixture.Store.UnavailableKey = "tenant-access";
        await FailureAsync(fixture, lifecycle, HttpStatusCode.OK, unavailable, token);
    }

    /// <summary>Closes the callback before provider egress if retained binding scope cannot be used.</summary>
    [Theory]
    [InlineData("profile-drift", HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable)]
    [InlineData("tenant-mismatch", HttpStatusCode.NotFound, "safe-denial")]
    [InlineData("reference-mismatch", HttpStatusCode.NotFound, "safe-denial")]
    public async Task SignedProviderReadinessRejectsUnusableBinding(string scenario, HttpStatusCode status, string reason)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, bindingReader: new McpCliGatewayQueryBindingReader(scenario));
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        int evidenceCount = fixture.ReadinessEvidenceCount;

        await FailureAsync(fixture, ReadinessQuery(), status, reason, token);

        fixture.ProviderCalls.ShouldBe(0);
        fixture.ReadinessEvidenceCount.ShouldBe(evidenceCount);
    }

    /// <summary>Preserves the historical Gateway reason vocabulary for a blocked provider destination.</summary>
    [Fact]
    public async Task SignedProviderReadinessDoesNotExposeTheV2DestinationReason()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token,
            bindingReader: new McpCliGatewayQueryBindingReader("prohibited-endpoint"));
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        QueryResult result = await SuccessAsync(fixture, ReadinessQuery(), token);
        using JsonDocument response = JsonDocument.Parse(result.PayloadBytes.ShouldNotBeNull());
        response.RootElement.GetProperty("safeReasonCode").GetString().ShouldBe("provider_validation_failed");
        response.RootElement.GetRawText().ShouldNotContain("endpoint_destination_prohibited", Case.Sensitive);
        fixture.ProviderCalls.ShouldBe(0);
    }

    /// <summary>Maps each transient provider outcome to the retryable callback sentinel.</summary>
    [Theory]
    [InlineData(ProviderFailureCategory.ProviderUnavailable)]
    [InlineData(ProviderFailureCategory.ProviderTransientFailure)]
    [InlineData(ProviderFailureCategory.ProviderRateLimited)]
    public async Task SignedProviderReadinessReturnsRetryableSentinel(ProviderFailureCategory category)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, providerFailure: category);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        await FailureAsync(fixture, ReadinessQuery(), HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable, token);

        fixture.ProviderCalls.ShouldBe(1);
    }

    /// <summary>Preserves the invalid-input callback classification of a search response over budget.</summary>
    [Fact]
    public async Task SignedSearchReturnsInvalidEnvelopeForAnOversizedResponse()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, oversizedBridge: new());
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        QueryEnvelope query = Query("SearchFolderIndexedFiles", "read_context_search", new
        {
            folderId = Folder,
            workspaceId = Workspace,
            queryFamily = "semantic_reference_pending",
            queryText = "needle",
        });

        await FailureAsync(fixture, query, HttpStatusCode.BadRequest, QueryAdapterFailureReason.InvalidEnvelope, token);
    }

    /// <summary>Uses the typed indexing status in both signed queries and preserves the independent status reason.</summary>
    [Fact]
    public async Task SignedIndexingQueriesUseCanonicalStatusForRetainedBridgeRows()
    {
        const string retainedStatusCode = "legacy_indexing_status";
        const string reasonCode = "memories_accepted";
        const string storeName = EventStoreSemanticIndexingBridgeStore.StateStoreName;
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        string key = SemanticIndexingBridgeKeys.FileVersion(Tenant, Folder, fixture.FileVersion);
        var entry = (await fixture.Store.GetAsync<SemanticIndexingBridgeEntry>(storeName, key, token)).Value.ShouldNotBeNull();
        await fixture.Store.SaveAsync(storeName, key, entry with { StatusCode = retainedStatusCode }, token);
        var seeded = await fixture.Store.GetAsync<SemanticIndexingBridgeEntry>(storeName, key, token);
        seeded.ETag.ShouldNotBeNullOrEmpty();

        QueryEnvelope search = Query("SearchFolderIndexedFiles", "read_context_search", new
        {
            folderId = Folder,
            workspaceId = Workspace,
            queryFamily = "semantic_reference_pending",
            queryText = "needle",
        });
        JsonElement result = (await SuccessAsync(fixture, search, token)).GetPayload().GetProperty("items")[0];
        result.GetProperty("fileVersionReference").GetString().ShouldBe(fixture.FileVersion);
        result.GetProperty("indexingStatus").GetString().ShouldBe("indexed");
        result.TryGetProperty("reasonCode", out _).ShouldBeFalse();

        QueryEnvelope status = Query("GetFolderIndexingStatus", "read_context_search", new { folderId = Folder });
        JsonElement statusItem = (await SuccessAsync(fixture, status, token)).GetPayload().GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("fileVersionReference").GetString() == fixture.FileVersion);
        statusItem.GetProperty("indexingStatus").GetString().ShouldBe("indexed");
        statusItem.GetProperty("reasonCode").GetString().ShouldBe(reasonCode);

        var stored = await fixture.Store.GetAsync<SemanticIndexingBridgeEntry>(storeName, key, token);
        stored.ETag.ShouldBe(seeded.ETag);
        var retained = stored.Value.ShouldNotBeNull();
        retained.Status.ShouldBe(SemanticIndexingBridgeStatus.Indexed);
        retained.StatusCode.ShouldBe(retainedStatusCode);
        retained.ReasonCode.ShouldBe(reasonCode);
    }

    /// <summary>Prefers a typed reconciliation status over a retained code that is valid for a different state.</summary>
    [Fact]
    public async Task SignedIndexingStatusUsesTypedReconciliationStatusOverRetainedIndexedCode()
    {
        const string reasonCode = "source_identity_invalid";
        const string storeName = EventStoreSemanticIndexingBridgeStore.StateStoreName;
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        string key = SemanticIndexingBridgeKeys.FileVersion(Tenant, Folder, fixture.FileVersion);
        var entry = (await fixture.Store.GetAsync<SemanticIndexingBridgeEntry>(storeName, key, token)).Value.ShouldNotBeNull();
        await fixture.Store.SaveAsync(storeName, key, entry with
        {
            Status = SemanticIndexingBridgeStatus.ReconciliationRequired,
            StatusCode = "indexed",
            ReasonCode = reasonCode,
        }, token);

        QueryEnvelope query = Query("GetFolderIndexingStatus", "read_context_search", new { folderId = Folder });
        JsonElement statusItem = (await SuccessAsync(fixture, query, token)).GetPayload().GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("fileVersionReference").GetString() == fixture.FileVersion);
        statusItem.GetProperty("indexingStatus").GetString().ShouldBe("reconciliation_required");
        statusItem.GetProperty("reasonCode").GetString().ShouldBe(reasonCode);
    }

    /// <summary>Preserves bounded tombstone-window eviction truncation on GetFolderIndexingStatus even below MaxItems.</summary>
    [Fact]
    public async Task SignedIndexingStatusSurfacesTombstoneEvictionTruncation()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        QueryEnvelope statusQuery = Query("GetFolderIndexingStatus", "read_context_search", new { folderId = Folder });
        JsonElement beforeEviction = (await SuccessAsync(fixture, statusQuery, token)).GetPayload();
        beforeEviction.GetProperty("isTruncated").GetBoolean().ShouldBeFalse();

        EventStoreSemanticIndexingBridgeStore bridge = new(fixture.Store);
        long sequence = 100;
        for (int i = 0; i < EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys + 2; i++)
        {
            string opId = $"opaque_EvictRem{i:D3}";
            WorkspaceFileMutationAccepted remove = new(
                Tenant,
                Tenant,
                Folder,
                Workspace,
                FolderWorkspaceLifecycleEvent.FileMutated,
                opId,
                "remove",
                "metadataOnlyRemoval",
                "tenant_sensitive_document",
                $"digest_evict_{i:D3}",
                null,
                null,
                null,
                null,
                null,
                User,
                Correlation,
                TaskId,
                $"idemp-{opId}",
                $"fp-{opId}",
                fixture.SourceObservedAt);
            await bridge.ApplyFolderEventsAsync([new FolderProjectionEnvelope(Tenant, ++sequence, remove)], token).ConfigureAwait(true);
        }

        JsonElement afterEviction = (await SuccessAsync(fixture, statusQuery, token)).GetPayload();
        afterEviction.GetProperty("isTruncated").GetBoolean().ShouldBeTrue();
        afterEviction.GetProperty("items").GetArrayLength()
            .ShouldBe(2 + EventStoreSemanticIndexingBridgeStore.MaxRetainedTombstoneKeys);
    }

    /// <summary>Checks the inclusive budget and reported byte count against the signed callback's encoded payload.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task SignedSearchUsesTheFinalPayloadByteBudget(int bytesAboveBudget)
    {
        const int byteBudget = 1_048_576;
        const int boundaryCountDigits = 7;
        const string referencePrefix = "opaque_search_result_";
        const string indexedStatus = "indexed";
        CancellationToken token = TestContext.Current.CancellationToken;
        QueryEnvelope query = Query("SearchFolderIndexedFiles", "read_context_search", new
        {
            folderId = Folder,
            workspaceId = Workspace,
            queryFamily = "semantic_reference_pending",
            queryText = "needle",
        });

        var probeFixture = await McpCliGatewayQueryFixture.CreateAsync(token, oversizedBridge: new(referencePrefix, indexedStatus));
        await using var probeLifetime = probeFixture.ConfigureAwait(true);
        QueryResult probe = await SuccessAsync(probeFixture, query, token);
        byte[] probeBytes = probe.PayloadBytes.ShouldNotBeNull();
        JsonElement probePayload = probe.GetPayload();
        probePayload.TryGetProperty("nextCursor", out _).ShouldBeFalse();
        JsonElement reportedBytes = probePayload.GetProperty("limits").GetProperty("actualBytes");
        reportedBytes.GetInt32().ShouldBe(probeBytes.Length);
        probePayload.GetProperty("items")[0].GetProperty("indexingStatus").GetString().ShouldBe(indexedStatus);

        int padding = byteBudget - probeBytes.Length - boundaryCountDigits + reportedBytes.GetRawText().Length;
        string fileVersion = referencePrefix + new string('a', padding + bytesAboveBudget);
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, oversizedBridge: new(fileVersion, indexedStatus));
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        if (bytesAboveBudget > 0)
        {
            await FailureAsync(fixture, query, HttpStatusCode.BadRequest, QueryAdapterFailureReason.InvalidEnvelope, token);
            return;
        }

        QueryResult boundary = await SuccessAsync(fixture, query, token);
        boundary.PayloadBytes.ShouldNotBeNull().Length.ShouldBe(byteBudget);
        boundary.GetPayload().GetProperty("limits").GetProperty("actualBytes").GetInt32().ShouldBe(byteBudget);
    }

    /// <summary>Checks that read failures record their type without logging private exception contents.</summary>
    [Fact]
    public async Task SignedQueryFailuresLogOnlyTheExceptionType()
    {
        const string privateMessage = "private provider evidence must never be logged";
        using McpCliGatewayQueryFailureLoggerProvider logger = new();
        using ILoggerFactory diagnostics = LoggerFactory.Create(logging => logging.AddProvider(logger));
        McpCliGatewayQueryThrowingReadModels reads = new(privateMessage);
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configure: builder =>
        {
            // EventStore filters request diagnostics at the receiver. Capture the eight handlers' original
            // logger arguments in isolation, before that filter could hide a regression.
            _ = builder.Services.AddSingleton(diagnostics.CreateLogger<ContextSearchQueryHandler>())
                .AddSingleton(diagnostics.CreateLogger<FolderIndexingStatusQueryHandler>())
                .AddSingleton(diagnostics.CreateLogger<ListFolderAclEntriesQueryHandler>())
                .AddSingleton(diagnostics.CreateLogger<BranchRefPolicyQueryHandler>())
                .AddSingleton(diagnostics.CreateLogger<WorkspaceCleanupStatusQueryHandler>())
                .AddSingleton(diagnostics.CreateLogger<WorkspaceLockStatusQueryHandler>())
                .AddSingleton(diagnostics.CreateLogger<WorkspaceStatusQueryHandler>())
                .AddSingleton(diagnostics.CreateLogger<GetProviderBindingQueryHandler>());
            _ = builder.Services.AddSingleton<IFolderSearchSource>(reads)
                .AddSingleton<ISemanticIndexingBridgeReadModel>(reads)
                .AddSingleton<IFolderAclReadModel>(reads)
                .AddSingleton<IBranchRefPolicyReadModel>(reads)
                .AddSingleton<IWorkspaceCleanupStatusReadModel>(reads)
                .AddSingleton<IWorkspaceLockStatusReadModel>(reads)
                .AddSingleton<IWorkspaceStatusReadModel>(reads)
                .AddSingleton<IProviderReadinessBindingReader>(reads);
        });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        object folder = new { folderId = Folder };
        object workspace = new { folderId = Folder, workspaceId = Workspace };
        QueryEnvelope[] queries =
        [
            Query("SearchFolderIndexedFiles", "read_context_search", new
            {
                folderId = Folder, workspaceId = Workspace, queryFamily = "semantic_reference_pending", queryText = "needle",
            }),
            Query("GetFolderIndexingStatus", "read_context_search", folder),
            Query("ListFolderAclEntries", "manage_folder_access", folder),
            Query("GetBranchRefPolicy", "read_branch_ref_policy", folder),
            Query("GetWorkspaceCleanupStatus", "read_workspace_cleanup_status", workspace),
            Query("GetWorkspaceLock", "read_workspace_lock", workspace),
            Query("GetWorkspaceStatus", "read_workspace_status", workspace),
            Query("GetProviderBinding", "tenant-context-and-provider-binding-read",
                new { providerBindingRef = ProviderBinding }, ProviderBindingActorId.Create(ProviderBinding)),
        ];
        foreach (QueryEnvelope query in queries)
        {
            logger.Entries.Clear();
            int calls = reads.Calls;
            await FailureAsync(fixture, query, HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable, token);
            reads.Calls.ShouldBe(calls + 1, query.QueryType);
            var entry = logger.Entries.ShouldHaveSingleItem(query.QueryType);
            entry.Type.ShouldBe(typeof(InvalidOperationException).FullName);
            entry.Exception.ShouldBeNull();
            entry.Message.ShouldContain(nameof(InvalidOperationException));
            entry.Message.ShouldNotContain(privateMessage);
        }
    }

    /// <summary>Checks that search hydration and continuation probe exceptions log only their exception type.</summary>
    [Theory]
    [InlineData("hydration")]
    [InlineData("continuation-source")]
    [InlineData("continuation-hydration")]
    public async Task SignedSearchHydrationAndContinuationFailuresLogOnlyTheExceptionType(string scenario)
    {
        const string privateMessage = "private search failure details must never be logged";
        using McpCliGatewayQueryFailureLoggerProvider logger = new();
        using ILoggerFactory diagnostics = LoggerFactory.Create(logging => logging.AddProvider(logger));
        string? failingFileVersion = null;
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configure: builder =>
        {
            _ = builder.Services.AddSingleton(diagnostics.CreateLogger<ContextSearchQueryHandler>());
            if (scenario is "hydration" or "continuation-hydration")
            {
                _ = builder.Services.AddSingleton<ISemanticIndexingBridgeReadModel>(services =>
                    new McpCliGatewayQueryBridgeDecorator(
                        services.GetRequiredService<EventStoreSemanticIndexingBridgeStore>(),
                        fileVersionId => fileVersionId == failingFileVersion
                            ? new InvalidOperationException(privateMessage)
                            : null));
            }
        });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        fixture.SetSearchTail(foreign: false, visible: true);
        if (scenario == "hydration")
        {
            failingFileVersion = fixture.FileVersion;
        }
        else if (scenario == "continuation-hydration")
        {
            failingFileVersion = fixture.NextFileVersion;
        }
        else
        {
            fixture.SearchContinuationException = new InvalidOperationException(privateMessage);
        }

        QueryEnvelope query = Query("SearchFolderIndexedFiles", "read_context_search", new
        {
            folderId = Folder,
            workspaceId = Workspace,
            taskId = TaskId,
            queryFamily = "semantic_reference_pending",
            queryText = "needle",
        }) with
        {
            Paging = new(PageSize: 1),
        };

        await FailureAsync(fixture, query, HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable, token);
        var entry = logger.Entries.ShouldHaveSingleItem(scenario);
        entry.Type.ShouldBe(typeof(InvalidOperationException).FullName);
        entry.Exception.ShouldBeNull();
        entry.Message.ShouldContain(nameof(InvalidOperationException));
        entry.Message.ShouldNotContain(privateMessage);
    }

    /// <summary>Fails closed before search or bridge reads when the operational checkpoint lags head.</summary>
    [Fact]
    public async Task SignedScopeQueriesFailClosedBeforeDownstreamAccessWhenCheckpointLags()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        fixture.Source.Heads[(Tenant, Folder)]++;
        int searchCalls = fixture.SearchCalls;
        fixture.Store.Reads.Clear();

        QueryEnvelope search = Query("SearchFolderIndexedFiles", "read_context_search", new
        {
            folderId = Folder,
            workspaceId = Workspace,
            taskId = TaskId,
            queryFamily = "semantic_reference_pending",
            queryText = "needle",
        });
        await FailureAsync(fixture, search, HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable, token);
        fixture.SearchCalls.ShouldBe(searchCalls);
        fixture.Store.Reads.ShouldNotContain(key => key.Contains(":semantic-indexing:", StringComparison.Ordinal));

        fixture.Store.Reads.Clear();
        QueryEnvelope indexing = Query("GetFolderIndexingStatus", "read_context_search", new
        {
            folderId = Folder,
            taskId = TaskId,
        });
        await FailureAsync(fixture, indexing, HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable, token);
        fixture.SearchCalls.ShouldBe(searchCalls);
        fixture.Store.Reads.ShouldNotContain(key => key.Contains(":semantic-indexing:", StringComparison.Ordinal));
    }

    /// <summary>Rejects a branch-ref policy checkpoint observed past the five-minute clock-skew tolerance.</summary>
    [Fact]
    public async Task SignedBranchPolicyRejectsFutureCheckpointPastClockTolerance()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configureBranchPolicy: policy => policy with
        {
            OccurredAt = policy.OccurredAt + TimeSpan.FromMinutes(6),
        });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        await FailureAsync(fixture,
            Query("GetBranchRefPolicy", "read_branch_ref_policy", new { folderId = Folder }),
            HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable, token);
    }

    /// <summary>Emits only the four closed freshness fields on nested workspace snapshots even when ReasonCode is set.</summary>
    [Fact]
    public async Task SignedWorkspaceQueriesProjectClosedNestedFreshnessWithoutReasonCode()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configure: builder =>
        {
            _ = builder.Services.AddSingleton<McpCliGatewayQueryWorkspaceReadModelDecorator>(services =>
                new McpCliGatewayQueryWorkspaceReadModelDecorator(
                    services.GetRequiredService<EventStoreOperationalStatusReadModel>(),
                    transformLock: snapshot => snapshot with
                    {
                        Freshness = snapshot.Freshness with { ReasonCode = "projection_current" },
                    },
                    transformStatus: snapshot => snapshot with
                    {
                        Freshness = snapshot.Freshness with { ReasonCode = "projection_current" },
                        ProviderOutcome = snapshot.ProviderOutcome with
                        {
                            Freshness = snapshot.ProviderOutcome.Freshness with { ReasonCode = "projection_current" },
                        },
                    }));
            _ = builder.Services.AddSingleton<IWorkspaceLockStatusReadModel>(services =>
                services.GetRequiredService<McpCliGatewayQueryWorkspaceReadModelDecorator>());
            _ = builder.Services.AddSingleton<IWorkspaceStatusReadModel>(services =>
                services.GetRequiredService<McpCliGatewayQueryWorkspaceReadModelDecorator>());
        });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        object workspace = new { folderId = Folder, workspaceId = Workspace };

        JsonElement lockBody = (await SuccessAsync(fixture,
            Query("GetWorkspaceLock", "read_workspace_lock", workspace), token)).GetPayload();
        AssertFreshness(lockBody.GetProperty("freshness"), "read_your_writes");
        lockBody.GetProperty("freshness").TryGetProperty("reasonCode", out _).ShouldBeFalse();
        JsonElement retryFreshness = lockBody.GetProperty("retryEligibility").GetProperty("freshness");
        AssertFreshness(retryFreshness, "read_your_writes");
        retryFreshness.TryGetProperty("reasonCode", out _).ShouldBeFalse();

        JsonElement statusBody = (await SuccessAsync(fixture,
            Query("GetWorkspaceStatus", "read_workspace_status", workspace) with { EntityId = Workspace }, token)).GetPayload();
        AssertFreshness(statusBody.GetProperty("freshness"), "read_your_writes");
        statusBody.GetProperty("freshness").TryGetProperty("reasonCode", out _).ShouldBeFalse();
        JsonElement outcomeFreshness = statusBody.GetProperty("providerOutcome").GetProperty("freshness");
        AssertFreshness(outcomeFreshness, "read_your_writes");
        outcomeFreshness.TryGetProperty("reasonCode", out _).ShouldBeFalse();
    }

    /// <summary>Sanitizes secret-shaped correlation identifiers so redaction preserves required workspace correlation fields.</summary>
    [Theory]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzdWJqZWN0In0.exampleSignature", false)]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzdWJqZWN0In0.exampleSignature", true)]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz1234567890", false)]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz1234567890", true)]
    public async Task SignedWorkspaceQueriesSanitizeSecretShapedCorrelationId(string secretCorrelation, bool fromSnapshot)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configure: builder =>
        {
            _ = builder.Services.AddSingleton<IWorkspaceLockStatusReadModel>(services =>
                new McpCliGatewayQueryWorkspaceReadModelDecorator(
                    services.GetRequiredService<EventStoreOperationalStatusReadModel>(),
                    transformLock: snapshot => snapshot with
                    {
                        CorrelationId = fromSnapshot ? secretCorrelation : null,
                    }));
        });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        string requestCorrelation = fromSnapshot ? Correlation : secretCorrelation;

        JsonElement retryBody = (await SuccessAsync(fixture,
            Query("GetWorkspaceRetryEligibility", "read_workspace_status",
                new { folderId = Folder, workspaceId = Workspace, taskId = TaskId }) with
            {
                CorrelationId = requestCorrelation,
            }, token)).GetPayload();
        retryBody.GetProperty("correlationId").GetString().ShouldStartWith("correlation_");
        retryBody.GetRawText().ShouldNotContain(secretCorrelation);

        JsonElement lockBody = (await SuccessAsync(fixture,
            Query("GetWorkspaceLock", "read_workspace_lock",
                new { folderId = Folder, workspaceId = Workspace }) with
            {
                CorrelationId = requestCorrelation,
            }, token)).GetPayload();
        lockBody.GetProperty("retryEligibility").GetProperty("correlationId").GetString().ShouldStartWith("correlation_");
        lockBody.GetRawText().ShouldNotContain(secretCorrelation);

        if (!fromSnapshot)
        {
            JsonElement cleanupBody = (await SuccessAsync(fixture,
                Query("GetWorkspaceCleanupStatus", "read_workspace_cleanup_status",
                    new { folderId = Folder, workspaceId = Workspace, taskId = TaskId }) with
                {
                    CorrelationId = secretCorrelation,
                }, token)).GetPayload();
            cleanupBody.GetProperty("correlationId").GetString().ShouldStartWith("correlation_");
            cleanupBody.GetRawText().ShouldNotContain(secretCorrelation);
        }
    }

    private static QueryEnvelope ReadinessQuery()
        => Query("ValidateProviderReadiness", "create_folder", new
        {
            providerBindingRef = ProviderBinding,
            requestedCapability = "repository_creation",
        }, ProviderBindingActorId.Create(ProviderBinding)) with
        { EntityId = ProviderBinding };

    /// <summary>Returns the committed policy and its optional protected patterns within the projection's skew allowance.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SignedBranchPolicyAcceptsFutureCheckpointWithinClockTolerance(bool hasProtectedPatterns)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        TimeSpan clockSkew = TimeSpan.FromMinutes(2);
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configureBranchPolicy: policy => policy with
        {
            OccurredAt = policy.OccurredAt + clockSkew,
            ProtectedRefPatterns = hasProtectedPatterns ? ["branch_ref_main", "branch_ref_release", "branch_ref_main"] : [],
        });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        DateTimeOffset observedAt = fixture.SourceObservedAt + clockSkew;
        observedAt.ShouldBeGreaterThan(DateTimeOffset.UtcNow);

        QueryResult result = await SuccessAsync(fixture,
            Query("GetBranchRefPolicy", "read_branch_ref_policy", new { folderId = Folder }), token);

        JsonElement body = result.GetPayload();
        body.GetProperty("policyRef").GetString().ShouldBe("branch_policy_gateway");
        body.GetProperty("defaultRef").GetString().ShouldBe("branch_ref_main");
        body.GetProperty("allowedRefPatterns").EnumerateArray().Select(pattern => pattern.GetString())
            .ShouldBe(["branch_ref_feature", "branch_ref_release"]);
        result.Metadata.ShouldNotBeNull().ServedAt.ShouldBe(observedAt);
        body.GetProperty("freshness").GetProperty("observedAt").GetDateTimeOffset().ShouldBe(observedAt);
        body.TryGetProperty("protectedRefPatterns", out JsonElement patterns).ShouldBe(hasProtectedPatterns);
        if (hasProtectedPatterns)
        {
            patterns.EnumerateArray().Select(pattern => pattern.GetString())
                .ShouldBe(["branch_ref_main", "branch_ref_release", "branch_ref_main"]);
        }
    }

    /// <summary>Enforces the v2 item limit independently for both retained branch-ref pattern lists.</summary>
    [Theory]
    [InlineData(true, 16, true)]
    [InlineData(true, 17, false)]
    [InlineData(false, 16, true)]
    [InlineData(false, 17, false)]
    public async Task SignedBranchPolicyEnforcesPatternListLimit(bool useAllowedPatterns, int count, bool available)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string[] patterns = Enumerable.Range(1, count)
            .Select(index => "branch_ref_limit_" + index.ToString(CultureInfo.InvariantCulture)).ToArray();
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configureBranchPolicy: policy => useAllowedPatterns
            ? policy with { AllowedRefPatterns = patterns }
            : policy with { ProtectedRefPatterns = patterns });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        QueryEnvelope query = Query("GetBranchRefPolicy", "read_branch_ref_policy", new { folderId = Folder });

        if (!available)
        {
            await FailureAsync(fixture, query, HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable, token);
            return;
        }

        QueryResult result = await SuccessAsync(fixture, query, token);
        string property = useAllowedPatterns ? "allowedRefPatterns" : "protectedRefPatterns";
        result.GetPayload().GetProperty(property).EnumerateArray().Select(pattern => pattern.GetString()).ShouldBe(patterns);
    }

    /// <summary>Returns only a safe failure when v2 validation or redaction would remove a retained ref.</summary>
    [Theory]
    [InlineData("refs/heads/legacy-private-main", null, null)]
    [InlineData(null, "refs/heads/legacy-private/*", null)]
    [InlineData(null, null, "refs/heads/legacy-private-release")]
    [InlineData(SyntheticCredentialShapeBranchRef, null, null)]
    [InlineData(null, SyntheticCredentialShapeBranchRef, null)]
    [InlineData(null, null, SyntheticCredentialShapeBranchRef)]
    public async Task SignedBranchPolicyRejectsUnrepresentableRefs(string? defaultRef, string? allowedRef, string? protectedRef)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configureBranchPolicy: policy => policy with
        {
            DefaultRef = defaultRef ?? policy.DefaultRef,
            AllowedRefPatterns = allowedRef is null ? policy.AllowedRefPatterns : [.. policy.AllowedRefPatterns, allowedRef],
            ProtectedRefPatterns = protectedRef is null ? ["branch_ref_main"] : ["branch_ref_main", protectedRef],
        });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        using HttpResponseMessage response = await fixture.PostAsync(
            Query("GetBranchRefPolicy", "read_branch_ref_policy", new { folderId = Folder }), token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string body = await response.Content.ReadAsStringAsync(token);
        JsonSerializer.Deserialize<QueryResult>(body, JsonSerializerOptions.Web).ShouldBe(
            QueryResult.Failure(QueryAdapterFailureReason.ReadModelUnavailable));
        body.ShouldNotContain(defaultRef ?? allowedRef ?? protectedRef.ShouldNotBeNull());
        body.ShouldNotContain("branch_policy_gateway");
        body.ShouldNotContain(Binding);
    }

    /// <summary>Fails closed when required branch policy identifiers match secret patterns that redaction would strip.</summary>
    [Theory]
    [InlineData(true, "ghp_", "abcdefghijklmnopqrstuvwxyz1234567890")]
    [InlineData(false, "glpat-", "AbCdEfGh0123456789xy")]
    public async Task SignedBranchPolicyRejectsSecretShapedRequiredIdentifiers(
        bool secretRepositoryBindingId,
        string secretPrefix,
        string secretSuffix)
    {
        string secretValue = string.Concat(secretPrefix, secretSuffix);
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configureBranchPolicy: policy => secretRepositoryBindingId
            ? policy with { RepositoryBindingId = secretValue }
            : policy with { PolicyRef = secretValue });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        using HttpResponseMessage response = await fixture.PostAsync(
            Query("GetBranchRefPolicy", "read_branch_ref_policy", new { folderId = Folder }), token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string body = await response.Content.ReadAsStringAsync(token);
        JsonSerializer.Deserialize<QueryResult>(body, JsonSerializerOptions.Web).ShouldBe(
            QueryResult.Failure(QueryAdapterFailureReason.ReadModelUnavailable));
        body.ShouldNotContain(secretValue);
        body.ShouldNotContain("branch_policy_gateway");
        body.ShouldNotContain(Binding);
    }

    /// <summary>Projects a stable public watermark for each source cut without restamping workspace evidence.</summary>
    [Fact]
    public async Task SignedOperationalFreshnessProjectsOpaqueWatermarkWithoutChangingNativeVersion()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        string folderSequence = fixture.Source.Heads[(Tenant, Folder)].ToString(CultureInfo.InvariantCulture);
        string workspaceSequence = fixture.WorkspaceProjectionSequence.ToString(CultureInfo.InvariantCulture);
        object folder = new { folderId = Folder };
        object workspace = new { folderId = Folder, workspaceId = Workspace };

        QueryEnvelope branch = Query("GetBranchRefPolicy", "read_branch_ref_policy", folder);
        string folderWatermark = ReadOpaqueWatermark(await SuccessAsync(fixture, branch, token), folderSequence);
        ReadOpaqueWatermark(await SuccessAsync(fixture, branch with { CorrelationId = "same-projection-new-request" }, token), folderSequence)
            .ShouldBe(folderWatermark);
        ReadOpaqueWatermark(await SuccessAsync(fixture, Query("GetFolderLifecycleStatus", "read_metadata", folder), token), folderSequence)
            .ShouldBe(folderWatermark);

        // ACL events advance the folder stream without changing the retained workspace evidence.
        QueryResult workspaceLock = await SuccessAsync(fixture, Query("GetWorkspaceLock", "read_workspace_lock", workspace), token);
        string workspaceWatermark = ReadOpaqueWatermark(workspaceLock, workspaceSequence);
        workspaceWatermark.ShouldNotBe(folderWatermark);
        workspaceLock.GetPayload().GetProperty("retryEligibility").GetProperty("freshness")
            .GetProperty("projectionWatermark").GetString().ShouldBe(workspaceWatermark);

        QueryResult workspaceStatus = await SuccessAsync(fixture, Query("GetWorkspaceStatus", "read_workspace_status", workspace), token);
        ReadOpaqueWatermark(workspaceStatus, workspaceSequence).ShouldBe(workspaceWatermark);
        workspaceStatus.GetPayload().GetProperty("providerOutcome").GetProperty("freshness")
            .GetProperty("projectionWatermark").GetString().ShouldBe(workspaceWatermark);
    }

    /// <summary>Projects a stable tenant watermark across provider bindings and keeps the native proof version.</summary>
    [Fact]
    public async Task SignedProviderBindingProjectsTenantAccessWatermarkWithoutChangingNativeVersion()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        QueryEnvelope query = ProviderBindingQuery(ProviderBinding);
        string watermark = ReadOpaqueWatermark(await SuccessAsync(fixture, query, token), Tenant + ":1");
        ReadOpaqueWatermark(await SuccessAsync(fixture, query with { CorrelationId = "same-tenant-projection-new-request" }, token), Tenant + ":1")
            .ShouldBe(watermark);
        ReadOpaqueWatermark(await SuccessAsync(fixture, ProviderBindingQuery(Tenant), token), Tenant + ":1")
            .ShouldBe(watermark);
        ReadOpaqueWatermark(await SuccessAsync(fixture, ReadinessQuery(), token), Tenant + ":1")
            .ShouldBe(watermark);

        await fixture.AdvanceTenantAccessAsync(token);
        string advancedWatermark = ReadOpaqueWatermark(await SuccessAsync(fixture, query, token), Tenant + ":2");
        advancedWatermark.ShouldNotBe(watermark);
        ReadOpaqueWatermark(await SuccessAsync(fixture, ReadinessQuery(), token), Tenant + ":2")
            .ShouldBe(advancedWatermark);
    }

    /// <summary>Omits unusable retained tenant watermark evidence from the signed provider response.</summary>
    [Theory]
    [InlineData(Tenant + ":0001")]
    [InlineData(Tenant + ":0")]
    [InlineData("tenant-other:1")]
    [InlineData("Tenant_A:1")]
    [InlineData("legacy")]
    public async Task SignedProviderBindingOmitsUnusableRetainedTenantAccessWatermark(string nativeWatermark)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        await fixture.SetTenantFreshnessAsync(stale: false, token, nativeWatermark);

        foreach (QueryEnvelope query in new[] { ProviderBindingQuery(ProviderBinding), ReadinessQuery() })
        {
            QueryResult result = await SuccessAsync(fixture, query, token);
            result.Metadata.ShouldNotBeNull().ProjectionVersion.ShouldBeNull();
            result.GetPayload().GetProperty("freshness").TryGetProperty("projectionWatermark", out _).ShouldBeFalse();
        }
    }

    /// <summary>Omits unrecognized non-opaque watermarks from both the payload and response metadata.</summary>
    [Theory]
    [InlineData("legacy")]
    [InlineData("0")]
    [InlineData("0001")]
    [InlineData("Tenant_A:1")]
    [InlineData("foo/bar:1")]
    public void SuccessOmitsUnrecognizedNonOpaqueWatermarks(string nativeWatermark)
    {
        PreauthorizedRequestContext.Begin(new(Tenant, User, Folder, null, null, "read_metadata", "read_metadata", null)
        {
            UsesGatewayQueryContract = true,
        });
        try
        {
            QueryResult result = GatewayQueryExecutionSupport.Success(new { folderId = Folder }, "get-folder-lifecycle-status",
                "eventually_consistent", new("eventually_consistent", DateTimeOffset.UnixEpoch, nativeWatermark, false, null));
            result.Success.ShouldBeTrue();
            result.Metadata.ShouldNotBeNull().ProjectionVersion.ShouldBeNull();
            result.GetPayload().GetProperty("freshness").TryGetProperty("projectionWatermark", out _).ShouldBeFalse();
        }
        finally
        {
            PreauthorizedRequestContext.End();
        }
    }

    /// <summary>Distinguishes native projection positions and scopes and rejects mismatched tenant watermarks.</summary>
    [Fact]
    public void PublicWatermarkDistinguishesNativePositionAndScope()
    {
        string watermark = Project(Tenant, Folder, "2");
        Project(Tenant, Folder, "3").ShouldNotBe(watermark);
        Project(Tenant, OtherFolder, "2").ShouldNotBe(watermark);
        Project("tenant-other", Folder, "2").ShouldNotBe(watermark);
        string tenantWatermark = Project(Tenant, Folder, Tenant + ":2");
        tenantWatermark.ShouldNotBe(watermark);
        Project("tenant-other", Folder, "tenant-other:2").ShouldNotBe(tenantWatermark);
        Should.Throw<InvalidOperationException>(() => Project("tenant-other", Folder, Tenant + ":2"));
        Project("authorization", Folder, "authorization:1").ShouldNotBe(tenantWatermark);

        static string Project(string tenantId, string folderId, string sequence)
        {
            PreauthorizedRequestContext.Begin(new(tenantId, User, folderId, null, null, "read_metadata", "read_metadata", null)
            {
                UsesGatewayQueryContract = true,
            });
            try
            {
                QueryResult result = GatewayQueryExecutionSupport.Success(new { folderId }, "get-folder-lifecycle-status",
                    "eventually_consistent", new("eventually_consistent", DateTimeOffset.UnixEpoch, sequence, false, null));
                return ReadOpaqueWatermark(result, sequence);
            }
            finally
            {
                PreauthorizedRequestContext.End();
            }
        }
    }

    private static QueryEnvelope ProviderBindingQuery(string binding)
        => Query("GetProviderBinding", "tenant-context-and-provider-binding-read", new { providerBindingRef = binding },
            ProviderBindingActorId.Create(binding));

    private static string ReadOpaqueWatermark(QueryResult result, string nativeVersion)
    {
        result.Metadata.ShouldNotBeNull().ProjectionVersion.ShouldBe(nativeVersion);
        string projected = result.GetPayload().GetProperty("freshness").GetProperty("projectionWatermark").GetString().ShouldNotBeNull();
        projected.ShouldMatch("^[A-Za-z0-9][A-Za-z0-9_-]{15,127}$");
        projected.ShouldNotBe(nativeVersion);
        return projected;
    }

    /// <summary>Verifies clock tolerance across sibling queries that read the same durable checkpoint.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(6, false)]
    public async Task SignedOperationalQueriesUseTheSharedCheckpointClockTolerance(int futureMinutes, bool available)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        TimeSpan clockSkew = TimeSpan.FromMinutes(futureMinutes);
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token, configureBranchPolicy: policy => policy with
        {
            OccurredAt = policy.OccurredAt + clockSkew,
        });
        await using var fixtureLifetime = fixture.ConfigureAwait(true);
        object workspace = new { folderId = Folder, workspaceId = Workspace };
        QueryEnvelope[] queries =
        [
            Query("GetFolderLifecycleStatus", "read_metadata", new { folderId = Folder }),
            Query("GetWorkspaceLock", "read_workspace_lock", workspace),
            Query("GetWorkspaceStatus", "read_workspace_status", workspace) with { EntityId = Workspace },
            Query("GetWorkspaceCleanupStatus", "read_workspace_cleanup_status", new { folderId = Folder, workspaceId = Workspace, taskId = TaskId }),
        ];
        foreach (QueryEnvelope query in queries)
        {
            if (available)
            {
                QueryResult result = await SuccessAsync(fixture, query, token);
                result.GetPayload().GetProperty("freshness").GetProperty("observedAt").GetDateTimeOffset()
                    .ShouldBe(fixture.SourceObservedAt + clockSkew);
            }
            else
            {
                await FailureAsync(fixture, query, HttpStatusCode.OK, QueryAdapterFailureReason.ReadModelUnavailable, token);
            }
        }
    }

    /// <summary>Uses the safe correlation produced by readiness validation even when the signed input looks like a credential.</summary>
    [Fact]
    public async Task SignedProviderReadinessUsesSanitizedCorrelation()
    {
        const string jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzdWJqZWN0In0.exampleSignature";
        CancellationToken token = TestContext.Current.CancellationToken;
        var fixture = await McpCliGatewayQueryFixture.CreateAsync(token);
        await using var fixtureLifetime = fixture.ConfigureAwait(true);

        QueryResult result = await SuccessAsync(fixture, ReadinessQuery() with { CorrelationId = jwt }, token);

        JsonElement body = result.GetPayload();
        body.GetProperty("correlationId").GetString().ShouldStartWith("correlation_");
        body.GetRawText().ShouldNotContain(jwt);
    }

    private static void AssertFreshness(JsonElement freshness, string consistency)
    {
        freshness.GetProperty("readConsistency").GetString().ShouldBe(consistency);
        freshness.GetProperty("observedAt").GetDateTimeOffset().ShouldNotBe(default);
        freshness.GetProperty("stale").GetBoolean().ShouldBeFalse();
        string[] fields = ["readConsistency", "observedAt", "projectionWatermark", "stale"];
        freshness.EnumerateObject().Select(property => property.Name).ShouldAllBe(name => fields.Contains(name));
    }

    /// <summary>Checks nested metadata scrubbing independently of each domain DTO's allowlist.</summary>
    [Theory]
    [InlineData(false, "Bearer credential-sentinel")]
    [InlineData(true, "Bearer credential-sentinel")]
    [InlineData(false, "authorization:1")]
    public void ResponseRedactionRemovesProtectedFieldsAtAnyDepth(bool enforceByteBudget, string nativeWatermark)
    {
        QueryResult result = GatewayQueryExecutionSupport.Success(new
        {
            limits = new { actualBytes = 0 },
            items = new[]
            {
                new
                {
                    inlineContent = new string('a', 2048), contentBytes = "fixture-bytes", streamDescriptor = new { id = "fixture-stream" },
                    rawPath = "fixture-path", credentialRef = "fixture-credential", secret = "fixture-secret", fileVersionRef = "safe-opaque-handle",
                    fingerprint = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzdWJqZWN0In0.exampleSignature",
                    metadata = new[]
                    {
                        "ghp_abcdefghijklmnopqrstuvwxyz1234567890",
                        string.Concat("glpat-", "AbCdEfGh0123456789xy"),
                        "-----BEGIN OPENSSH PRIVATE KEY-----",
                        "-----BEGIN PGP PRIVATE KEY BLOCK-----",
                        "Authorization: Bearer credential-sentinel",
                        "Proxy-Authorization: Basic credential-sentinel",
                        "Bearer credential-sentinel",
                        "Bearer a",
                        "Bearer credential-sentinel\n",
                        "note\nBasic dXNlcjpwYXNz\r\n",
                        "Bearer v1:opaque:token",
                        "Bearer opaque%2Ftoken",
                        "Basic eA==",
                        "https://user:pass@example.test/resource",
                        "(https://user:pass@example.test)",
                        "[https://example.test/resource?token=credential-sentinel].",
                        "See https://example.test/resource?sig=credential-sentinel,",
                        "`https://example.test/resource?api_key=credential-sentinel`",
                        "https://example.test/resource?view=summary&access_token=credential-sentinel",
                        "https://example.test/app#/route?private_token=credential-sentinel",
                        "https://example.test/resource?view=summary;job_token=credential-sentinel",
                        "https://example.test/app#/route;session_token=credential-sentinel",
                        "https://example.test/resource?auth_token=credential-sentinel",
                        "https://storage.example.test/object?AWSAccessKeyId=AKIAEXAMPLE&Expires=123456",
                        "https://storage.googleapis.com/my-bucket/document?X-Goog-Signature=abc",
                        "https://storage.googleapis.com/my-bucket/document?X-Goog-Credential=abc",
                        "https://example.test/resource?access%5F%74oken=credential-sentinel",
                        "https://example.test/resource#view=summary&refresh_token=credential-sentinel",
                        "https://example.test/repository?view=summary",
                        "(https://example.test/repository?view=summary)",
                        "https://example.test/repository?view=access_token#token-renewal",
                        "Basic authentication required",
                        "-----BEGIN PGP PUBLIC KEY BLOCK-----",
                        "repository_credential_rotation_pending",
                        "refs/heads/token-renewal",
                    },
                }
            },
        }, "search-folder-indexed-files", "eventually_consistent",
            new FolderLifecycleFreshness("eventually_consistent", DateTimeOffset.UtcNow, nativeWatermark, false, null),
            maximumPayloadBytes: enforceByteBudget ? 1024 : null);
        result.Success.ShouldBeTrue();
        result.Metadata.ShouldNotBeNull().ProjectionVersion.ShouldBeNull();
        result.GetPayload().GetProperty("freshness").TryGetProperty("projectionWatermark", out _).ShouldBeFalse();
        if (enforceByteBudget)
        {
            result.GetPayload().GetProperty("limits").GetProperty("actualBytes").GetInt32()
                .ShouldBe(result.PayloadBytes.ShouldNotBeNull().Length);
        }

        JsonElement item = result.GetPayload().GetProperty("items")[0];
        item.EnumerateObject().Select(p => p.Name).ShouldBe(["fileVersionRef", "metadata"]);
        item.GetProperty("metadata").EnumerateArray().Select(value => value.GetString()).ShouldBe(
            ["https://example.test/repository?view=summary", "(https://example.test/repository?view=summary)",
                "https://example.test/repository?view=access_token#token-renewal",
                "Basic authentication required", "-----BEGIN PGP PUBLIC KEY BLOCK-----",
                "repository_credential_rotation_pending", "refs/heads/token-renewal"]);
    }

    private static async Task<QueryResult> SuccessAsync(McpCliGatewayQueryFixture fixture, QueryEnvelope input, CancellationToken token)
    {
        using HttpResponseMessage response = await fixture.PostAsync(input, token).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, input.QueryType);
        QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(token).ConfigureAwait(true)).ShouldNotBeNull();
        result.Success.ShouldBeTrue(input.QueryType + " | " + result.ErrorMessage);
        return result;
    }

    private static async Task<string> DenialAsync(McpCliGatewayQueryFixture fixture, QueryEnvelope input, CancellationToken token,
        bool sign = true, bool withIdempotency = false)
    {
        using HttpResponseMessage response = await fixture.PostAsync(input, token, signQuery: sign, withIdempotency: withIdempotency).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound, input.QueryType);
        (await response.Content.ReadFromJsonAsync<QueryResult>(token).ConfigureAwait(true)).ShouldBe(QueryResult.Failure("safe-denial"));
        return await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
    }

    private static async Task FailureAsync(McpCliGatewayQueryFixture fixture, QueryEnvelope input, HttpStatusCode status,
        string reason, CancellationToken token, bool withIdempotency = false)
    {
        using HttpResponseMessage response = await fixture.PostAsync(input, token, withIdempotency: withIdempotency).ConfigureAwait(true);
        response.StatusCode.ShouldBe(status, input.QueryType);
        (await response.Content.ReadFromJsonAsync<QueryResult>(token).ConfigureAwait(true)).ShouldBe(QueryResult.Failure(reason));
    }
}

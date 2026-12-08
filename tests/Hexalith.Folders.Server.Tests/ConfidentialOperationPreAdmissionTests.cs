using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Dapr.Client;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Tests.Projections;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService.Content;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Queries.ProviderReadiness;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Testing;
using Hexalith.Folders.Testing.Authentication;
using Hexalith.Folders.Testing.Providers;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class ConfidentialOperationPreAdmissionTests
{
    private const string SentinelRepoRef = "confidential_repo_sentinel_9981";
    private const string SentinelBranchRef = "branch_ref_confidential_sentinel_9982";
    private const string SentinelCommitBranchRef = "branchref_confidential_sentinel_9982";
    private const string SentinelPath = "secrets/confidential_path_sentinel_9983.txt";
    private const string SentinelContent = "confidential_file_body_sentinel_9984";
    private const string SentinelCommitSummary = "confidential_commit_sentinel_9985";
    private const string V2FolderId = "folder_000000001";
    private const string V2WorkspaceId = "workspace_000000001";

    public static TheoryData<string, bool> ProviderBackedMutationRoutes()
        => new()
        {
            { "create_repository_backed_folder", false },
            { "bind_repository", false },
            { "configure_branch_ref_policy", false },
            { "prepare_workspace", false },
            { "add_workspace_file", false },
            { "change_workspace_file", false },
            { "remove_workspace_file", false },
            { "commit_workspace", false },
            { "native_add_workspace_file", true },
            { "native_task_lease", true },
            { "native_operation_evidence", true },
        };

    [Theory]
    [MemberData(nameof(ProviderBackedMutationRoutes))]
    public async Task GlobalConfidentialProtectionModeRejectsAllProviderBackedRoutesBeforeAdmission(
        string routeName,
        bool isNative)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        RecordingContentStoreSpy contentStore = new();
        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "confidential_cleartext_required";
            },
            configureServices: services =>
            {
                services.RemoveAll<IAuthoritativeContentStore>();
                services.AddSingleton<IAuthoritativeContentStore>(contentStore);
            },
            seedAuthorityForTenants: ["tenant-a"],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpRequestMessage request = CreateRequest(routeName);
            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);

            await AssertConfidentialNotDurableProblemAsync(response, isNative, token).ConfigureAwait(true);

            gateway.Requests.ShouldBeEmpty();
            contentStore.UploadCalls.ShouldBe(0);
            RecordingDaprClient dapr = (RecordingDaprClient)app.Services.GetRequiredService<DaprClient>();
            dapr.TrySaveByteOperations.ShouldBeEmpty();
            dapr.SaveByteStateCallCount.ShouldBe(0);
            dapr.ExecuteStateTransactionCallCount.ShouldBe(0);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [MemberData(nameof(ProviderBackedMutationRoutes))]
    public async Task PerTenantConfidentialFieldListRejectsAllProviderBackedRoutesBeforeAdmission(
        string routeName,
        bool isNative)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        RecordingContentStoreSpy contentStore = new();
        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "non_confidential";
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:2"] = ConfidentialOperationalFieldCatalog.FilePath;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:3"] = ConfidentialOperationalFieldCatalog.CommitMessage;
            },
            configureServices: services =>
            {
                services.RemoveAll<IAuthoritativeContentStore>();
                services.AddSingleton<IAuthoritativeContentStore>(contentStore);
            },
            seedAuthorityForTenants: ["tenant-a"],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpRequestMessage request = CreateRequest(routeName);
            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);

            await AssertConfidentialNotDurableProblemAsync(response, isNative, token).ConfigureAwait(true);

            gateway.Requests.ShouldBeEmpty();
            contentStore.UploadCalls.ShouldBe(0);
            RecordingDaprClient dapr = (RecordingDaprClient)app.Services.GetRequiredService<DaprClient>();
            dapr.TrySaveByteOperations.ShouldBeEmpty();
            dapr.SaveByteStateCallCount.ShouldBe(0);
            dapr.ExecuteStateTransactionCallCount.ShouldBe(0);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static readonly string TestTenantKeyBase64 =
        Convert.ToBase64String(Enumerable.Range(1, 32).Select(static i => (byte)i).ToArray());

    private static void ConfigureTenantTestKey(IDictionary<string, string?> config, string tenantId = "tenant-a")
    {
        config[$"Folders:Confidentiality:Tenants:{tenantId}:ActiveKeyAliasId"] = "k1";
        config[$"Folders:Confidentiality:Tenants:{tenantId}:ActiveKeyBase64"] = TestTenantKeyBase64;
    }

    [Fact]
    public async Task ProvenOpaqueHandleRestartableCommandPassesPreAdmissionGateAndReachesGateway()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding("tenant-a", "provider-binding-a", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        ProviderConfidentialCapabilityCatalog verifiedCatalog = new(
        [
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None),
        ]);

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef;
                ConfigureTenantTestKey(config);
            },
            configureServices: services =>
            {
                services.RemoveAll<IConfidentialOperationCapabilityClassifier>();
                services.AddSingleton<IConfidentialOperationCapabilityClassifier>(verifiedCatalog);
                services.RemoveAll<IProviderReadinessBindingReader>();
                services.AddSingleton<IProviderReadinessBindingReader>(bindings);
            },
            seedAuthorityForTenants: ["tenant-a"],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpRequestMessage request = CreateRequest("bind_repository");
            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            gateway.Requests.ShouldHaveSingleItem().CommandType.ShouldBe(FoldersServerModule.BindRepositoryCommandType);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ProvenOpaqueHandleRestartablePassesAddFileUnderGlobalConfidentialProtectionModeAndPreservesPathPolicyOrder()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        InMemoryFolderRepository folderRepository = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding("tenant-a", "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        bindings.Save(CreateProviderBinding("tenant-a", "binding-forgejo", ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily));
        SeedBoundFolder(folderRepository, "tenant-a", "folder-github", "binding-github");
        SeedBoundFolder(folderRepository, "tenant-a", "folder-forgejo", "binding-forgejo");

        ProviderConfidentialCapabilityCatalog verifiedCatalog = new(
        [
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.FileMutationSupport,
                ConfidentialOperationalFieldCatalog.FilePath,
                ConfidentialOperationLocalPersistenceCheck.None),
        ]);

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "confidential_cleartext_required";
                config["Folders:WorkspaceFilePolicy:Restricted:0"] = "restricted/**";
                ConfigureTenantTestKey(config);
            },
            configureServices: services =>
            {
                services.RemoveAll<IFolderRepository>();
                services.AddSingleton<IFolderRepository>(folderRepository);
                services.RemoveAll<IConfidentialOperationCapabilityClassifier>();
                services.AddSingleton<IConfidentialOperationCapabilityClassifier>(verifiedCatalog);
                services.RemoveAll<IProviderReadinessBindingReader>();
                services.AddSingleton<IProviderReadinessBindingReader>(bindings);
            },
            seedAuthorityForTenants: ["tenant-a"],
            seedFolderIds: ["folder-github", "folder-forgejo"],
            useProductionPathEvidence: true,
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();

            // 1. Restricted path is still denied by OQ2 path classification (404 resource_unavailable) before confidential refusal.
            using (HttpRequestMessage restricted = CreateAddFileRequest("folder-forgejo", "restricted/secret.txt"))
            using (HttpResponseMessage restrictedResponse = await client.SendAsync(restricted, token).ConfigureAwait(true))
            {
                restrictedResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
                string restrictedPayload = await restrictedResponse.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                restrictedPayload.ShouldContain("resource_unavailable");
                restrictedPayload.ShouldNotContain("confidential_operation_not_durable");
            }

            // 2. Forgejo-bound folder remains cleartext-required and rejects with 422 before admission.
            using (HttpRequestMessage forgejoAdd = CreateAddFileRequest("folder-forgejo", SentinelPath))
            using (HttpResponseMessage forgejoResponse = await client.SendAsync(forgejoAdd, token).ConfigureAwait(true))
            {
                await AssertConfidentialNotDurableProblemAsync(forgejoResponse, isNative: false, token).ConfigureAwait(true);
            }

            gateway.Requests.ShouldBeEmpty();

            // 3. GitHub-bound folder with proven OpaqueHandleRestartable passes AddFile under global confidential_cleartext_required.
            using (HttpRequestMessage githubAdd = CreateAddFileRequest("folder-github", "docs/opaque-allowed.md"))
            using (HttpResponseMessage githubResponse = await client.SendAsync(githubAdd, token).ConfigureAwait(true))
            {
                githubResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            }

            gateway.Requests.ShouldHaveSingleItem().CommandType.ShouldBe(FoldersServerModule.MutateFilesCommandType);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MixedProviderTenantResolvesActualBindingAndFailsClosedOnForgejoOrUnresolvedBinding()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        InMemoryFolderRepository folderRepository = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding("tenant-a", "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        bindings.Save(CreateProviderBinding("tenant-a", "binding-forgejo", ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily));
        SeedBoundFolder(folderRepository, "tenant-a", "folder-github", "binding-github");
        SeedBoundFolder(folderRepository, "tenant-a", "folder-forgejo", "binding-forgejo");
        SeedBoundFolder(folderRepository, "tenant-a", "folder-missing", "binding-missing");

        ProviderConfidentialCapabilityCatalog verifiedCatalog = new(
        [
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.BranchRefInspection,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None),
        ]);

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                // Even with DefaultProviderFamily = "github", forgejo and unresolved bindings must fail closed.
                config["Folders:Confidentiality:DefaultProviderFamily"] = ProviderConfidentialCapabilityCatalog.GitHubProviderFamily;
                config["Folders:Confidentiality:Tenants:tenant-a:ProviderFamily"] = ProviderConfidentialCapabilityCatalog.GitHubProviderFamily;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef;
                ConfigureTenantTestKey(config);
            },
            configureServices: services =>
            {
                services.RemoveAll<IFolderRepository>();
                services.AddSingleton<IFolderRepository>(folderRepository);
                services.RemoveAll<IConfidentialOperationCapabilityClassifier>();
                services.AddSingleton<IConfidentialOperationCapabilityClassifier>(verifiedCatalog);
                services.RemoveAll<IProviderReadinessBindingReader>();
                services.AddSingleton<IProviderReadinessBindingReader>(bindings);
            },
            seedAuthorityForTenants: ["tenant-a"],
            seedFolderIds: ["folder-github", "folder-forgejo", "folder-missing"],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();

            // 1. Direct binding ref: github admits, forgejo rejects, unresolved fails closed.
            using (HttpResponseMessage githubBind = await client.SendAsync(CreateBindRepositoryRequest("folder-github", "binding-github"), token).ConfigureAwait(true))
            {
                githubBind.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            }

            gateway.Requests.Count.ShouldBe(1);

            using (HttpResponseMessage forgejoBind = await client.SendAsync(CreateBindRepositoryRequest("folder-forgejo", "binding-forgejo"), token).ConfigureAwait(true))
            {
                await AssertConfidentialNotDurableProblemAsync(forgejoBind, isNative: false, token).ConfigureAwait(true);
            }

            using (HttpResponseMessage missingBind = await client.SendAsync(CreateBindRepositoryRequest("folder-missing", "binding-missing"), token).ConfigureAwait(true))
            {
                await AssertConfidentialNotDurableProblemAsync(missingBind, isNative: false, token).ConfigureAwait(true);
            }

            gateway.Requests.Count.ShouldBe(1);

            // 2. Folder-scoped mutation: resolves folder's ProviderBindingRef -> github admits, forgejo and unresolved reject.
            using (HttpResponseMessage githubBranch = await client.SendAsync(CreateBranchRefPolicyRequest("folder-github"), token).ConfigureAwait(true))
            {
                githubBranch.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            }

            gateway.Requests.Count.ShouldBe(2);

            using (HttpResponseMessage forgejoBranch = await client.SendAsync(CreateBranchRefPolicyRequest("folder-forgejo"), token).ConfigureAwait(true))
            {
                await AssertConfidentialNotDurableProblemAsync(forgejoBranch, isNative: false, token).ConfigureAwait(true);
            }

            using (HttpResponseMessage missingBranch = await client.SendAsync(CreateBranchRefPolicyRequest("folder-missing"), token).ConfigureAwait(true))
            {
                await AssertConfidentialNotDurableProblemAsync(missingBranch, isNative: false, token).ConfigureAwait(true);
            }

            gateway.Requests.Count.ShouldBe(2);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task InProcessRestToProcessPipelineEnforcesPreAdmissionAndPersistsOnlyAdmittedMutations()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderRepository folderRepository = new();
        InMemoryProviderReadinessBindingReadModel bindings = new();
        bindings.Save(CreateProviderBinding("tenant-a", "binding-github", ProviderConfidentialCapabilityCatalog.GitHubProviderFamily));
        bindings.Save(CreateProviderBinding("tenant-a", "binding-forgejo", ProviderConfidentialCapabilityCatalog.ForgejoProviderFamily));

        ProviderConfidentialCapabilityCatalog verifiedCatalog = new(
        [
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                ConfidentialOperationLocalPersistenceCheck.None),
            ConfidentialOperationCapabilityDescriptor.OpaqueHandleRestartable(
                ProviderConfidentialCapabilityCatalog.GitHubProviderFamily,
                ProviderOperationCatalog.RepositoryBinding,
                ConfidentialOperationalFieldCatalog.BranchRef,
                ConfidentialOperationLocalPersistenceCheck.None),
        ]);

        InProcessProcessForwardingGatewayClient inProcessGateway = new();
        WebApplication app = await BuildTestAppAsync(
            inProcessGateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef;
                ConfigureTenantTestKey(config);
            },
            configureServices: services =>
            {
                services.RemoveAll<IFolderRepository>();
                services.AddSingleton<IFolderRepository>(folderRepository);
                services.RemoveAll<IConfidentialOperationCapabilityClassifier>();
                services.AddSingleton<IConfidentialOperationCapabilityClassifier>(verifiedCatalog);
                services.RemoveAll<IProviderReadinessBindingReader>();
                services.AddSingleton<IProviderReadinessBindingReader>(bindings);
                services.RemoveAll<IRepositoryBindingReadinessValidator>();
                services.AddSingleton<IRepositoryBindingReadinessValidator, BindingMatchingReadinessValidator>();
                services.RemoveAll<IProviderCapabilityResolver>();
                services.AddSingleton<IProviderCapabilityResolver>(new RecordingProviderCapabilityResolver(FakeGitProvider.GitHubLike()));
            },
            seedAuthorityForTenants: ["tenant-a"],
            seedFolderIds: ["folder-a", FolderStreamName.ReservedOrganizationPermissionScope],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            inProcessGateway.Attach(client);

            // 1. Admitted non-provider CreateFolder drives REST -> gateway -> POST /process -> FolderDomainProcessor -> InMemoryFolderRepository.
            using (HttpResponseMessage createResponse = await client.SendAsync(CreateRequest("create_folder"), token).ConfigureAwait(true))
            {
                createResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            }

            inProcessGateway.ProcessCalls.ShouldBe(1);
            string createdFolderId = inProcessGateway.SubmittedAggregateIds[0];
            FolderState createdState = folderRepository.Load(folderRepository.CreateStreamName("tenant-a", createdFolderId));
            createdState.IsCreated.ShouldBeTrue();
            createdState.ProviderBindingRef.ShouldBeNull();
            long eventsAfterCreate = folderRepository.EventsAppended;
            eventsAfterCreate.ShouldBeGreaterThan(0);

            // Seed folder ACL for the newly created folder so BindRepository authorizes through /process.
            SeedFolderAcl(app.Services, "tenant-a", createdFolderId);

            // 2. Rejected cleartext-required BindRepository (forgejo) fails before gateway/process with zero state-store writes.
            using (HttpResponseMessage rejectedBind = await client.SendAsync(CreateBindRepositoryRequest(createdFolderId, "binding-forgejo"), token).ConfigureAwait(true))
            {
                await AssertConfidentialNotDurableProblemAsync(rejectedBind, isNative: false, token).ConfigureAwait(true);
            }

            inProcessGateway.ProcessCalls.ShouldBe(1);
            folderRepository.EventsAppended.ShouldBe(eventsAfterCreate);
            folderRepository.Load(folderRepository.CreateStreamName("tenant-a", createdFolderId)).ProviderBindingRef.ShouldBeNull();

            // 3. Admitted proven OpaqueHandleRestartable BindRepository (github) drives real /process and persists FolderState end-state.
            using (HttpResponseMessage admittedBind = await client.SendAsync(CreateBindRepositoryRequest(createdFolderId, "binding-github"), token).ConfigureAwait(true))
            {
                admittedBind.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            }

            inProcessGateway.ProcessCalls.ShouldBe(2);
            folderRepository.EventsAppended.ShouldBeGreaterThan(eventsAfterCreate);
            FolderState boundState = folderRepository.Load(folderRepository.CreateStreamName("tenant-a", createdFolderId));
            boundState.ProviderBindingRef.ShouldBe("binding-github");
            boundState.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.Bound);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData("BindRepository", "POST", $"/api/v2/folders/{V2FolderId}/repository-bindings", "bind_repository")]
    [InlineData("ConfigureBranchRefPolicy", "PUT", $"/api/v2/folders/{V2FolderId}/branch-ref-policy", "configure_branch_ref_policy")]
    [InlineData("PrepareWorkspace", "POST", $"/api/v2/folders/{V2FolderId}/workspaces/{V2WorkspaceId}/preparation", "prepare_workspace")]
    [InlineData("AddFile", "POST", $"/api/v2/folders/{V2FolderId}/workspaces/{V2WorkspaceId}/files/add", "add_workspace_file")]
    [InlineData("CommitWorkspace", "POST", $"/api/v2/folders/{V2FolderId}/workspaces/{V2WorkspaceId}/commits", "commit_workspace")]
    public async Task UnauthorizedCallerReceivesSafeDenialBeforeCapabilityGateExecutesOnV2(
        string expectedOperationId,
        string method,
        string path,
        string bodyRouteName)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        SpyCapabilityClassifier spyClassifier = new();
        Pd10V2ConfidentialRefusalAuditSink auditSink = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "confidential_cleartext_required";
            },
            configureServices: services =>
            {
                services.RemoveAll<IConfidentialOperationCapabilityClassifier>();
                services.AddSingleton<IConfidentialOperationCapabilityClassifier>(spyClassifier);
                services.RemoveAll<IPd10AuthorizationAuditSink>();
                services.AddSingleton<IPd10AuthorizationAuditSink>(auditSink);
            },
            seedAuthorityForTenants: ["tenant-a"],
            seedFolderAclForTenants: [],
            enableV2Seam: true,
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpRequestMessage v1Template = CreateRequest(bodyRouteName);
            string rawBody = await v1Template.Content!.ReadAsStringAsync(token).ConfigureAwait(true);
            string v2Body = rawBody.Replace("\"requestSchemaVersion\":\"v1\"", "\"requestSchemaVersion\":\"v2\"", StringComparison.Ordinal);

            using HttpRequestMessage request = new(new HttpMethod(method), path)
            {
                Content = new StringContent(v2Body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("Idempotency-Key", "idempotency_auth_order_0001");
            request.Headers.Add("X-Correlation-Id", "correlation_auth_order_0001");
            request.Headers.Add("X-Hexalith-Task-Id", "task_auth_order_0001");

            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            string payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            using JsonDocument doc = JsonDocument.Parse(payload);
            doc.RootElement.GetProperty("code").GetString().ShouldBe("resource_unavailable");
            payload.ShouldNotContain("confidential_operation_not_durable");

            // Confirm authorization reached the actual operation's folder ACL check (not operation=unknown) and denied before the gate.
            Pd10AuthorizationAuditRecord decision = auditSink.Records.ShouldHaveSingleItem();
            decision.Operation.ShouldBe(expectedOperationId);
            decision.Result.ShouldBe("deny");

            spyClassifier.EvaluateCalls.ShouldBe(0);
            spyClassifier.ClassifyCalls.ShouldBe(0);
            gateway.Requests.ShouldBeEmpty();
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData("bind_repository")]
    [InlineData("configure_branch_ref_policy")]
    [InlineData("prepare_workspace")]
    [InlineData("add_workspace_file")]
    [InlineData("commit_workspace")]
    public async Task UnauthorizedCallerReceivesSafeDenialBeforeCapabilityGateExecutesOnV1(string routeName)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        SpyCapabilityClassifier spyClassifier = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "confidential_cleartext_required";
            },
            configureServices: services =>
            {
                services.RemoveAll<IConfidentialOperationCapabilityClassifier>();
                services.AddSingleton<IConfidentialOperationCapabilityClassifier>(spyClassifier);
            },
            seedAuthorityForTenants: ["tenant-a"],
            seedFolderAclForTenants: [],
            enableV2Seam: false,
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpRequestMessage request = CreateRequest(routeName);
            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            string payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            payload.ShouldNotContain("confidential_operation_not_durable");
            spyClassifier.EvaluateCalls.ShouldBe(0);
            spyClassifier.ClassifyCalls.ShouldBe(0);
            gateway.Requests.ShouldBeEmpty();
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UnauthorizedCallerReceivesSafeDenialBeforeCapabilityGateExecutesOnNativeRoute()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        SpyCapabilityClassifier spyClassifier = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "confidential_cleartext_required";
            },
            configureServices: services =>
            {
                services.RemoveAll<IConfidentialOperationCapabilityClassifier>();
                services.AddSingleton<IConfidentialOperationCapabilityClassifier>(spyClassifier);
            },
            seedAuthorityForTenants: ["tenant-a"],
            seedFolderAclForTenants: [],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpRequestMessage request = CreateRequest("native_task_lease");
            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            string payload = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            using JsonDocument doc = JsonDocument.Parse(payload);
            doc.RootElement.GetProperty("code").GetString().ShouldBe("resource_unavailable");
            payload.ShouldNotContain("confidential_operation_not_durable");
            spyClassifier.EvaluateCalls.ShouldBe(0);
            spyClassifier.ClassifyCalls.ShouldBe(0);
            gateway.Requests.ShouldBeEmpty();
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PerTenantIsolationAllowsTenantBAndTenantANonProviderCommandsWhileBlockingTenantAProviderCommands()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();
        SwitchableTenantContextAccessor tenantAccessor = new("tenant-a", "user-a");

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = "non_confidential";
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:1"] = ConfidentialOperationalFieldCatalog.BranchRef;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:2"] = ConfidentialOperationalFieldCatalog.FilePath;
                config["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:3"] = ConfidentialOperationalFieldCatalog.CommitMessage;
            },
            configureServices: services =>
            {
                services.RemoveAll<ITenantContextAccessor>();
                services.AddSingleton<ITenantContextAccessor>(tenantAccessor);
                services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
                services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor(tenantAccessor));
            },
            seedAuthorityForTenants: ["tenant-a", "tenant-b"],
            seedFolderAclForTenants: ["tenant-a", "tenant-b"],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();

            // 1. Tenant A provider mutation is rejected before admission.
            tenantAccessor.SetTenant("tenant-a");
            using (HttpResponseMessage blocked = await client.SendAsync(CreateRequest("bind_repository"), token).ConfigureAwait(true))
            {
                await AssertConfidentialNotDurableProblemAsync(blocked, isNative: false, token).ConfigureAwait(true);
            }

            gateway.Requests.ShouldBeEmpty();

            // 2. Tenant A non-provider metadata-only commands succeed.
            foreach (string nonProviderRoute in new[]
            {
                "create_folder",
                "lock_workspace",
                "release_workspace_lock",
                "archive_folder",
                "update_folder_acl_entry",
            })
            {
                using HttpResponseMessage ok = await client.SendAsync(CreateRequest(nonProviderRoute), token).ConfigureAwait(true);
                ok.StatusCode.ShouldBe(HttpStatusCode.Accepted, nonProviderRoute);
            }

            gateway.Requests.Count.ShouldBe(5);

            // 3. Tenant B (no confidential override) provider mutations succeed.
            tenantAccessor.SetTenant("tenant-b");
            foreach (string providerRoute in new[] { "bind_repository", "configure_branch_ref_policy", "prepare_workspace", "commit_workspace" })
            {
                using HttpResponseMessage ok = await client.SendAsync(CreateRequest(providerRoute), token).ConfigureAwait(true);
                ok.StatusCode.ShouldBe(HttpStatusCode.Accepted, providerRoute);
            }

            gateway.Requests.Count.ShouldBe(9);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public void ConfigurationPolicySourceMatchesTenantSectionsOrdinally()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0"] = ConfidentialOperationalFieldCatalog.RepositoryName,
            })
            .Build();

        Confidentiality.ConfigurationConfidentialOperationPolicySource source = new(configuration);

        ConfidentialOperationPolicySnapshot exactMatch = source.ResolveForTenant("tenant-a");
        exactMatch.IsPolicyValid.ShouldBeTrue();
        exactMatch.IsConfidentialModeActive.ShouldBeTrue();
        exactMatch.IsFieldConfidential(ConfidentialOperationalFieldCatalog.RepositoryName).ShouldBeTrue();

        ConfidentialOperationPolicySnapshot differentCase = source.ResolveForTenant("Tenant-A");
        differentCase.IsPolicyValid.ShouldBeTrue();
        differentCase.IsConfidentialModeActive.ShouldBeFalse();

        ConfidentialOperationPolicySnapshot otherTenant = source.ResolveForTenant("tenant-b");
        otherTenant.IsPolicyValid.ShouldBeTrue();
        otherTenant.IsConfidentialModeActive.ShouldBeFalse();
    }

    [Theory]
    [InlineData("Folders:WorkspaceFilePolicy:ProtectionMode", "invalid_mode_secret_sentinel")]
    [InlineData("Folders:Confidentiality:ProtectionMode", "invalid_global_mode_secret_sentinel")]
    [InlineData("Folders:Confidentiality:Tenants:tenant-a:ConfidentialFields:0", "invalid_field_secret_sentinel")]
    [InlineData("Folders:Confidentiality:Tenants:tenant-a:ProtectionMode", "invalid_tenant_mode_secret_sentinel")]
    public async Task InvalidConfidentialConfigurationFailsClosedWithoutLeakingConfigValues(
        string configKey,
        string invalidValue)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config[configKey] = invalidValue;
            },
            seedAuthorityForTenants: ["tenant-a"],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpResponseMessage response = await client.SendAsync(CreateRequest("commit_workspace"), token).ConfigureAwait(true);

            await AssertConfidentialNotDurableProblemAsync(response, isNative: false, token).ConfigureAwait(true);
            string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            body.ShouldNotContain(invalidValue);
            gateway.Requests.ShouldBeEmpty();
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MissingWorkspaceFilePolicyStillReturnsOq2FilePolicyUnavailableOnContentRoute()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingGatewayClient gateway = new();

        WebApplication app = await BuildTestAppAsync(
            gateway,
            tenantId: "tenant-a",
            configureConfig: config =>
            {
                config["Folders:WorkspaceFilePolicy:Version"] = string.Empty;
                config["Folders:WorkspaceFilePolicy:ProtectionMode"] = string.Empty;
            },
            seedAuthorityForTenants: ["tenant-a"],
            token: token).ConfigureAwait(true);
        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpResponseMessage response = await client.SendAsync(CreateRequest("add_workspace_file"), token).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
            body.ShouldContain("file_policy_unavailable");
            gateway.Requests.ShouldBeEmpty();
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static async Task AssertConfidentialNotDurableProblemAsync(
        HttpResponseMessage response,
        bool isNative,
        CancellationToken token)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        root.GetProperty("status").GetInt32().ShouldBe(422);
        root.GetProperty("category").GetString().ShouldBe("validation_error");
        root.GetProperty("code").GetString().ShouldBe("confidential_operation_not_durable");
        root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        root.GetProperty("clientAction").GetString().ShouldBe("correct_input");
        root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");

        if (!isNative)
        {
            root.TryGetProperty("taskId", out _).ShouldBeFalse();
        }

        body.ShouldNotContain(SentinelRepoRef);
        body.ShouldNotContain(SentinelBranchRef);
        body.ShouldNotContain(SentinelCommitBranchRef);
        body.ShouldNotContain(SentinelPath);
        body.ShouldNotContain(SentinelContent);
        body.ShouldNotContain(SentinelCommitSummary);
        body.ShouldNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(SentinelContent)));
    }

    private static async Task<WebApplication> BuildTestAppAsync(
        IEventStoreGatewayClient gateway,
        string tenantId,
        Action<IDictionary<string, string?>>? configureConfig = null,
        Action<IServiceCollection>? configureServices = null,
        string[]? seedAuthorityForTenants = null,
        string[]? seedFolderAclForTenants = null,
        string[]? seedFolderIds = null,
        bool enableV2Seam = false,
        bool useProductionPathEvidence = false,
        CancellationToken token = default)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        WorkspaceContentTransportTestServices.Add(builder);
        if (useProductionPathEvidence)
        {
            builder.Services.RemoveAll<IWorkspacePathPolicyEvidenceProvider>();
            builder.Services.AddScoped<IWorkspacePathPolicyEvidenceProvider, Content.WorkspaceContentPathEvidenceProvider>();
        }

        Dictionary<string, string?> configOverrides = new(StringComparer.Ordinal);
        configureConfig?.Invoke(configOverrides);
        foreach (KeyValuePair<string, string?> entry in configOverrides)
        {
            builder.Configuration[entry.Key] = entry.Value;
        }

        builder.Services.RemoveAll<IEventStoreGatewayClient>();
        builder.Services.AddSingleton(gateway);

        TestTenantContextAccessor defaultTenant = new(tenantId, "user-a");
        builder.Services.RemoveAll<ITenantContextAccessor>();
        builder.Services.AddSingleton<ITenantContextAccessor>(defaultTenant);
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor(defaultTenant));
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, HistoricalMutationAllowingValidator>();
        builder.Services.RemoveAll<IDaprPolicyEvidenceProvider>();
        builder.Services.AddSingleton<IDaprPolicyEvidenceProvider, HistoricalMutationAllowingDaprPolicy>();
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore, InMemoryFolderTenantAccessProjectionStore>();
        builder.Services.RemoveAll<IEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<IEffectivePermissionsReadModel, InMemoryEffectivePermissionsReadModel>();

        configureServices?.Invoke(builder.Services);

        WebApplication app = builder.Build();
        await SeedAuthorityAsync(
            app.Services,
            seedAuthorityForTenants ?? [tenantId],
            seedFolderAclForTenants ?? (seedAuthorityForTenants ?? [tenantId]),
            seedFolderIds ?? ["folder-a"],
            token).ConfigureAwait(false);

        app.Use(async (context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, "user-a"),
                    new Claim(RouteCatalogSurfacePolicy.ClaimType, "ui"),
                ],
                "confidential-pre-admission-test"));
            await next(context).ConfigureAwait(false);
        });

        if (enableV2Seam)
        {
            app.UsePd10V2CandidateCompatibilitySeam();
        }
        else
        {
            app.UseHistoricalMutationAuthorization();
        }

        app.UseRouting();
        app.MapFoldersServerEndpoints();
        await app.StartAsync(token).ConfigureAwait(false);
        return app;
    }

    private static async Task SeedAuthorityAsync(
        IServiceProvider services,
        string[] tenantIds,
        string[] folderAclTenantIds,
        string[] folderIds,
        CancellationToken token)
    {
        DateTimeOffset observed = DateTimeOffset.UtcNow.AddMinutes(-1);
        InMemoryFolderTenantAccessProjectionStore tenants =
            (InMemoryFolderTenantAccessProjectionStore)services.GetRequiredService<IFolderTenantAccessProjectionStore>();
        HashSet<string> aclTenants = new(folderAclTenantIds, StringComparer.Ordinal);

        foreach (string tenant in tenantIds)
        {
            await tenants.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = tenant,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-a"] = new("user-a", "Administrator"),
                },
                Watermark = 1,
                ProjectionWatermark = $"{tenant}:1",
                LastEventTimestamp = observed,
            }, token).ConfigureAwait(false);

            if (aclTenants.Contains(tenant))
            {
                foreach (string folderId in folderIds)
                {
                    SeedFolderAcl(services, tenant, folderId);
                }
            }
        }
    }

    private static void SeedFolderAcl(IServiceProvider services, string tenantId, string folderId)
    {
        DateTimeOffset observed = DateTimeOffset.UtcNow.AddMinutes(-1);
        InMemoryEffectivePermissionsReadModel permissions =
            (InMemoryEffectivePermissionsReadModel)services.GetRequiredService<IEffectivePermissionsReadModel>();
        string[] actions =
        [
            "create_folder",
            "create_repository_backed_folder",
            "archive_folder",
            "manage_folder_access",
            "bind_repository",
            "configure_branch_ref_policy",
            "prepare_workspace",
            "lock_workspace",
            "release_workspace_lock",
            "mutate_files",
            "commit",
        ];

        permissions.Save(new EffectivePermissionsReadModelSnapshot(
            ManagedTenantId: tenantId,
            OrganizationId: tenantId,
            FolderId: folderId,
            LifecycleState: EffectivePermissionsFolderLifecycleState.Active,
            EvidenceRows: actions
                .Select((action, index) => new EffectivePermissionEvidenceRow(
                    EffectivePermissionEvidenceSource.OrganizationBaselineGrant,
                    EffectivePermissionPrincipal.User("user-a"),
                    action,
                    index + 1,
                    observed))
                .ToArray(),
            Freshness: new("read_your_writes", observed, "permission_watermark_v1", Stale: false, ReasonCode: null),
            RevocationFreshnessEstablished: true,
            TaskScope: null));
    }

    private static OrganizationProviderBinding CreateProviderBinding(
        string tenantId,
        string providerBindingRef,
        string providerKind)
        => new(
            ManagedTenantId: tenantId,
            OrganizationId: tenantId,
            ProviderBindingRef: providerBindingRef,
            ProviderKind: providerKind,
            CredentialReferenceId: "credential-ref-a",
            NamingPolicy: OrganizationProviderBindingPolicy.Empty,
            BranchPolicy: OrganizationProviderBindingPolicy.Empty,
            CorrelationId: "corr_seed_binding_0001",
            TaskId: "task-seed",
            IdempotencyKey: $"idem_seed_{providerBindingRef}",
            IdempotencyFingerprint: $"fp_seed_{providerBindingRef}",
            ConfiguredStatus: "configured",
            OccurredAt: DateTimeOffset.UtcNow.AddMinutes(-5));

    private static void SeedBoundFolder(
        InMemoryFolderRepository repository,
        string tenantId,
        string folderId,
        string providerBindingRef)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.AddMinutes(-5);
        FolderStreamName stream = repository.CreateStreamName(tenantId, folderId);
        FolderCreated created = new(
            tenantId,
            tenantId,
            folderId,
            "Seeded Folder",
            null,
            folderId,
            [],
            FolderLifecycleState.Active,
            FolderRepositoryBindingState.Unbound,
            "user-a",
            "corr_seed_0001",
            "task-seed",
            $"idem_create_{folderId}",
            $"fp_create_{folderId}",
            now);
        ExistingRepositoryBindingRequested bindingRequested = new(
            tenantId,
            tenantId,
            folderId,
            "binding-a",
            providerBindingRef,
            "repo_fingerprint_a",
            "branch_ref_policy_a",
            "user-a",
            "corr_seed_0001b",
            "task-seed",
            $"idem_bind_req_{folderId}",
            $"fp_bind_req_{folderId}",
            now.AddMilliseconds(500));
        RepositoryBound bound = new(
            tenantId,
            tenantId,
            folderId,
            "binding-a",
            providerBindingRef,
            "corr_seed_0002",
            "task-seed",
            $"idem_bind_{folderId}",
            $"fp_bind_{folderId}",
            now.AddSeconds(1));
        _ = repository.AppendIfFingerprintAbsent(stream, $"idem_create_{folderId}", $"fp_create_{folderId}", [created]);
        _ = repository.AppendIfFingerprintAbsent(stream, $"idem_bind_req_{folderId}", $"fp_bind_req_{folderId}", [bindingRequested]);
        _ = repository.AppendIfFingerprintAbsent(stream, $"idem_bind_{folderId}", $"fp_bind_{folderId}", [bound]);
    }

    private static HttpRequestMessage CreateBindRepositoryRequest(string folderId, string providerBindingRef)
    {
        HttpRequestMessage request = new(HttpMethod.Post, $"/api/v1/folders/{folderId}/repository-bindings")
        {
            Content = JsonContent.Create(new
            {
                requestSchemaVersion = "v1",
                providerBindingRef,
                externalRepositoryRef = SentinelRepoRef,
                branchRefPolicy = new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = "binding-a",
                    policyRef = "branch_ref_policy_a",
                    defaultRef = SentinelBranchRef,
                    allowedRefPatterns = new[] { "branch_ref_feature" },
                },
            }),
        };
        AddEnvelopeHeaders(request, $"idempotency_bind_{folderId}_{providerBindingRef}");
        return request;
    }

    private static HttpRequestMessage CreateBranchRefPolicyRequest(string folderId)
    {
        HttpRequestMessage request = new(HttpMethod.Put, $"/api/v1/folders/{folderId}/branch-ref-policy")
        {
            Content = JsonContent.Create(new
            {
                requestSchemaVersion = "v1",
                repositoryBindingId = "repository-binding-a",
                policyRef = "branch_ref_policy_a",
                defaultRef = SentinelBranchRef,
                allowedRefPatterns = new[] { "branch_ref_feature" },
            }),
        };
        AddEnvelopeHeaders(request, $"idempotency_branch_{folderId}");
        return request;
    }

    private static HttpRequestMessage CreateAddFileRequest(string folderId, string normalizedPath)
    {
        byte[] sentinelBytes = Encoding.UTF8.GetBytes(SentinelContent);
        string sentinelHash = WorkspaceContentTransportTestServices.Hash(sentinelBytes);
        string displayName = normalizedPath[(normalizedPath.LastIndexOf('/') + 1)..];
        HttpRequestMessage request = new(HttpMethod.Post, $"/api/v1/folders/{folderId}/workspaces/workspace-a/files/add")
        {
            Content = JsonContent.Create(new
            {
                requestSchemaVersion = "v1",
                operationId = "operation-a",
                fileOperationKind = "add",
                transportOperation = "PutFileInline",
                expectedFileVersion = 0,
                expectedLockFence = 1,
                pathMetadata = new
                {
                    normalizedPath,
                    displayName,
                    pathPolicyClass = "content_allowed",
                    unicodeNormalization = "NFC",
                },
                contentHashReference = sentinelHash,
                byteLength = sentinelBytes.Length,
                inlineContent = new
                {
                    mediaType = "text/plain",
                    contentBytes = Convert.ToBase64String(sentinelBytes),
                },
            }),
        };
        AddEnvelopeHeaders(request, $"idempotency_add_{folderId}_{displayName.Replace('.', '_')}");
        return request;
    }

    private static HttpRequestMessage CreateRequest(string routeName)
    {
        byte[] sentinelBytes = Encoding.UTF8.GetBytes(SentinelContent);
        string sentinelHash = WorkspaceContentTransportTestServices.Hash(sentinelBytes);

        HttpRequestMessage request = routeName switch
        {
            "create_folder" => new(HttpMethod.Post, "/api/v1/folders")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    parentFolderId = "parent-a",
                    folderMetadata = new { displayName = "Metadata Folder", metadataClass = "tenant_sensitive" },
                }),
            },
            "archive_folder" => new(HttpMethod.Post, "/api/v1/folders/folder-a/archive")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    archiveReasonCode = "caller_requested",
                }),
            },
            "update_folder_acl_entry" => new(
                HttpMethod.Put,
                $"/api/v1/folders/folder-a/acl/{FolderAclContract.DeriveAclEntryId("user", "user-a", "read")}")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    subjectRef = "user:user-a",
                    permissionLevel = "read",
                    effect = "grant",
                }),
            },
            "lock_workspace" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/lock")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    lockIntent = "exclusive_write",
                    requestedLeaseSeconds = 3600,
                }),
            },
            "release_workspace_lock" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/lock/release")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    lockId = "workspace_lock_a",
                    lockOwnershipProof = "lock_proof_a",
                    releaseReasonCode = "caller_completed",
                }),
            },
            "create_repository_backed_folder" => new(HttpMethod.Post, "/api/v1/folders/repository-backed")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    folderId = "folder-a",
                    providerBindingRef = "provider-binding-a",
                    repositoryProfileRef = SentinelRepoRef,
                    folderMetadata = new { displayName = "Folder A", metadataClass = "tenant_sensitive" },
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "binding-a",
                        policyRef = "branch_ref_policy_a",
                        defaultRef = SentinelBranchRef,
                        allowedRefPatterns = new[] { "branch_ref_feature" },
                    },
                }),
            },
            "bind_repository" => new(HttpMethod.Post, "/api/v1/folders/folder-a/repository-bindings")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    providerBindingRef = "provider-binding-a",
                    externalRepositoryRef = SentinelRepoRef,
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "binding-a",
                        policyRef = "branch_ref_policy_a",
                        defaultRef = SentinelBranchRef,
                        allowedRefPatterns = new[] { "branch_ref_feature" },
                    },
                }),
            },
            "configure_branch_ref_policy" => new(HttpMethod.Put, "/api/v1/folders/folder-a/branch-ref-policy")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = "repository-binding-a",
                    policyRef = "branch_ref_policy_a",
                    defaultRef = SentinelBranchRef,
                    allowedRefPatterns = new[] { "branch_ref_feature" },
                }),
            },
            "prepare_workspace" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/preparation")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = "repository-binding-a",
                    branchRefPolicyRef = SentinelBranchRef,
                    workspacePolicyRef = "workspace-policy-a",
                }),
            },
            "add_workspace_file" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/files/add")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    operationId = "operation-a",
                    fileOperationKind = "add",
                    transportOperation = "PutFileInline",
                    expectedFileVersion = 0,
                    expectedLockFence = 1,
                    pathMetadata = new
                    {
                        normalizedPath = SentinelPath,
                        displayName = "confidential_path_sentinel_9983.txt",
                        pathPolicyClass = "content_allowed",
                        unicodeNormalization = "NFC",
                    },
                    contentHashReference = sentinelHash,
                    byteLength = sentinelBytes.Length,
                    inlineContent = new
                    {
                        mediaType = "text/plain",
                        contentBytes = Convert.ToBase64String(sentinelBytes),
                    },
                }),
            },
            "change_workspace_file" => new(HttpMethod.Put, "/api/v1/folders/folder-a/workspaces/workspace-a/files/change")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    operationId = "operation-a",
                    fileOperationKind = "change",
                    transportOperation = "PutFileInline",
                    expectedFileVersion = 1,
                    expectedLockFence = 1,
                    pathMetadata = new
                    {
                        normalizedPath = SentinelPath,
                        displayName = "confidential_path_sentinel_9983.txt",
                        pathPolicyClass = "content_allowed",
                        unicodeNormalization = "NFC",
                    },
                    contentHashReference = sentinelHash,
                    byteLength = sentinelBytes.Length,
                    inlineContent = new
                    {
                        mediaType = "text/plain",
                        contentBytes = Convert.ToBase64String(sentinelBytes),
                    },
                }),
            },
            "remove_workspace_file" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/files/remove")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    operationId = "operation-a",
                    fileOperationKind = "remove",
                    transportOperation = "metadataOnlyRemoval",
                    expectedFileVersion = 1,
                    expectedLockFence = 1,
                    pathMetadata = new
                    {
                        normalizedPath = SentinelPath,
                        displayName = "confidential_path_sentinel_9983.txt",
                        pathPolicyClass = "content_allowed",
                        unicodeNormalization = "NFC",
                    },
                }),
            },
            "commit_workspace" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/commits")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    operationId = "operation-a",
                    taskId = "task-a",
                    branchRefTarget = SentinelCommitBranchRef,
                    changedPathMetadataDigest = "digest_workspace_a",
                    authorMetadataReference = "authorref_service",
                    commitMessageClassification = "generated_summary",
                    auditMetadataKeys = new[] { "operation_id" },
                }),
            },
            "native_add_workspace_file" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/native/files/add")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    operationId = "operation-a",
                    fileOperationKind = "add",
                    transportOperation = "PutFileInline",
                    expectedFileVersion = 0,
                    expectedLockFence = 1,
                    pathMetadata = new
                    {
                        normalizedPath = SentinelPath,
                        displayName = "confidential_path_sentinel_9983.txt",
                        pathPolicyClass = "content_allowed",
                        unicodeNormalization = "NFC",
                    },
                    contentHashReference = sentinelHash,
                    byteLength = sentinelBytes.Length,
                    inlineContent = new
                    {
                        mediaType = "text/plain",
                        contentBytes = Convert.ToBase64String(sentinelBytes),
                    },
                }),
            },
            "native_task_lease" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/native/task-lease")
            {
                Content = JsonContent.Create(new
                {
                    operation = "acquire",
                    requestedLeaseSeconds = 60,
                }),
            },
            "native_operation_evidence" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/native/operation-evidence")
            {
                Content = JsonContent.Create(new
                {
                    lookupKind = "absence",
                    lockFence = 1,
                    pathMetadata = new
                    {
                        normalizedPath = SentinelPath,
                        displayName = "confidential_path_sentinel_9983.txt",
                        pathPolicyClass = "content_allowed",
                        unicodeNormalization = "NFC",
                    },
                }),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(routeName), routeName, "Unknown test route."),
        };

        AddEnvelopeHeaders(request, "idempotency_confidential_0001");
        return request;
    }

    private static void AddEnvelopeHeaders(HttpRequestMessage request, string idempotencyKey)
    {
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Headers.Add("X-Correlation-Id", "correlation_confidential_0001");
        request.Headers.Add("X-Hexalith-Task-Id", "task-a");
        request.Content!.Headers.ContentType = new MediaTypeHeaderValue("application/json");
    }

    private sealed class SwitchableTenantContextAccessor(string tenantId, string principalId) : ITenantContextAccessor
    {
        private string _tenantId = tenantId;

        public string? AuthoritativeTenantId => _tenantId;

        public string? PrincipalId { get; } = principalId;

        public void SetTenant(string tenantId) => _tenantId = tenantId;
    }

    private sealed class SpyCapabilityClassifier : IConfidentialOperationCapabilityClassifier
    {
        private readonly ProviderConfidentialCapabilityCatalog _inner = new();

        public int ClassifyCalls { get; private set; }

        public int EvaluateCalls { get; private set; }

        public ConfidentialOperationCapabilityDescriptor Classify(string? providerFamily, string? operationId, string? fieldId)
        {
            ClassifyCalls++;
            return _inner.Classify(providerFamily, operationId, fieldId);
        }

        public IReadOnlyList<ConfidentialOperationCapabilityDescriptor> ClassifyOperation(
            string? providerFamily,
            string? operationId,
            IEnumerable<string> fieldIds)
        {
            ClassifyCalls++;
            return _inner.ClassifyOperation(providerFamily, operationId, fieldIds);
        }

        public bool TryGetCommandRequirements(string commandType, out string operationId, out IReadOnlyList<string> operationalFieldIds)
            => _inner.TryGetCommandRequirements(commandType, out operationId, out operationalFieldIds);

        public ConfidentialOperationEvaluationResult EvaluateCommand(
            string commandType,
            ConfidentialOperationPolicySnapshot policy,
            string? providerFamily = null)
        {
            EvaluateCalls++;
            return _inner.EvaluateCommand(commandType, policy, providerFamily);
        }
    }

    private sealed class RecordingContentStoreSpy : IAuthoritativeContentStore
    {
        public int UploadCalls { get; private set; }

        public Task<ContentReceipt> UploadAsync(
            ClaimsPrincipal principal,
            ContentUploadRequest request,
            Stream bytes,
            CancellationToken cancellationToken = default)
        {
            UploadCalls++;
            throw new InvalidOperationException("Content upload must not be invoked when pre-admission rejects.");
        }

        public Task<ContentReceipt> VerifyUploadAsync(
            ClaimsPrincipal principal,
            ContentUploadVerification request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ContentReadResult> InspectUploadAsync(
            ClaimsPrincipal principal,
            ContentUploadVerification request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task PrepareAsync(
            ClaimsPrincipal principal,
            ContentPublicationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ContentPublicationOutcome> RecoverAsync(
            ClaimsPrincipal principal,
            ContentScope scope,
            string commandId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ContentReadResult> ReadAsync(
            ClaimsPrincipal principal,
            ContentReadRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<ContentBinding>> ListAsync(
            ClaimsPrincipal principal,
            ContentScope scope,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ContentBinding>>([]);

        public Task<IReadOnlyList<ContentUploadStatus>> ListUploadsAsync(
            ClaimsPrincipal principal,
            ContentScope scope,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ContentUploadStatus>>([]);

        public Task SetHoldAsync(
            ClaimsPrincipal principal,
            ContentScope scope,
            string receiptId,
            bool legalHold,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task AbandonUploadAsync(
            ClaimsPrincipal principal,
            ContentScope scope,
            string receiptId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> ApplyDispositionAsync(
            ClaimsPrincipal principal,
            ContentScope scope,
            string receiptId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class InProcessProcessForwardingGatewayClient : IEventStoreGatewayClient
    {
        private HttpClient? _client;

        public int ProcessCalls { get; private set; }

        public List<string> SubmittedAggregateIds { get; } = [];

        public void Attach(HttpClient client) => _client = client;

        public async Task<SubmitCommandResponse> SubmitCommandAsync(
            SubmitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            HttpClient client = _client ?? throw new InvalidOperationException("In-process TestServer client not attached.");
            ProcessCalls++;
            SubmittedAggregateIds.Add(request.AggregateId);

            CommandEnvelope envelope = new(
                MessageId: request.IdempotencyKey ?? request.MessageId,
                TenantId: request.Tenant,
                Domain: request.Domain,
                AggregateId: request.AggregateId,
                CommandType: request.CommandType,
                Payload: JsonSerializer.SerializeToUtf8Bytes(request.Payload),
                CorrelationId: request.CorrelationId ?? request.MessageId,
                CausationId: request.MessageId,
                UserId: "user-a",
                Extensions: request.Extensions);

            using HttpResponseMessage response = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(envelope, CurrentState: null),
                cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, body);

            DomainServiceWireResult wire = JsonSerializer.Deserialize<DomainServiceWireResult>(
                body,
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            wire.IsRejection.ShouldBeFalse(body);

            return new SubmitCommandResponse(request.CorrelationId ?? request.MessageId);
        }

        public Task<EventStoreQueryResult> SubmitQueryAsync(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StreamReadPage> ReadStreamAsync(
            StreamReadRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class BindingMatchingReadinessValidator : IRepositoryBindingReadinessValidator
    {
        public Task<ProviderReadinessValidationResult> ValidateAsync(
            ProviderReadinessValidationRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ProviderReadinessValidationResult(
                ProviderReadinessResultCode.Allowed,
                "ready",
                "success",
                "none",
                false,
                null,
                "none",
                request.CorrelationId ?? "correlation-a",
                request.ProviderBindingRef,
                request.ProviderBindingRef,
                "profile-a",
                null,
                new("snapshot_per_task", DateTimeOffset.UtcNow, "tenant-a:1", false),
                ProviderFailureCategory.None,
                "success"));
    }

    private sealed class RecordingGatewayClient : IEventStoreGatewayClient
    {
        public List<SubmitCommandRequest> Requests { get; } = [];

        public Task<SubmitCommandResponse> SubmitCommandAsync(
            SubmitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new SubmitCommandResponse(request.CorrelationId ?? request.MessageId));
        }

        public Task<EventStoreQueryResult> SubmitQueryAsync(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StreamReadPage> ReadStreamAsync(
            StreamReadRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}

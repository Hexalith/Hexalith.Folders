using System.Text.Json;
using System.Text.Json.Serialization;
using Hexalith.Commons.UniqueIds;
using Hexalith.EventStore.Client.Discovery;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Queries.ContextSearch;
using Hexalith.Folders.Queries.FileContext;
using Hexalith.Folders.Queries.FolderAccess;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Server.Confidentiality;
using Hexalith.Folders.Server.Content;
using Hexalith.Folders.Server.Provisioning;
using Hexalith.EventStore.DomainService.Content;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.Server;

public static partial class FoldersDomainServiceEndpoints
{
    private const string FreshnessHeaderName = "X-Hexalith-Freshness";
    private const string EventuallyConsistent = "eventually_consistent";
    private const string ReadYourWrites = "read_your_writes";
    private const string SnapshotPerTask = "snapshot_per_task";
    private const int InlineContentByteLimit = 262144;
    private const int StreamContentMinimumBytes = 262145;
    private const int MaxBranchRefPatternCount = 16;

    // Inbound: reject unknown fields so a client cannot smuggle additional properties into
    // the archive payload that would later be forwarded to the gateway/aggregate.
    private static readonly JsonSerializerOptions RequestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters = { new FoldersRequestJsonElementConverter() },
    };

    // Gateway payload: outbound JSON forwarded to the EventStore gateway. Kept separate from
    // FoldersServerJsonOptions.Response so HTTP-response tweaks (e.g. WriteIndented) cannot accidentally
    // change wire shape of the command payload.
    private static readonly JsonSerializerOptions GatewayPayloadJsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private const string ReservedSystemTenant = "system";

    // Gateway-returned correlation IDs may carry uppercase hex (ULIDs, UUIDs) coming from
    // upstream systems. Caller-supplied identifiers stay strictly lowercase canonical to
    // preserve safe-comparison invariants; the gateway-corrected echo is validated against
    // this broader shape so traces remain joinable across hops.
    private static readonly System.Text.RegularExpressions.Regex GatewayCorrelationRegex =
        new("\\A[A-Za-z0-9._-]+\\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex BranchRefPolicyRegex =
        new("\\Abranch_ref_[a-z0-9_]{3,80}\\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex CommitAuthorMetadataReferenceRegex =
        new("\\Aauthorref_[A-Za-z0-9_-]{6,118}\\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex CommitBranchRefTargetRegex =
        new("\\Abranchref_[A-Za-z0-9_-]{6,118}\\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex CommitChangedPathMetadataDigestRegex =
        new("\\Adigest_[A-Za-z0-9_-]{9,121}\\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex CommitMessageClassificationRegex =
        new("\\A[a-z][a-z0-9_]{0,79}\\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex MetadataFilterRegex =
        new("\\A[a-z][A-Za-z0-9_=.,*\\- ]{0,255}\\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Maps dispatcher results to the unchanged safe callback response.</summary>
    /// <param name="result">The dispatcher result.</param>
    /// <param name="gatewayRead">Whether the request uses the public Gateway query contract.</param>
    /// <returns>The callback status and scrubbed response body.</returns>
    internal static IResult ToQueryHttpResult(QueryResult result, bool gatewayRead = false)
        => result.Success ? Results.Ok(result)
            : gatewayRead && result.ErrorMessage == QueryAdapterFailureReason.ReadModelUnavailable
            ? Results.Ok(QueryResult.Failure(QueryAdapterFailureReason.ReadModelUnavailable))
            : result.ErrorMessage is QueryAdapterFailureReason.InvalidEnvelope or QueryAdapterFailureReason.InvalidCursor or QueryAdapterFailureReason.InvalidPage
            ? Results.BadRequest(result) : Results.NotFound(QueryResult.Failure("safe-denial"));

    public static IEndpointRouteBuilder MapFoldersDomainServiceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        WorkspaceContentRetentionEndpoints.Map(endpoints);
        WorkspaceNativeEndpoints.Map(endpoints);

        _ = endpoints.MapPost("/query", async (QueryEnvelope query, HttpContext context, CancellationToken token) =>
        {
            QueryResult result = await DomainQueryDispatcher.ExecuteAsync(context.RequestServices, query, token).ConfigureAwait(false);
            return ToQueryHttpResult(result, query.CallerAuthority?.Origin == "authenticated-caller");
        }).RequireEventStoreDomainServicePolicy("/query");

        RouteHandlerBuilder processEndpoint = endpoints.MapPost(FoldersServerModule.ProcessRoute, async (
            DomainServiceRequest request,
            FoldersDomainServiceRequestHandler handler,
            HttpContext context,
            CancellationToken cancellationToken)
            => await handler.ProcessAsync(request, context.RequestServices.GetService<FolderProvisioningService>(),
                cancellationToken).ConfigureAwait(false))
        .WithName("ProcessFolderDomainCommand")
        .AddEndpointFilter<FolderAuditEndpointFilter>();
        if (endpoints.ServiceProvider.GetService<HumanAuthorityReceiptVerifier>() is not null)
        {
            processEndpoint.RequireEventStoreDomainServicePolicy(FoldersServerModule.ProcessRoute);
        }

        RouteHandlerBuilder projectEndpoint = endpoints.MapPost(FoldersServerModule.ProjectRoute, async (
            ProjectionRequest request,
            IServiceProvider services,
            CancellationToken cancellationToken) =>
        {
            try
            {
                foreach (ProjectionEventDto item in request.Events)
                {
                    FolderEventReplay.RequireStoredEventName(item.EventTypeName);
                }

                ProjectionResponse? projection = DomainProjectionDispatcher.Project(
                    services, request, cancellationToken);
                if (projection?.ProjectionType == "organization-provider-binding"
                    && ProviderBindingActorId.IsReserved(request.AggregateId) && request.Events.Length > 0
                    && services.GetService<Hexalith.Folders.Queries.ProviderReadiness.EventStoreProviderReadinessBindingReadModel>() is { } providerReadModel)
                {
                    await providerReadModel.RebuildAsync(request.TenantId, request.AggregateId, FolderEventReplay.FoldOrganization(request),
                            request.Events.Select(item => new FolderProjectionMessage(item.SequenceNumber, item.MessageId ?? throw new InvalidOperationException("Provider source message identity is missing."),
                                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                                    [.. System.Text.Encoding.UTF8.GetBytes(item.EventTypeName + ":" + (item.StoredPayloadVersion ?? 1) + ":"), .. item.Payload])))).ToArray(),
                            request.Events.Where(item => item.EventTypeName == typeof(ProviderBindingConfigured).FullName)
                                .Select(item => Hexalith.Folders.Queries.ProviderReadiness.ProviderBindingConfigurationEvidence.Create(
                                    item.SequenceNumber, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                                        [.. System.Text.Encoding.UTF8.GetBytes(item.EventTypeName + ":" + (item.StoredPayloadVersion ?? 1) + ":"), .. item.Payload])),
                                    JsonSerializer.Deserialize<ProviderBindingConfigured>(item.Payload,
                                        Hexalith.EventStore.Contracts.Serialization.EventStorePayloadSerialization.Options)
                                        ?? throw new InvalidOperationException("Provider configuration source is unreadable."))).ToArray(),
                            cancellationToken).ConfigureAwait(false);
                }
                return projection is null ? Results.NotFound() : Results.Ok(projection);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is OperationalStatusUnavailableException or PermissionProjectionConcurrencyException
                || exception is not (InvalidOperationException or ArgumentException or JsonException or Hexalith.EventStore.Client.Events.EventPayloadEvolutionException)
                    && exception.GetType().FullName != "Hexalith.EventStore.DomainService.ProjectionDispatchValidationException")
            {
                services.GetService<ILoggerFactory>()?.CreateLogger("Hexalith.Folders.Server.Project")
                    .LogWarning("Folders projection unavailable: {ExceptionType}.", exception.GetType().Name);
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                    extensions: new Dictionary<string, object?> { ["category"] = "projection_unavailable" });
            }
            catch (Exception exception)
            {
                services.GetService<ILoggerFactory>()?.CreateLogger("Hexalith.Folders.Server.Project")
                    .LogWarning("Folders projection unreadable: {ExceptionType}.", exception.GetType().Name);
                return Results.Problem(
                    statusCode: StatusCodes.Status422UnprocessableEntity,
                    extensions: new Dictionary<string, object?>
                    {
                        ["category"] = "projection_unreadable",
                        ["code"] = "projection_unreadable",
                    });
            }
        })
        .WithName("ProjectFolderDomainReadModel")
        .AddEndpointFilter<FolderAuditEndpointFilter>();
        if (endpoints.ServiceProvider.GetService<HumanAuthorityReceiptVerifier>() is not null)
        {
            projectEndpoint.RequireEventStoreDomainServicePolicy(FoldersServerModule.ProjectRoute);
        }

        RouteGroupBuilder humanEndpoints = endpoints.MapGroup("")
            .RequireAuthorization(EventStoreHttpHostSecurityExtensions.HumanPolicy);

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/effective-permissions", async (
            string folderId,
            HttpContext httpContext,
            EffectivePermissionsQueryHandler handler,
            ITenantContextAccessor tenantContext,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            EffectivePermissionsQueryResult result = await handler.HandleAsync(
                new EffectivePermissionsQuery(
                    folderId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId ?? string.Empty,
                    correlationId,
                    TaskContextId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id"),
                    WorkspaceContextId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Workspace-Id"),
                    ClientControlledTenantIds: FolderClientIdentityValues.TenantIds(httpContext))
                {
                    ClientControlledPrincipalValues = FolderClientIdentityValues.PrincipalIds(httpContext),
                },
                cancellationToken).ConfigureAwait(false);

            return ToHttpResult(result, correlationId);
        })
        .WithName("GetEffectivePermissions")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/archive", async (
            string folderId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await ArchiveFolderAsync(
                folderId,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("ArchiveFolder")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders", async (
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await CreateFolderAsync(
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("CreateFolder")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/repository-backed", async (
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await CreateRepositoryBackedFolderAsync(
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("CreateRepositoryBackedFolder")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/repository-bindings", async (
            string folderId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await BindRepositoryAsync(
                folderId,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("BindRepository")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPut("/api/v1/folders/{folderId}/branch-ref-policy", async (
            string folderId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await ConfigureBranchRefPolicyAsync(
                folderId,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("ConfigureBranchRefPolicy")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/preparation", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await PrepareWorkspaceAsync(
                folderId,
                workspaceId,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("PrepareWorkspace")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await LockWorkspaceAsync(
                folderId,
                workspaceId,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("LockWorkspace")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceLockStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            if (ValidateReadQueryEnvelope(httpContext, correlationId, taskId, ReadYourWrites, [folderId, workspaceId]) is { } envelopeFailure)
            {
                return envelopeFailure;
            }

            WorkspaceLockStatusQueryResult result = await handler.HandleAsync(
                new WorkspaceLockStatusQuery(
                    folderId,
                    workspaceId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(WorkspaceLockStatusQueryHandler.ActionToken),
                    correlationId,
                    taskId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("GetWorkspaceLock")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/retry-eligibility", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceLockStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            if (ValidateReadQueryEnvelope(httpContext, correlationId, taskId, EventuallyConsistent, [folderId, workspaceId]) is { } envelopeFailure)
            {
                return envelopeFailure;
            }

            WorkspaceLockStatusQueryResult result = await handler.HandleAsync(
                new WorkspaceLockStatusQuery(
                    folderId,
                    workspaceId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(WorkspaceLockStatusQueryHandler.ActionToken),
                    correlationId,
                    taskId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToWorkspaceRetryEligibilityHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("GetWorkspaceRetryEligibility")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/transition-evidence", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceTransitionEvidenceQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            if (ValidateReadQueryEnvelope(httpContext, correlationId, taskId, SnapshotPerTask, [folderId, workspaceId]) is { } envelopeFailure)
            {
                return envelopeFailure;
            }

            WorkspaceTransitionEvidenceQueryResult result = await handler.HandleAsync(
                new WorkspaceTransitionEvidenceQuery(
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(WorkspaceTransitionEvidenceQueryHandler.ActionToken),
                    folderId,
                    workspaceId,
                    correlationId,
                    taskId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToWorkspaceTransitionEvidenceHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("GetWorkspaceTransitionEvidence")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/status", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            if (ValidateReadQueryEnvelope(httpContext, correlationId, taskId, ReadYourWrites, [folderId, workspaceId]) is { } envelopeFailure)
            {
                return envelopeFailure;
            }

            WorkspaceStatusQueryResult result = await handler.HandleAsync(
                new WorkspaceStatusQuery(
                    folderId,
                    workspaceId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(WorkspaceStatusQueryHandler.ActionToken),
                    correlationId,
                    taskId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("GetWorkspaceStatus")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/tasks/{taskId}/status", async (
            string taskId,
            string? folderId,
            HttpContext httpContext,
            TaskStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            IResult? envelopeFailure = ValidateReadQueryEnvelope(
                httpContext,
                correlationId,
                null,
                EventuallyConsistent,
                string.IsNullOrWhiteSpace(folderId) ? [taskId] : [taskId, folderId]);
            if (envelopeFailure is not null)
            {
                return envelopeFailure;
            }

            TaskStatusQueryResult result = await handler.HandleAsync(
                new TaskStatusQuery(
                    taskId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(TaskStatusQueryHandler.ActionToken),
                    correlationId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    folderId,
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToHttpResult(httpContext, result, correlationId);
        })
        .WithName("GetTaskStatus")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/commits/{operationId}/evidence", async (
            string folderId,
            string workspaceId,
            string operationId,
            HttpContext httpContext,
            WorkspaceStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            => await WorkspaceEvidenceQueryAsync(
                WorkspaceEvidenceKind.CommitEvidence,
                folderId,
                workspaceId,
                operationId,
                null,
                httpContext,
                handler,
                tenantContext,
                claimTransformEvidence,
                cancellationToken).ConfigureAwait(false))
        .WithName("GetCommitEvidence")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/commits/{operationId}/provider-outcome", async (
            string folderId,
            string workspaceId,
            string operationId,
            HttpContext httpContext,
            WorkspaceStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            => await WorkspaceEvidenceQueryAsync(
                WorkspaceEvidenceKind.ProviderOutcome,
                folderId,
                workspaceId,
                operationId,
                null,
                httpContext,
                handler,
                tenantContext,
                claimTransformEvidence,
                cancellationToken).ConfigureAwait(false))
        .WithName("GetProviderOutcome")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/reconciliation/{reconciliationId}/status", async (
            string folderId,
            string workspaceId,
            string reconciliationId,
            HttpContext httpContext,
            WorkspaceStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            => await WorkspaceEvidenceQueryAsync(
                WorkspaceEvidenceKind.ReconciliationStatus,
                folderId,
                workspaceId,
                null,
                reconciliationId,
                httpContext,
                handler,
                tenantContext,
                claimTransformEvidence,
                cancellationToken).ConfigureAwait(false))
        .WithName("GetReconciliationStatus")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/cleanup/status", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceCleanupStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            if (ValidateReadQueryEnvelope(httpContext, correlationId, taskId, ReadYourWrites, [folderId, workspaceId]) is { } envelopeFailure)
            {
                return envelopeFailure;
            }

            WorkspaceCleanupStatusQueryResult result = await handler.HandleAsync(
                new WorkspaceCleanupStatusQuery(
                    folderId,
                    workspaceId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(WorkspaceCleanupStatusQueryHandler.ActionToken),
                    correlationId,
                    taskId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("GetWorkspaceCleanupStatus")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/lock/release", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await ReleaseWorkspaceLockAsync(
                folderId,
                workspaceId,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("ReleaseWorkspaceLock")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/files/add", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await FileMutationAsync(
                folderId,
                workspaceId,
                expectedFileOperationKind: "add",
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("AddWorkspaceFile")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPut("/api/v1/folders/{folderId}/workspaces/{workspaceId}/files/change", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await FileMutationAsync(
                folderId,
                workspaceId,
                expectedFileOperationKind: "change",
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("ChangeWorkspaceFile")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/files/remove", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await FileMutationAsync(
                folderId,
                workspaceId,
                expectedFileOperationKind: "remove",
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("RemoveWorkspaceFile")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/commits", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await CommitWorkspaceAsync(
                folderId,
                workspaceId,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("CommitWorkspace")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/workspaces/{workspaceId}/context/tree", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceFileContextQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            => await FileContextQueryAsync(
                WorkspaceFileContextQueryKind.Tree,
                folderId,
                workspaceId,
                httpContext,
                handler,
                tenantContext,
                claimTransformEvidence,
                paths: null,
                queryText: null,
                globPattern: null,
                startOffset: null,
                endOffset: null,
                cancellationToken).ConfigureAwait(false))
        .WithName("ListFolderFiles")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/context/metadata", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceFileContextQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            IResult? envelopeFailure = ValidateContextQueryEnvelope(folderId, workspaceId, httpContext, correlationId, taskId);
            if (envelopeFailure is not null)
            {
                return envelopeFailure;
            }

            FileMetadataContextHttpRequest? body = await ReadContextBodyAsync<FileMetadataContextHttpRequest>(httpContext, cancellationToken).ConfigureAwait(false);
            if (body is null || !IsSchemaVersionV1(body.RequestSchemaVersion))
            {
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "validation_error",
                    retryable: false,
                    correlationId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id"),
                    taskId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id"));
            }

            return await FileContextQueryAsync(
                WorkspaceFileContextQueryKind.Metadata,
                folderId,
                workspaceId,
                httpContext,
                handler,
                tenantContext,
                claimTransformEvidence,
                body.Paths,
                queryText: null,
                globPattern: null,
                startOffset: null,
                endOffset: null,
                cancellationToken).ConfigureAwait(false);
        })
        .WithName("GetFolderFileMetadata")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/context/search", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceFileContextQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            IResult? envelopeFailure = ValidateContextQueryEnvelope(folderId, workspaceId, httpContext, correlationId, taskId);
            if (envelopeFailure is not null)
            {
                return envelopeFailure;
            }

            FileSearchContextHttpRequest? body = await ReadContextBodyAsync<FileSearchContextHttpRequest>(httpContext, cancellationToken).ConfigureAwait(false);
            if (body is null
                || !IsSchemaVersionV1(body.RequestSchemaVersion)
                || !string.Equals(body.QueryFamily, "search", StringComparison.Ordinal))
            {
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "validation_error",
                    retryable: false,
                    correlationId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id"),
                    taskId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id"));
            }

            return await FileContextQueryAsync(
                WorkspaceFileContextQueryKind.Search,
                folderId,
                workspaceId,
                httpContext,
                handler,
                tenantContext,
                claimTransformEvidence,
                body.RequestedPaths,
                body.QueryText,
                globPattern: null,
                startOffset: null,
                endOffset: null,
                cancellationToken,
                requestLimit: body.Limit,
                requestCursor: body.Cursor).ConfigureAwait(false);
        })
        .WithName("SearchFolderFiles")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/context/glob", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceFileContextQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            IResult? envelopeFailure = ValidateContextQueryEnvelope(folderId, workspaceId, httpContext, correlationId, taskId);
            if (envelopeFailure is not null)
            {
                return envelopeFailure;
            }

            FileGlobContextHttpRequest? body = await ReadContextBodyAsync<FileGlobContextHttpRequest>(httpContext, cancellationToken).ConfigureAwait(false);
            if (body is null
                || !IsSchemaVersionV1(body.RequestSchemaVersion)
                || !string.Equals(body.QueryFamily, "glob", StringComparison.Ordinal))
            {
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "validation_error",
                    retryable: false,
                    correlationId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id"),
                    taskId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id"));
            }

            return await FileContextQueryAsync(
                WorkspaceFileContextQueryKind.Glob,
                folderId,
                workspaceId,
                httpContext,
                handler,
                tenantContext,
                claimTransformEvidence,
                body.RequestedPaths,
                queryText: null,
                body.GlobPattern,
                startOffset: null,
                endOffset: null,
                cancellationToken,
                requestLimit: body.Limit,
                requestCursor: body.Cursor).ConfigureAwait(false);
        })
        .WithName("GlobFolderFiles")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/context/range-read", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            WorkspaceFileContextQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            IResult? envelopeFailure = ValidateContextQueryEnvelope(folderId, workspaceId, httpContext, correlationId, taskId);
            if (envelopeFailure is not null)
            {
                return envelopeFailure;
            }

            FileRangeReadContextHttpRequest? body = await ReadContextBodyAsync<FileRangeReadContextHttpRequest>(httpContext, cancellationToken).ConfigureAwait(false);
            if (body is null || !IsSchemaVersionV1(body.RequestSchemaVersion) || body.Path is null)
            {
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "validation_error",
                    retryable: false,
                    correlationId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id"),
                    taskId: FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id"));
            }

            return await FileContextQueryAsync(
                WorkspaceFileContextQueryKind.Range,
                folderId,
                workspaceId,
                httpContext,
                handler,
                tenantContext,
                claimTransformEvidence,
                [body.Path],
                queryText: null,
                globPattern: null,
                body.StartOffset,
                body.EndOffset,
                cancellationToken).ConfigureAwait(false);
        })
        .WithName("ReadFileRange")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        // Story 10.5: authorized search over the Memories search index (folders-index). Non-mutating,
        // eventually_consistent (the index is async pub/sub-fed), rejects Idempotency-Key, metadata-only result.
        humanEndpoints.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/context/index-search", async (
            string folderId,
            string workspaceId,
            HttpContext httpContext,
            ContextSearchQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            IResult? envelopeFailure = ValidateReadQueryEnvelope(
                httpContext,
                correlationId,
                taskId,
                EventuallyConsistent,
                [folderId, workspaceId]);
            if (envelopeFailure is not null)
            {
                return envelopeFailure;
            }

            ContextIndexSearchHttpRequest? body = await ReadContextBodyAsync<ContextIndexSearchHttpRequest>(httpContext, cancellationToken).ConfigureAwait(false);
            if (body is null
                || !IsSchemaVersionV1(body.RequestSchemaVersion)
                || !string.Equals(body.QueryFamily, ContextSearchQueryHandler.QueryFamily, StringComparison.Ordinal))
            {
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "validation_error",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
            }

            ContextSearchQueryResult result = await handler.HandleAsync(
                new ContextSearchQuery(
                    folderId,
                    workspaceId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(ContextSearchQueryHandler.ActionToken),
                    correlationId,
                    taskId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext),
                    body.QueryText,
                    body.Limit,
                    body.Cursor),
                cancellationToken).ConfigureAwait(false);

            return ContextSearchToHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("SearchFolderIndexedFiles")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        // Story 10.5: read-only, metadata-only indexing-status projection for a folder (console-backing read).
        // Non-mutating, eventually_consistent, rejects Idempotency-Key.
        humanEndpoints.MapGet("/api/v1/folders/{folderId}/indexing-status", async (
            string folderId,
            HttpContext httpContext,
            FolderIndexingStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            IResult? envelopeFailure = ValidateReadQueryEnvelope(
                httpContext,
                correlationId,
                taskId,
                EventuallyConsistent,
                [folderId]);
            if (envelopeFailure is not null)
            {
                return envelopeFailure;
            }

            FolderIndexingStatusQueryResult result = await handler.HandleAsync(
                new FolderIndexingStatusQuery(
                    folderId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(ContextSearchQueryHandler.ActionToken),
                    correlationId,
                    taskId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return FolderIndexingStatusToHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("GetFolderIndexingStatus")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/branch-ref-policy", async (
            string folderId,
            HttpContext httpContext,
            BranchRefPolicyQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            if ((ValidateReadIdempotency(httpContext, correlationId, taskId)
                ?? ValidateReadFreshness(httpContext, correlationId, taskId, EventuallyConsistent)) is { } envelopeFailure)
            {
                return envelopeFailure;
            }

            BranchRefPolicyQueryResult result = await handler.HandleAsync(
                new BranchRefPolicyQuery(
                    folderId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence("read_branch_ref_policy"),
                    correlationId,
                    taskId,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("GetBranchRefPolicy")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/lifecycle-status", async (
            string folderId,
            HttpContext httpContext,
            FolderLifecycleStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");

            // The operation declares x-hexalith-read-consistency.class: eventually_consistent.
            // A caller-supplied stricter class is silently invalid; surface as 400 instead of
            // silently downgrading to eventually_consistent.
            if (FolderHttpHeaderReader.HasUnsupportedReadFreshness(httpContext, EventuallyConsistent))
            {
                return Results.Problem(
                    type: "https://hexalith.dev/errors/folders/validation_error",
                    title: "Unsupported read-consistency class.",
                    statusCode: StatusCodes.Status400BadRequest,
                    extensions: new Dictionary<string, object?>
                    {
                        ["category"] = "validation_error",
                        ["code"] = "unsupported_read_consistency",
                        ["message"] = "Operation supports eventually_consistent only.",
                        ["correlationId"] = correlationId,
                        ["taskId"] = taskId,
                        ["retryable"] = false,
                        ["clientAction"] = "no_action",
                        ["details"] = new Dictionary<string, object?>
                        {
                            ["visibility"] = "metadata_only",
                        },
                    });
            }

            FolderLifecycleStatusQueryResult result = await handler.HandleAsync(
                new FolderLifecycleStatusQuery(
                    folderId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence("read_metadata"),
                    correlationId,
                    TaskId: taskId,
                    ClientControlledTenantValues: FolderClientIdentityValues.TenantIds(httpContext),
                    ClientControlledPrincipalValues: FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToHttpResult(httpContext, result, correlationId, taskId);
        })
        .WithName("GetFolderLifecycleStatus")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/repository-bindings/{repositoryBindingId}", async (
            string folderId,
            string repositoryBindingId,
            HttpContext httpContext,
            FolderLifecycleStatusQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
            if (ValidateReadQueryEnvelope(httpContext, correlationId, taskId, EventuallyConsistent, [folderId, repositoryBindingId]) is { } envelopeFailure)
            {
                return envelopeFailure;
            }

            FolderLifecycleStatusQueryResult result = await handler.HandleAsync(
                new FolderLifecycleStatusQuery(
                    folderId,
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence("read_metadata"),
                    correlationId,
                    TaskId: taskId,
                    ClientControlledTenantValues: FolderClientIdentityValues.TenantIds(httpContext),
                    ClientControlledPrincipalValues: FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToRepositoryBindingHttpResult(httpContext, result, folderId, repositoryBindingId, correlationId, taskId);
        })
        .WithName("GetRepositoryBinding")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapGet("/api/v1/folders/{folderId}/acl", async (
            string folderId,
            HttpContext httpContext,
            ListFolderAclEntriesQueryHandler handler,
            ITenantContextAccessor tenantContext,
            IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
            CancellationToken cancellationToken)
            =>
        {
            string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
            if (ValidateReadQueryEnvelope(httpContext, correlationId, null, EventuallyConsistent, [folderId]) is { } envelopeFailure)
            {
                return envelopeFailure;
            }

            string? cursor = FolderHttpHeaderReader.ReadQuery(httpContext, "cursor");
            if (cursor is { Length: < 1 or > 256 })
            {
                return FolderProblemDetailsFactory.ForAudit(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "cursor_tampered",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null,
                    message: "Pagination cursor is malformed or tampered.",
                    evidenceSource: "folder_acl");
            }

            int limit = 1000;
            string? rawLimit = FolderHttpHeaderReader.ReadQuery(httpContext, "limit");
            if (rawLimit is not null
                && (!int.TryParse(
                        rawLimit,
                        System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out limit)
                    || limit is < 1 or > 1000))
            {
                return FolderProblemDetailsFactory.ForAudit(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "invalid_pagination",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null,
                    evidenceSource: "folder_acl");
            }

            string? filter = FolderHttpHeaderReader.ReadQuery(httpContext, "filter");
            if (filter is not null)
            {
                if (!MetadataFilterRegex.IsMatch(filter))
                {
                    return FolderProblemDetailsFactory.ForAudit(
                        StatusCodes.Status400BadRequest,
                        category: "validation_error",
                        code: "validation_error",
                        retryable: false,
                        correlationId: correlationId,
                        taskId: null,
                        message: "Filter expression does not match the canonical shape.",
                        evidenceSource: "folder_acl");
                }

                return FolderProblemDetailsFactory.ForAudit(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "filter_not_yet_supported",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null,
                    message: "Filter vocabulary is reference-pending C4.",
                    todoRef: "C4",
                    evidenceSource: "folder_acl");
            }

            ListFolderAclEntriesQueryResult result = await handler.HandleAsync(
                new ListFolderAclEntriesQuery(
                    tenantContext.AuthoritativeTenantId,
                    tenantContext.PrincipalId,
                    claimTransformEvidence.GetEvidence(ListFolderAclEntriesQueryHandler.ActionToken),
                    folderId,
                    correlationId,
                    TaskId: null,
                    FolderClientIdentityValues.TenantIds(httpContext),
                    FolderClientIdentityValues.PrincipalIds(httpContext)),
                cancellationToken).ConfigureAwait(false);

            return ToFolderAclEntryListHttpResult(httpContext, result, correlationId, cursor, limit);
        })
        .WithName("ListFolderAclEntries")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPut("/api/v1/folders/{folderId}/acl/{aclEntryId}", async (
            string folderId,
            string aclEntryId,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await UpdateFolderAclEntryAsync(
                folderId,
                aclEntryId,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("UpdateFolderAclEntry")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        humanEndpoints.MapPut("/api/v1/provider-bindings/{providerBindingRef}", async (
            string providerBindingRef,
            HttpContext httpContext,
            IEventStoreGatewayClient gateway,
            ITenantContextAccessor tenantContext,
            TimeProvider timeProvider,
            CancellationToken cancellationToken)
            => await ConfigureProviderBindingAsync(
                providerBindingRef,
                httpContext,
                gateway,
                tenantContext,
                timeProvider,
                cancellationToken).ConfigureAwait(false))
        .WithName("ConfigureProviderBinding")
        .AddEndpointFilter<FolderAuditEndpointFilter>();

        return endpoints;
    }

    private static bool IsConfidentialMutationSurface(HttpContext httpContext)
        => RouteCatalogSurfacePolicy.Surface(httpContext.User) == "ui";

    private static IResult ConfidentialMutationDenial(HttpContext httpContext)
    {
        // The opt-in v2 rehearsal owns its response and correlation normalization.
        if (Pd10V2CandidateCompatibilitySeam.IsHistoricalDispatch(httpContext))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var correlations = httpContext.Request.Headers["X-Correlation-Id"];
        string? candidate = correlations.Count == 1 ? correlations[0] : null;
        string? correlationId = PreauthorizedRequestContext.IsCandidateOpaqueIdentifier(candidate)
            ? FolderProblemDetailsFactory.SafeSegmentId(candidate, redactSensitive: true)
            : null;

        return FolderProblemDetailsFactory.ForDomain(
            StatusCodes.Status403Forbidden,
            category: "tenant_access_denied",
            code: "resource_unavailable",
            retryable: false,
            correlationId: correlationId ?? GenerateCanonicalMessageId(),
            taskId: null,
            message: "The requested resource is unavailable.");
    }

    private static async Task<IResult> ArchiveFolderAsync(
        string folderId,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsConfidentialMutationSurface(httpContext))
        {
            return ConfidentialMutationDenial(httpContext);
        }

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId: null,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        ArchiveFolderHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<ArchiveFolderHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        if (!FolderArchiveReasonCodes.IsSupported(body.ArchiveReasonCode))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_archive_reason_code",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        // A terminal idempotency replay returns the original execution message id and
        // its original result payload. Keep this request's id to distinguish that
        // replay from the first execution without trusting the cached payload's flag.
        string submissionMessageId = GenerateCanonicalMessageId();
        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: submissionMessageId,
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.ArchiveFolderCommandType,
                    Payload: JsonSerializer.SerializeToElement(body, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Gateway transport / serialization / Dapr failures must surface as a safe
            // retryable evidence-unavailable result, not a 500 with internal stack.
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        // Re-validate the gateway-returned correlation id before reflecting it into a
        // response header to avoid log/header injection via the gateway hop. Gateway-corrected
        // IDs may carry uppercase characters (UUIDs, ULIDs from upstream systems), so use the
        // broader gateway-correlation shape rather than the strict caller-side canonical shape.
        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)
                    || (submitted.ResultPayload is not null
                        && !string.IsNullOrWhiteSpace(submitted.MessageId)
                        && !string.Equals(submitted.MessageId, submissionMessageId, StringComparison.Ordinal))),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> CreateFolderAsync(
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId: null,
            workspaceId: null,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        CreateFolderHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<CreateFolderHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null || body.FolderMetadata is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        if (string.IsNullOrWhiteSpace(body.FolderMetadata.DisplayName))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        // The folder id is server-assigned (the spine request carries none) and derived
        // deterministically from tenant + idempotency key so a retry with the same key resolves
        // to the same folder stream (idempotent replay), while a different payload under the same
        // key surfaces idempotency_conflict at the aggregate. See story 8.1 DD3.
        string folderId = DeriveCreateFolderId(envelope.TenantId, idempotencyKey);

        CreateFolderGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            folderId,
            body.ParentFolderId,
            body.FolderMetadata);

        string submissionMessageId = GenerateCanonicalMessageId();
        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: submissionMessageId,
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.CreateFolderCommandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)
                    || (submitted.ResultPayload is not null
                        && !string.IsNullOrWhiteSpace(submitted.MessageId)
                        && !string.Equals(submitted.MessageId, submissionMessageId, StringComparison.Ordinal))),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    // Derives a stable, opaque, canonical folder id from the tenant and idempotency key. Length-prefixed
    // inputs prevent field-boundary collisions; the 40-hex-char body keeps the id well within the canonical
    // identifier limit and matches the lowercase canonical pattern.
    private static string DeriveCreateFolderId(string tenantId, string idempotencyKey)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(
                $"{tenantId.Length}:{tenantId}|{idempotencyKey.Length}:{idempotencyKey}"));
        return "fld-" + Convert.ToHexString(hash)[..40].ToLowerInvariant();
    }

    private static async Task<IResult> UpdateFolderAclEntryAsync(
        string folderId,
        string aclEntryId,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId: null,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        UpdateFolderAclEntryHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<UpdateFolderAclEntryHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        string? action = FolderAclContract.PermissionLevelToAction(body.PermissionLevel);
        if (!FolderAclContract.TryParseSubjectRef(body.SubjectRef, out string principalKindToken, out _, out string principalId)
            || action is null
            || body.Effect is not ("grant" or "revoke")
            || !FolderCanonicalSegmentIdentifier.IsValid(principalId))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        string derivedAclEntryId = FolderAclContract.DeriveAclEntryId(principalKindToken, principalId, body.PermissionLevel!);
        if (!string.Equals(aclEntryId, derivedAclEntryId, StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "acl_entry_id_mismatch",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "aclEntryId must match the subjectRef and permissionLevel.");
        }

        FolderAccessGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            [new FolderAccessOperationPayloadDto(principalKindToken, principalId, action)]);

        string commandType = string.Equals(body.Effect, "revoke", StringComparison.Ordinal)
            ? FoldersServerModule.RevokeFolderAccessCommandType
            : FoldersServerModule.GrantFolderAccessCommandType;

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: commandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> ConfigureProviderBindingAsync(
        string providerBindingRef,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId: null,
            workspaceId: null,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        // The provider-binding reference is the gateway aggregate id, so it must be canonical.
        if (!FolderCanonicalSegmentIdentifier.IsValid(providerBindingRef))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        ConfigureProviderBindingHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<ConfigureProviderBindingHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        if (string.IsNullOrWhiteSpace(body.ProviderFamilyRef)
            || string.IsNullOrWhiteSpace(body.NonSecretCredentialReference))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        ConfigureProviderBindingGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            providerBindingRef,
            body.ProviderFamilyRef,
            body.CapabilityProfileRef,
            body.NonSecretCredentialReference);

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: ProviderBindingActorId.Create(providerBindingRef),
                    CommandType: FoldersServerModule.ConfigureProviderBindingCommandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "provider_unavailable",
                code: "provider_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    /// <summary>Pages ordered ACL metadata using the ACL entry cursor already used on REST.</summary>
    internal static bool TryPageFolderAcl(IReadOnlyList<FolderAclEntryView> entries, string? cursor, int limit,
        out FolderAclEntryView[] page, out string? nextCursor)
    {
        int cursorIndex = -1;
        if (cursor is not null)
        {
            cursorIndex = entries.Select(static (entry, index) => (entry, index))
                .Where(item => string.Equals(item.entry.AclEntryId, cursor, StringComparison.Ordinal))
                .Select(static item => item.index).DefaultIfEmpty(-1).Single();
            if (cursorIndex < 0)
            {
                page = [];
                nextCursor = null;
                return false;
            }
        }

        int start = cursorIndex + 1;
        page = [.. entries.Skip(start).Take(limit)];
        nextCursor = start + page.Length < entries.Count ? page[^1].AclEntryId : null;
        return true;
    }

    private static IResult ToFolderAclEntryListHttpResult(
        HttpContext httpContext,
        ListFolderAclEntriesQueryResult result,
        string? correlationId,
        string? cursor,
        int limit)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case ListFolderAclEntriesQueryResultCode.Allowed:
                if (!TryPageFolderAcl(result.Entries, cursor, limit, out FolderAclEntryView[] page, out string? nextCursor))
                {
                    return FolderProblemDetailsFactory.ForAudit(
                        StatusCodes.Status400BadRequest,
                        category: "validation_error",
                        code: "cursor_tampered",
                        retryable: false,
                        correlationId: correlationId,
                        taskId: null,
                        message: "Pagination cursor is malformed or tampered.",
                        evidenceSource: "folder_acl");
                }

                if (!string.IsNullOrWhiteSpace(result.CorrelationId) && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
                {
                    httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
                }

                httpContext.Response.Headers[FreshnessHeaderName] = EventuallyConsistent;

                bool isTruncated = nextCursor is not null;
                return Results.Json(
                    new FolderAclEntryListResponse(
                        [.. page.Select(static e => new FolderAclEntryResponse(e.AclEntryId, e.SubjectRef, e.PermissionLevel, e.Effect))],
                        new PaginationMetadataResponse(
                            nextCursor,
                            limit,
                            isTruncated,
                            isTruncated ? "result_count_limit" : null),
                        new FreshnessMetadataResponse(
                            EventuallyConsistent,
                            result.Freshness.ObservedAt,
                            result.Freshness.ProjectionWatermark,
                            result.Freshness.Stale)),
                    FoldersServerJsonOptions.Response);

            case ListFolderAclEntriesQueryResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null);

            case ListFolderAclEntriesQueryResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null);

            case ListFolderAclEntriesQueryResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: null);

            case ListFolderAclEntriesQueryResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: null);

            case ListFolderAclEntriesQueryResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: null);

            case ListFolderAclEntriesQueryResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null);
        }
    }

    private static async Task<IResult> CreateRepositoryBackedFolderAsync(
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId: null,
            workspaceId: null,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        CreateRepositoryBackedFolderHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<CreateRepositoryBackedFolderHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        ConfidentialEventWriteBoundary confidentialBoundary = httpContext.RequestServices
            .GetRequiredService<ConfidentialEventWriteBoundary>();
        ConfidentialOperationPolicySnapshot confidentialPolicy = confidentialBoundary.ResolvePolicy(envelope.TenantId);
        bool allowConfidentialBranchRef = confidentialPolicy.IsPolicyValid
            && confidentialPolicy.IsConfidentialModeActive
            && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.BranchRef);

        if (!IsValidRepositoryBackedRequest(body, allowConfidentialBranchRef)
            || string.Equals(body.FolderId, envelope.TenantId, StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        IResult? confidentialRefusal = await httpContext.RequestServices
            .GetRequiredService<ConfidentialOperationPreAdmissionGate>()
            .EnforceForBindingOrProblemAsync(
                envelope.TenantId,
                FoldersServerModule.CreateRepositoryBackedFolderCommandType,
                body.ProviderBindingRef,
                correlationId,
                taskId,
                cancellationToken).ConfigureAwait(false);
        if (confidentialRefusal is not null)
        {
            return confidentialRefusal;
        }

        BranchRefPolicyHttpRequest effectiveBranchPolicy = body.BranchRefPolicy!;
        if (allowConfidentialBranchRef)
        {
            if (!TryTokenizeBranchRefPolicy(
                confidentialBoundary,
                envelope.TenantId,
                effectiveBranchPolicy,
                correlationId,
                taskId,
                out effectiveBranchPolicy,
                out IResult? tokenFailure))
            {
                return tokenFailure!;
            }
        }

        CreateRepositoryBackedFolderGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            body.FolderId,
            effectiveBranchPolicy.RepositoryBindingId,
            body.ProviderBindingRef,
            body.RepositoryProfileRef,
            body.FolderMetadata,
            effectiveBranchPolicy,
            CredentialScopeClass: "provider_binding");

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: body.FolderId!,
                    CommandType: FoldersServerModule.CreateRepositoryBackedFolderCommandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> BindRepositoryAsync(
        string folderId,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId: null,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        BindRepositoryHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<BindRepositoryHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        ConfidentialEventWriteBoundary confidentialBoundary = httpContext.RequestServices
            .GetRequiredService<ConfidentialEventWriteBoundary>();
        ConfidentialOperationPolicySnapshot confidentialPolicy = confidentialBoundary.ResolvePolicy(envelope.TenantId);
        bool allowConfidentialRepo = confidentialPolicy.IsPolicyValid
            && confidentialPolicy.IsConfidentialModeActive
            && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.RepositoryName);
        bool allowConfidentialBranchRef = confidentialPolicy.IsPolicyValid
            && confidentialPolicy.IsConfidentialModeActive
            && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.BranchRef);

        if (!IsValidBindRepositoryRequest(body, allowConfidentialRepo, allowConfidentialBranchRef))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        IResult? confidentialRefusal = await httpContext.RequestServices
            .GetRequiredService<ConfidentialOperationPreAdmissionGate>()
            .EnforceForBindingOrProblemAsync(
                envelope.TenantId,
                FoldersServerModule.BindRepositoryCommandType,
                body.ProviderBindingRef,
                correlationId,
                taskId,
                cancellationToken).ConfigureAwait(false);
        if (confidentialRefusal is not null)
        {
            return confidentialRefusal;
        }

        BindRepositoryHttpRequest effectiveBody = body;
        if (allowConfidentialRepo)
        {
            if (!confidentialBoundary.TryTokenizeOrVerifyField(
                envelope.TenantId,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                effectiveBody.ExternalRepositoryRef,
                out string tokenizedRepoRef,
                out ConfidentialEventWriteOutcome repoOutcome))
            {
                return ConfidentialEventWriteBoundary.ToWithheldProblem(repoOutcome, correlationId, taskId);
            }

            effectiveBody = effectiveBody with { ExternalRepositoryRef = tokenizedRepoRef };
        }

        if (allowConfidentialBranchRef && effectiveBody.BranchRefPolicy is not null)
        {
            if (!TryTokenizeBranchRefPolicy(
                confidentialBoundary,
                envelope.TenantId,
                effectiveBody.BranchRefPolicy,
                correlationId,
                taskId,
                out BranchRefPolicyHttpRequest tokenizedBranchPolicy,
                out IResult? branchFailure))
            {
                return branchFailure!;
            }

            effectiveBody = effectiveBody with { BranchRefPolicy = tokenizedBranchPolicy };
        }

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.BindRepositoryCommandType,
                    Payload: JsonSerializer.SerializeToElement(effectiveBody, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> ConfigureBranchRefPolicyAsync(
        string folderId,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId: null,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        BranchRefPolicyHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<BranchRefPolicyHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        ConfidentialEventWriteBoundary confidentialBoundary = httpContext.RequestServices
            .GetRequiredService<ConfidentialEventWriteBoundary>();
        ConfidentialOperationPolicySnapshot confidentialPolicy = confidentialBoundary.ResolvePolicy(envelope.TenantId);
        bool allowConfidentialBranchRef = confidentialPolicy.IsPolicyValid
            && confidentialPolicy.IsConfidentialModeActive
            && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.BranchRef);

        if (!IsValidBranchRefPolicy(body, allowConfidentialBranchRef))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        IResult? confidentialRefusal = await httpContext.RequestServices
            .GetRequiredService<ConfidentialOperationPreAdmissionGate>()
            .EnforceForFolderOrProblemAsync(
                envelope.TenantId,
                FoldersServerModule.ConfigureBranchRefPolicyCommandType,
                folderId,
                correlationId,
                taskId,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        if (confidentialRefusal is not null)
        {
            return confidentialRefusal;
        }

        BranchRefPolicyHttpRequest effectiveBody = body;
        if (allowConfidentialBranchRef)
        {
            if (!TryTokenizeBranchRefPolicy(
                confidentialBoundary,
                envelope.TenantId,
                effectiveBody,
                correlationId,
                taskId,
                out effectiveBody,
                out IResult? branchFailure))
            {
                return branchFailure!;
            }
        }

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.ConfigureBranchRefPolicyCommandType,
                    Payload: JsonSerializer.SerializeToElement(effectiveBody, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> PrepareWorkspaceAsync(
        string folderId,
        string workspaceId,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        PrepareWorkspaceHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<PrepareWorkspaceHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        if (!IsValidPrepareWorkspaceRequest(body))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        IResult? confidentialRefusal = await httpContext.RequestServices
            .GetRequiredService<ConfidentialOperationPreAdmissionGate>()
            .EnforceForFolderOrProblemAsync(
                envelope.TenantId,
                FoldersServerModule.PrepareWorkspaceCommandType,
                folderId,
                correlationId,
                taskId,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        if (confidentialRefusal is not null)
        {
            return confidentialRefusal;
        }

        PrepareWorkspaceGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            workspaceId,
            body.RepositoryBindingId,
            body.BranchRefPolicyRef,
            body.WorkspacePolicyRef,
            taskId);

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.PrepareWorkspaceCommandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> LockWorkspaceAsync(
        string folderId,
        string workspaceId,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        LockWorkspaceHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<LockWorkspaceHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        if (!IsValidLockWorkspaceRequest(body))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        LockWorkspaceGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            workspaceId,
            body.LockIntent,
            body.RequestedLeaseSeconds,
            taskId);

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.LockWorkspaceCommandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> ReleaseWorkspaceLockAsync(
        string folderId,
        string workspaceId,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        ReleaseWorkspaceLockHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<ReleaseWorkspaceLockHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (body is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (!string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_request_schema_version",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "requestSchemaVersion must be exactly v1.");
        }

        if (!IsValidReleaseWorkspaceLockRequest(body))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        ReleaseWorkspaceLockGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            workspaceId,
            body.LockId,
            body.LockOwnershipProof,
            body.ReleaseReasonCode,
            taskId);

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.ReleaseWorkspaceLockCommandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> FileMutationAsync(
        string folderId,
        string workspaceId,
        string expectedFileOperationKind,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // Content and its upload receipt can be persisted before the Gateway is called.
        if (!IsConfidentialMutationSurface(httpContext))
        {
            return ConfidentialMutationDenial(httpContext);
        }

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        bool native = httpContext.Items.ContainsKey("Folders:NativeRequest");
        IResult Problem(string code) => FileProblem(code, correlationId, taskId, native);

        FileMutationHttpRequest? body;
        byte[]? streamedBytes;
        try
        {
            (body, streamedBytes) = await ReadFileMutationBodyAsync(httpContext.Request, cancellationToken).ConfigureAwait(false);
        }
        catch (WorkspaceContentPolicyException exception)
        {
            return Problem(exception.Code);
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or FormatException or ArgumentException)
        {
            return Problem("validation_error");
        }

        if (body is null
            || !string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal)
            || !string.Equals(body.FileOperationKind, expectedFileOperationKind, StringComparison.Ordinal))
        {
            return Problem("validation_error");
        }

        ConfidentialOperationPreAdmissionGate confidentialGate = httpContext.RequestServices
            .GetRequiredService<ConfidentialOperationPreAdmissionGate>();
        string? configuredProtectionMode = httpContext.RequestServices
            .GetService<IConfiguration>()?["Folders:WorkspaceFilePolicy:ProtectionMode"];
        bool allowConfidentialFilePath = confidentialGate.IsFilePathConfidential(envelope.TenantId, configuredProtectionMode);

        FileMutationTransportValidation validation = ValidateFileMutationRequest(body, streamedBytes, allowConfidentialFilePath);
        if (!validation.IsAccepted)
        {
            if (validation.Result == FileMutationRequestValidationResult.InputLimitExceeded)
                httpContext.Response.Headers["X-Hexalith-Retry-Transport"] = "stream";
            return Problem(validation.Result switch
            {
                FileMutationRequestValidationResult.PathValidationFailed => "path_validation_failed",
                FileMutationRequestValidationResult.ContentLimitExceeded => "file_content_limit_exceeded",
                FileMutationRequestValidationResult.InputLimitExceeded => "d9_inline_limit_exceeded",
                _ => "content_evidence_invalid",
            });
        }
        if (native
            && (body.TransportOperation != "PutFileInline" || streamedBytes is not null || body.ByteLength is null or < 0 or > 262144))
            return Problem("content_evidence_invalid");
        string? receiptId = null;
        PathMetadataHttpRequest effectivePathMetadata = body.PathMetadata!;
        try
        {
            if (body.ExpectedLockFence is null or <= 0 || body.ExpectedFileVersion is null or < 0)
                return Problem("content_evidence_invalid");
            httpContext.Items[WorkspaceContentAuthority.ActionItem] = "mutate_files";
            httpContext.Items[WorkspaceContentAuthority.TaskItem] = taskId;
            httpContext.Items["Folders:ContentExpectedFence"] = body.ExpectedLockFence.Value;
            var scope = new ContentScope(envelope.TenantId, "folders", folderId, workspaceId);
            var authority = httpContext.RequestServices.GetRequiredService<IContentAuthority>();
            httpContext.Items[WorkspaceContentAuthority.DeferConfidentialCheckItem] = true;
            try
            {
                await authority.AuthorizeAsync(httpContext.User, scope, ContentOperation.Read, scope, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                httpContext.Items.Remove(WorkspaceContentAuthority.DeferConfidentialCheckItem);
            }
            var policySource = httpContext.RequestServices.GetRequiredService<Hexalith.Folders.Queries.FileContext.IWorkspaceFilePolicySource>();
            var policy = policySource.Capture();
            allowConfidentialFilePath = confidentialGate.IsFilePathConfidential(envelope.TenantId, policy.ProtectionMode);
            var path = new PathMetadata(body.PathMetadata!.NormalizedPath!, body.PathMetadata.DisplayName!,
                body.PathMetadata.PathPolicyClass!, body.PathMetadata.UnicodeNormalization!);
            bool isAlreadyTokenizedConfidentialPath = ConfidentialCorrelationToken.TryParse(path.NormalizedPath, out _)
                && path.PathPolicyClass is "content_allowed" or "metadata_only"
                && allowConfidentialFilePath;
            if (!isAlreadyTokenizedConfidentialPath)
            {
                string pathClassification = allowConfidentialFilePath
                    ? policy.ClassifyHistoricalEvidence(new PathMetadata(
                        path.NormalizedPath.Normalize(System.Text.NormalizationForm.FormC),
                        path.DisplayName.Normalize(System.Text.NormalizationForm.FormC),
                        path.PathPolicyClass,
                        path.UnicodeNormalization))
                    : policy.Classify(path);
                if (pathClassification is "excluded" or "restricted")
                {
                    return Problem("resource_unavailable");
                }
            }

            if (await confidentialGate
                .EnforceForFolderOrProblemAsync(
                    envelope.TenantId,
                    FoldersServerModule.MutateFilesCommandType,
                    folderId,
                    correlationId,
                    taskId,
                    native,
                    workspaceFilePolicyProtectionMode: policy.ProtectionMode,
                    cancellationToken: cancellationToken).ConfigureAwait(false) is { } confidentialProblem)
            {
                return confidentialProblem;
            }

            ConfidentialEventWriteBoundary confidentialBoundary = httpContext.RequestServices
                .GetRequiredService<ConfidentialEventWriteBoundary>();
            ConfidentialOperationPolicySnapshot confidentialPolicy = confidentialBoundary.ResolvePolicy(envelope.TenantId);
            bool pathConfidential = string.Equals(policy.ProtectionMode, ConfidentialOperationPolicySnapshot.ConfidentialCleartextRequiredProtectionMode, StringComparison.Ordinal)
                || (confidentialPolicy.IsPolicyValid
                    && confidentialPolicy.IsConfidentialModeActive
                    && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.FilePath));
            PathMetadata effectivePath = path;
            if (pathConfidential)
            {
                if (!confidentialBoundary.TryTokenizeOrVerifyField(
                    envelope.TenantId,
                    ConfidentialOperationalFieldCatalog.FilePath,
                    path.NormalizedPath,
                    out string tokenizedPath,
                    out ConfidentialEventWriteOutcome pathOutcome))
                {
                    return ConfidentialEventWriteBoundary.ToWithheldProblem(pathOutcome, correlationId, taskId);
                }

                effectivePath = new PathMetadata(tokenizedPath, tokenizedPath, path.PathPolicyClass, "NFC");
                effectivePathMetadata = new PathMetadataHttpRequest(tokenizedPath, tokenizedPath, body.PathMetadata.PathPolicyClass, "NFC");
            }

            var evidence = await httpContext.RequestServices.GetRequiredService<IWorkspacePathPolicyEvidenceProvider>()
                .GetEvidenceAsync(new(envelope.TenantId, folderId, workspaceId, taskId, body.OperationId!,
                    WorkspacePathPolicyValidator.ComputePathMetadataDigest(effectivePath), effectivePath.PathPolicyClass)
                { PathMetadata = effectivePath }, cancellationToken).ConfigureAwait(false);
            if (evidence.Decision != WorkspacePathPolicyEvidenceDecision.NoEscape)
                return Problem(evidence.Decision switch
                {
                    WorkspacePathPolicyEvidenceDecision.Unavailable => "file_policy_unavailable",
                    WorkspacePathPolicyEvidenceDecision.CaseCollision => "path_validation_failed",
                    _ => "resource_unavailable",
                });
            await authority.AuthorizeAsync(httpContext.User, scope, ContentOperation.Read, scope, cancellationToken).ConfigureAwait(false);
            if (!policySource.IsCurrent(policy)) return Problem("file_policy_unavailable");
            WorkspaceContentBinding? replay = authority is WorkspaceContentAuthority owner
                ? await owner.ValidateIngressAsync(scope, taskId, body.OperationId!, body.FileOperationKind!, effectivePath,
                    body.ContentHashReference, body.ByteLength, validation.MediaType, body.ExpectedLockFence.Value,
                    body.ExpectedFileVersion.Value, body.OwnerFileId, cancellationToken).ConfigureAwait(false) : null;
            var store = httpContext.RequestServices.GetRequiredService<IAuthoritativeContentStore>();
            if (body.FileOperationKind is "add" or "change")
            {
                ContentReceipt receipt;
                if (replay?.ReceiptId is { } replayReceipt)
                    // Accepted source evidence is immutable. Replay needs current authorization/policy,
                    // not a new upload lease or physically retained bytes for a suppressed receipt.
                    receipt = new(replayReceipt, replay.ContentHashReference![8..], replay.ByteLength!.Value, replay.MediaType!, replay.TaskId);
                else
                {
                    byte[] bytes = validation.Bytes!;
                    using var content = new MemoryStream(bytes, writable: false);
                    receipt = await store.UploadAsync(httpContext.User,
                        new ContentUploadRequest(scope, taskId, body.ContentHashReference![8..], bytes.LongLength, validation.MediaType!, body.OperationId) { LeaseFence = body.ExpectedLockFence },
                        content, cancellationToken).ConfigureAwait(false);
                }
                if ("hashref_" + receipt.Sha256 != body.ContentHashReference || receipt.ByteLength != body.ByteLength || receipt.MediaType != validation.MediaType)
                    return Problem("content_evidence_invalid");
                receiptId = receipt.Id;
            }
            if (!policySource.IsCurrent(policy)) return Problem("file_policy_unavailable");
        }
        catch (WorkspaceContentPolicyException exception) { return Problem(exception.Code); }
        catch (UnauthorizedAccessException) { return Problem("resource_unavailable"); }
        catch (ContentConflictException) { return Problem("concurrency_conflict"); }
        catch (ArgumentException) { return Problem("content_evidence_invalid"); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return Problem("file_policy_unavailable"); }

        FileMutationGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            workspaceId,
            body.OperationId,
            body.FileOperationKind,
            body.TransportOperation,
            effectivePathMetadata,
            body.ContentHashReference,
            body.ByteLength,
            validation.MediaType,
            validation.TransportEvidenceKind,
            validation.ObservedByteLength,
            taskId)
        {
            AcceptedSdkKey = idempotencyKey,
            ContentReceiptId = receiptId,
            ExpectedFileVersion = body.ExpectedFileVersion,
            ExpectedLockFence = body.ExpectedLockFence,
            OwnerFileId = body.OwnerFileId,
        };

        string contentCommandId = GenerateCanonicalMessageId();
        SubmitCommandResponse submitted;
        try
        {
            var submission = new SubmitCommandRequest(
                    MessageId: contentCommandId,
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.MutateFilesCommandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey);
            if (native)
                httpContext.Items[WorkspaceNativeEndpoints.AuthorizedSubmissionItem] = submission;
            submitted = await gateway.SubmitCommandAsync(submission, cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            if (ex.ReasonCode == "folder-command-rejected")
            {
                try
                {
                    var retained = await httpContext.RequestServices.GetRequiredService<WorkspaceContentRejectionReader>()
                        .ReadAsync(new(envelope.TenantId, "folders", folderId, workspaceId), correlationId, taskId, cancellationToken).ConfigureAwait(false);
                    if (retained is { } code) return ContentDomainProblem(code, correlationId, taskId, native);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (UnauthorizedAccessException) { return Problem("resource_unavailable"); }
                catch (Exception exception)
                {
                    httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(FoldersDomainServiceEndpoints))
                        .LogWarning("File mutation rejection lookup failed. FailureType={FailureType}.", exception.GetType().Name);
                }
                return Problem("validation_error");
            }
            if (ex.StatusCode is 403 or 404) return Problem("resource_unavailable");
            if (ex.StatusCode == 503 && SafeGatewayReasonCode(ex.ReasonCode) != "idempotency_admission_unavailable")
            {
                return Problem("file_policy_unavailable");
            }
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> CommitWorkspaceAsync(
        string folderId,
        string workspaceId,
        HttpContext httpContext,
        IEventStoreGatewayClient gateway,
        ITenantContextAccessor tenantContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        IResult? envelopeFailure = ValidateMutationEnvelope(
            httpContext,
            tenantContext,
            folderId,
            workspaceId,
            out MutationCommandEnvelope envelope);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        string idempotencyKey = envelope.IdempotencyKey;
        string correlationId = envelope.CorrelationId;
        string taskId = envelope.TaskId;

        CommitWorkspaceHttpRequest? body;
        try
        {
            body = await httpContext.Request
                .ReadFromJsonAsync<CommitWorkspaceHttpRequest>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        ConfidentialEventWriteBoundary confidentialBoundary = httpContext.RequestServices
            .GetRequiredService<ConfidentialEventWriteBoundary>();
        ConfidentialOperationPolicySnapshot confidentialPolicy = confidentialBoundary.ResolvePolicy(envelope.TenantId);
        bool allowConfidentialBranch = confidentialPolicy.IsPolicyValid
            && confidentialPolicy.IsConfidentialModeActive
            && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.BranchRef);
        bool allowConfidentialPath = confidentialPolicy.IsPolicyValid
            && confidentialPolicy.IsConfidentialModeActive
            && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.FilePath);
        bool allowConfidentialMessage = confidentialPolicy.IsPolicyValid
            && confidentialPolicy.IsConfidentialModeActive
            && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.CommitMessage);

        if (!IsValidCommitWorkspaceRequest(body, taskId, allowConfidentialBranch, allowConfidentialPath, allowConfidentialMessage))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        IResult? confidentialRefusal = await httpContext.RequestServices
            .GetRequiredService<ConfidentialOperationPreAdmissionGate>()
            .EnforceForFolderOrProblemAsync(
                envelope.TenantId,
                FoldersServerModule.CommitWorkspaceCommandType,
                folderId,
                correlationId,
                taskId,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        if (confidentialRefusal is not null)
        {
            return confidentialRefusal;
        }

        string? effectiveBranchRefTarget = body!.BranchRefTarget;
        if (allowConfidentialBranch)
        {
            if (!confidentialBoundary.TryTokenizeOrVerifyField(
                envelope.TenantId,
                ConfidentialOperationalFieldCatalog.BranchRef,
                effectiveBranchRefTarget,
                out string tokenizedBranch,
                out ConfidentialEventWriteOutcome branchOutcome))
            {
                return ConfidentialEventWriteBoundary.ToWithheldProblem(branchOutcome, correlationId, taskId);
            }

            effectiveBranchRefTarget = tokenizedBranch;
        }

        string? effectiveChangedPathDigest = body.ChangedPathMetadataDigest;
        if (allowConfidentialPath)
        {
            if (!confidentialBoundary.TryTokenizeOrVerifyField(
                envelope.TenantId,
                ConfidentialOperationalFieldCatalog.FilePath,
                effectiveChangedPathDigest,
                out string tokenizedPath,
                out ConfidentialEventWriteOutcome pathOutcome))
            {
                return ConfidentialEventWriteBoundary.ToWithheldProblem(pathOutcome, correlationId, taskId);
            }

            effectiveChangedPathDigest = tokenizedPath;
        }

        string? effectiveCommitMessage = body.CommitMessageClassification;
        if (allowConfidentialMessage)
        {
            if (!confidentialBoundary.TryTokenizeOrVerifyField(
                envelope.TenantId,
                ConfidentialOperationalFieldCatalog.CommitMessage,
                effectiveCommitMessage,
                out string tokenizedMessage,
                out ConfidentialEventWriteOutcome messageOutcome))
            {
                return ConfidentialEventWriteBoundary.ToWithheldProblem(messageOutcome, correlationId, taskId);
            }

            effectiveCommitMessage = tokenizedMessage;
        }

        CommitWorkspaceGatewayPayload gatewayPayload = new(
            body.RequestSchemaVersion,
            workspaceId,
            body.OperationId,
            body.TaskId,
            effectiveBranchRefTarget,
            effectiveChangedPathDigest,
            body.AuthorMetadataReference,
            effectiveCommitMessage,
            body.AuditMetadataKeys);

        SubmitCommandResponse submitted;
        try
        {
            submitted = await gateway.SubmitCommandAsync(
                new SubmitCommandRequest(
                    MessageId: GenerateCanonicalMessageId(),
                    Tenant: envelope.TenantId,
                    Domain: FoldersServerModule.DomainName,
                    AggregateId: folderId,
                    CommandType: FoldersServerModule.CommitWorkspaceCommandType,
                    Payload: JsonSerializer.SerializeToElement(gatewayPayload, GatewayPayloadJsonOptions),
                    CorrelationId: correlationId,
                    Extensions: new Dictionary<string, string>
                    {
                        ["taskId"] = taskId,
                    },
                    IdempotencyKey: idempotencyKey),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EventStoreGatewayException ex)
        {
            return ToArchiveGatewayProblem(ex, correlationId, taskId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: taskId);
        }

        string acceptedCorrelationId = !string.IsNullOrWhiteSpace(submitted.CorrelationId)
            && IsSafeGatewayCorrelationId(submitted.CorrelationId)
            ? submitted.CorrelationId
            : correlationId;

        httpContext.Response.Headers["X-Correlation-Id"] = acceptedCorrelationId;
        httpContext.Response.Headers["X-Hexalith-Task-Id"] = taskId;

        IResult? outcomeProblem = ProviderOutcomeProblem(submitted.ResultPayload, acceptedCorrelationId, taskId);
        if (outcomeProblem is not null)
        {
            return outcomeProblem;
        }

        return Results.Json(
            new AcceptedCommandResponse(
                timeProvider.GetUtcNow(),
                acceptedCorrelationId,
                taskId,
                "accepted",
                IdempotentReplay: IsIdempotentReplay(submitted.ResultPayload)),
            FoldersServerJsonOptions.Response,
            statusCode: StatusCodes.Status202Accepted);
    }

    private static bool IsValidRepositoryBackedRequest(
        CreateRepositoryBackedFolderHttpRequest? body,
        bool allowConfidentialBranchRef = false)
        => body is not null
        && FolderCanonicalSegmentIdentifier.IsValid(body.FolderId)
        && !string.Equals(body.FolderId, FolderStreamName.ReservedOrganizationPermissionScope, StringComparison.Ordinal)
        && !ProviderBindingActorId.IsReserved(body.FolderId)
        && FolderCanonicalSegmentIdentifier.IsValid(body.ProviderBindingRef)
        && FolderCanonicalSegmentIdentifier.IsValid(body.RepositoryProfileRef)
        && IsValidFolderMetadata(body.FolderMetadata)
        && IsValidBranchRefPolicy(body.BranchRefPolicy, allowConfidentialBranchRef);

    private static bool IsValidBindRepositoryRequest(
        BindRepositoryHttpRequest? body,
        bool allowConfidentialRepo = false,
        bool allowConfidentialBranchRef = false)
        => body is not null
        && FolderCanonicalSegmentIdentifier.IsValid(body.ProviderBindingRef)
        && (allowConfidentialRepo
            ? IsBoundedConfidentialInput(body.ExternalRepositoryRef)
            : FolderCanonicalSegmentIdentifier.IsValid(body.ExternalRepositoryRef))
        && IsValidBranchRefPolicy(body.BranchRefPolicy, allowConfidentialBranchRef);

    private static bool IsValidPrepareWorkspaceRequest(PrepareWorkspaceHttpRequest? body)
        => body is not null
        && FolderCanonicalSegmentIdentifier.IsValid(body.RepositoryBindingId)
        && FolderCanonicalSegmentIdentifier.IsValid(body.BranchRefPolicyRef)
        && FolderCanonicalSegmentIdentifier.IsValid(body.WorkspacePolicyRef);

    private static bool IsValidLockWorkspaceRequest(LockWorkspaceHttpRequest? body)
        => body is not null
        && string.Equals(body.LockIntent, "exclusive_write", StringComparison.Ordinal)
        && body.RequestedLeaseSeconds is >= 1 and <= 86400;

    private static bool IsValidReleaseWorkspaceLockRequest(ReleaseWorkspaceLockHttpRequest? body)
        => body is not null
        && FolderCanonicalSegmentIdentifier.IsValid(body.LockId)
        && FolderCanonicalSegmentIdentifier.IsValid(body.LockOwnershipProof)
        && body.ReleaseReasonCode is "caller_completed"
            or "caller_abandoned"
            or "operator_requested"
            or "authorization_revoked"
            or "task_cancelled"
            or "lock_revoked";

    private static bool IsValidCommitWorkspaceRequest(
        CommitWorkspaceHttpRequest? body,
        string taskId,
        bool allowConfidentialBranch = false,
        bool allowConfidentialPath = false,
        bool allowConfidentialMessage = false)
        => body is not null
        && string.Equals(body.RequestSchemaVersion, "v1", StringComparison.Ordinal)
        && FolderCanonicalSegmentIdentifier.IsValid(body.OperationId)
        && string.Equals(body.TaskId, taskId, StringComparison.Ordinal)
        && IsCommitAuthorMetadataReference(body.AuthorMetadataReference)
        && (allowConfidentialBranch ? IsBoundedConfidentialInput(body.BranchRefTarget) : IsCommitBranchRefTarget(body.BranchRefTarget))
        && (allowConfidentialPath ? IsBoundedConfidentialInput(body.ChangedPathMetadataDigest) : IsCommitChangedPathMetadataDigest(body.ChangedPathMetadataDigest))
        && (allowConfidentialMessage ? IsBoundedConfidentialInput(body.CommitMessageClassification) : IsCommitMessageClassification(body.CommitMessageClassification))
        && body.AuditMetadataKeys is not null
        && body.AuditMetadataKeys.Count is >= 1 and <= 24
        && body.AuditMetadataKeys.Distinct(StringComparer.Ordinal).Count() == body.AuditMetadataKeys.Count
        && body.AuditMetadataKeys.All(IsCommitMessageClassification);

    private static bool IsCommitAuthorMetadataReference(string? value)
        => !string.IsNullOrWhiteSpace(value)
        && value.Length is >= 16 and <= FoldersServerModule.MaxCanonicalIdentifierLength
        && CommitAuthorMetadataReferenceRegex.IsMatch(value);

    private static bool IsCommitBranchRefTarget(string? value)
        => ConfidentialCorrelationToken.TryParse(value, out _)
        || (!string.IsNullOrWhiteSpace(value)
            && value.Length is >= 16 and <= FoldersServerModule.MaxCanonicalIdentifierLength
            && CommitBranchRefTargetRegex.IsMatch(value));

    private static bool IsCommitChangedPathMetadataDigest(string? value)
        => ConfidentialCorrelationToken.TryParse(value, out _)
        || (!string.IsNullOrWhiteSpace(value)
            && value.Length is >= 16 and <= FoldersServerModule.MaxCanonicalIdentifierLength
            && CommitChangedPathMetadataDigestRegex.IsMatch(value));

    /// <summary>Checks the legacy classification token grammar used by commit ingress.</summary>
    internal static bool IsCommitMessageClassification(string? value)
        => ConfidentialCorrelationToken.TryParse(value, out _)
        || (!string.IsNullOrWhiteSpace(value)
            && value.Length <= 80
            && CommitMessageClassificationRegex.IsMatch(value));

    internal static string GenerateCanonicalMessageId()
        => UniqueIdHelper.GenerateSortableUniqueStringId().ToLowerInvariant();

    private static FileMutationTransportValidation ValidateFileMutationRequest(
        FileMutationHttpRequest? body,
        byte[]? streamedBytes,
        bool allowConfidentialUnicodePath = false)
    {
        if (body is null
            || !FolderCanonicalSegmentIdentifier.IsValid(body.OperationId)
            || body.PathMetadata is null)
        {
            return FileMutationTransportValidation.Rejected(body?.PathMetadata is null
                ? FileMutationRequestValidationResult.PathValidationFailed
                : FileMutationRequestValidationResult.ValidationFailed);
        }

        PathMetadata candidatePath = new(
            body.PathMetadata.NormalizedPath ?? string.Empty,
            body.PathMetadata.DisplayName ?? string.Empty,
            body.PathMetadata.PathPolicyClass ?? string.Empty,
            body.PathMetadata.UnicodeNormalization ?? string.Empty);
        WorkspacePathPolicyResult pathPolicy = WorkspacePathPolicyValidator.Validate(candidatePath);
        if (!pathPolicy.IsAccepted
            && !(allowConfidentialUnicodePath && IsValidConfidentialUnicodePath(candidatePath)))
        {
            return FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.PathValidationFailed);
        }

        return body.FileOperationKind switch
        {
            "add" or "change" when streamedBytes is null && body.TransportOperation == "PutFileInline" => ValidateInlineContent(body),
            "add" or "change" when streamedBytes is not null && body.TransportOperation == "PutFileStream" => ValidateStreamContent(body, streamedBytes),
            "remove" => string.Equals(body.TransportOperation, "metadataOnlyRemoval", StringComparison.Ordinal)
                && streamedBytes is null
                && body.ContentHashReference is null
                && body.ByteLength is null
                && body.InlineContent is null
                && body.StreamDescriptor is null
                    ? FileMutationTransportValidation.Accepted(null, null, null)
                    : FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ValidationFailed),
            _ => FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ValidationFailed),
        };
    }

    private static bool IsValidConfidentialUnicodePath(PathMetadata metadata)
    {
        if (!string.Equals(metadata.UnicodeNormalization, "NFC", StringComparison.Ordinal)
            || metadata.PathPolicyClass is not ("content_allowed" or "metadata_only")
            || string.IsNullOrWhiteSpace(metadata.NormalizedPath)
            || metadata.NormalizedPath.Length > 500
            || string.IsNullOrWhiteSpace(metadata.DisplayName)
            || metadata.DisplayName.Length > 128
            || metadata.NormalizedPath.StartsWith('/')
            || metadata.NormalizedPath.EndsWith('/')
            || metadata.NormalizedPath.Contains('\\', StringComparison.Ordinal)
            || metadata.DisplayName.Contains('/', StringComparison.Ordinal)
            || metadata.DisplayName.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            _ = metadata.NormalizedPath.Normalize(System.Text.NormalizationForm.FormC);
            _ = metadata.DisplayName.Normalize(System.Text.NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (metadata.NormalizedPath.Any(static c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
            || metadata.DisplayName.Any(static c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
        {
            return false;
        }

        foreach (string segment in metadata.NormalizedPath.Split('/'))
        {
            if (string.IsNullOrEmpty(segment)
                || string.Equals(segment, ".", StringComparison.Ordinal)
                || string.Equals(segment, "..", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static FileMutationTransportValidation ValidateInlineContent(FileMutationHttpRequest body)
    {
        if (body.InlineContent is null || body.StreamDescriptor is not null)
        {
            return FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ValidationFailed);
        }

        JsonElement inline = body.InlineContent.Value;
        if (inline.ValueKind != JsonValueKind.Object
            || !TryGetStringProperty(inline, "mediaType", out string? mediaType)
            || !IsValidMediaType(mediaType)
            || !TryGetStringProperty(inline, "contentBytes", out string? contentBytes)
            || contentBytes is null
            || HasWhitespace(contentBytes))
        {
            return FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ValidationFailed);
        }

        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(contentBytes);
        }
        catch (FormatException)
        {
            return FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ValidationFailed);
        }

        if (decoded.LongLength > 1048576)
            return FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ContentLimitExceeded);
        if (decoded.LongLength > InlineContentByteLimit)
            return FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.InputLimitExceeded);
        return ValidateObservedFileContent(body, decoded, mediaType!, "inline_decoded");
    }

    private static FileMutationTransportValidation ValidateStreamContent(FileMutationHttpRequest body, byte[] streamedBytes)
    {
        if (body.StreamDescriptor is null || body.InlineContent is not null)
        {
            return FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ValidationFailed);
        }

        JsonElement stream = body.StreamDescriptor.Value;
        if (stream.ValueKind != JsonValueKind.Object
            || !TryGetStringProperty(stream, "mediaType", out string? mediaType)
            || !IsValidMediaType(mediaType)
            || !TryGetInt64Property(stream, "declaredLength", out long declaredLength)
            || declaredLength < StreamContentMinimumBytes
            || declaredLength != body.ByteLength
            || streamedBytes.LongLength != declaredLength
            || stream.TryGetProperty("observedLength", out _) && (!TryGetInt64Property(stream, "observedLength", out long observedLength)
                || observedLength != streamedBytes.LongLength)
            || stream.TryGetProperty("observedContentHashReference", out _) && (!TryGetStringProperty(stream, "observedContentHashReference", out string? observedHash)
                || observedHash != body.ContentHashReference))
        {
            return FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ValidationFailed);
        }

        return ValidateObservedFileContent(body, streamedBytes, mediaType!, "stream_observed");
    }

    private static FileMutationTransportValidation ValidateObservedFileContent(FileMutationHttpRequest body, byte[] bytes, string mediaType, string evidenceKind)
        => bytes.LongLength == body.ByteLength
            && "hashref_" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) == body.ContentHashReference
            ? FileMutationTransportValidation.Accepted(mediaType, evidenceKind, bytes.LongLength) with { Bytes = bytes }
            : FileMutationTransportValidation.Rejected(FileMutationRequestValidationResult.ValidationFailed);

    private static bool TryGetStringProperty(JsonElement element, string propertyName, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(propertyName, out JsonElement property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString();
        return value is not null;
    }

    private static bool TryGetInt64Property(JsonElement element, string propertyName, out long value)
    {
        value = 0;
        return element.TryGetProperty(propertyName, out JsonElement property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetInt64(out value);
    }

    private static bool IsValidMediaType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
        {
            return false;
        }

        int slash = value.IndexOf('/');
        return slash > 0
            && slash < value.Length - 1
            && IsMediaToken(value[..slash])
            && IsMediaToken(value[(slash + 1)..]);
    }

    private static bool IsMediaToken(string value)
    {
        foreach (char c in value)
        {
            bool accepted = char.IsAsciiLetterOrDigit(c)
                || c is '!' or '#' or '$' or '&' or '^' or '_' or '.' or '+' or '-';
            if (!accepted)
            {
                return false;
            }
        }

        return value.Length > 0;
    }

    private static bool HasWhitespace(string value)
    {
        foreach (char c in value)
        {
            if (char.IsWhiteSpace(c))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsValidFolderMetadata(FolderMetadataHttpRequest? metadata)
        => metadata is not null
        && !string.IsNullOrWhiteSpace(metadata.DisplayName)
        && metadata.DisplayName.Length <= 160
        && string.Equals(metadata.MetadataClass, "tenant_sensitive", StringComparison.Ordinal);

    private static bool IsValidBranchRefPolicy(BranchRefPolicyHttpRequest? policy, bool allowConfidentialBranchRef = false)
        => policy is not null
        && string.Equals(policy.RequestSchemaVersion, "v1", StringComparison.Ordinal)
        && FolderCanonicalSegmentIdentifier.IsValid(policy.RepositoryBindingId)
        && FolderCanonicalSegmentIdentifier.IsValid(policy.PolicyRef)
        && (allowConfidentialBranchRef ? IsBoundedConfidentialInput(policy.DefaultRef) : IsBranchRefPolicyIdentifier(policy.DefaultRef))
        && AreRequiredBranchRefPatterns(policy.AllowedRefPatterns, allowConfidentialBranchRef)
        && AreOptionalBranchRefPatterns(policy.ProtectedRefPatterns, allowConfidentialBranchRef)
        && !HasDuplicateBranchRefPatterns(policy.AllowedRefPatterns)
        && !HasDuplicateBranchRefPatterns(policy.ProtectedRefPatterns)
        && !HasDuplicateBranchRefPatterns(policy.AllowedRefPatterns, policy.ProtectedRefPatterns);

    private static bool IsBranchRefPolicyIdentifier(string? value)
        => ConfidentialCorrelationToken.TryParse(value, out _)
        || (!string.IsNullOrWhiteSpace(value)
            && value.Length is >= 14 and <= 91
            && BranchRefPolicyRegex.IsMatch(value));

    private static bool AreRequiredBranchRefPatterns(IReadOnlyList<string>? values, bool allowConfidentialBranchRef = false)
        => values is not null
        && values.Count is >= 1 and <= MaxBranchRefPatternCount
        && values.All(value => allowConfidentialBranchRef ? IsBoundedConfidentialInput(value) : IsBranchRefPolicyIdentifier(value));

    private static bool AreOptionalBranchRefPatterns(IReadOnlyList<string>? values, bool allowConfidentialBranchRef = false)
        => values is null
        || (values.Count <= MaxBranchRefPatternCount
            && values.All(value => allowConfidentialBranchRef ? IsBoundedConfidentialInput(value) : IsBranchRefPolicyIdentifier(value)));

    private static bool IsBoundedConfidentialInput(string? value)
        => !string.IsNullOrWhiteSpace(value)
        && value.Length <= 500
        && !value.Any(char.IsControl);

    private static bool TryTokenizeBranchRefPolicy(
        ConfidentialEventWriteBoundary boundary,
        string tenantId,
        BranchRefPolicyHttpRequest policy,
        string? correlationId,
        string? taskId,
        out BranchRefPolicyHttpRequest tokenizedPolicy,
        out IResult? failureResult)
    {
        tokenizedPolicy = policy;
        failureResult = null;

        if (!boundary.TryTokenizeOrVerifyField(
            tenantId,
            ConfidentialOperationalFieldCatalog.BranchRef,
            policy.DefaultRef,
            out string tokenizedDefaultRef,
            out ConfidentialEventWriteOutcome defaultOutcome))
        {
            failureResult = ConfidentialEventWriteBoundary.ToWithheldProblem(defaultOutcome, correlationId, taskId);
            return false;
        }

        if (!boundary.TryTokenizeOrVerifyList(
            tenantId,
            ConfidentialOperationalFieldCatalog.BranchRef,
            policy.AllowedRefPatterns,
            out IReadOnlyList<string>? tokenizedAllowed,
            out ConfidentialEventWriteOutcome allowedOutcome))
        {
            failureResult = ConfidentialEventWriteBoundary.ToWithheldProblem(allowedOutcome, correlationId, taskId);
            return false;
        }

        if (!boundary.TryTokenizeOrVerifyList(
            tenantId,
            ConfidentialOperationalFieldCatalog.BranchRef,
            policy.ProtectedRefPatterns,
            out IReadOnlyList<string>? tokenizedProtected,
            out ConfidentialEventWriteOutcome protectedOutcome))
        {
            failureResult = ConfidentialEventWriteBoundary.ToWithheldProblem(protectedOutcome, correlationId, taskId);
            return false;
        }

        tokenizedPolicy = policy with
        {
            DefaultRef = tokenizedDefaultRef,
            AllowedRefPatterns = tokenizedAllowed,
            ProtectedRefPatterns = tokenizedProtected,
        };
        return true;
    }

    private static bool HasDuplicateBranchRefPatterns(IReadOnlyList<string>? values)
        => values is not null
        && values.Distinct(StringComparer.Ordinal).Count() != values.Count;

    private static bool HasDuplicateBranchRefPatterns(IReadOnlyList<string>? allowed, IReadOnlyList<string>? protectedPatterns)
        => allowed is not null
        && protectedPatterns is not null
        && allowed.Intersect(protectedPatterns, StringComparer.Ordinal).Any();

    /// <summary>Determines whether a correlation identifier satisfies the Gateway correlation token grammar.</summary>
    internal static bool IsSafeGatewayCorrelationId(string? value)
        => !string.IsNullOrWhiteSpace(value)
        && value.Length <= FoldersServerModule.MaxCanonicalIdentifierLength
        && GatewayCorrelationRegex.IsMatch(value);

    private static IResult? ValidateMutationEnvelope(
        HttpContext httpContext,
        ITenantContextAccessor tenantContext,
        string? folderId,
        string? workspaceId,
        out MutationCommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(tenantContext);

        string? idempotencyKey = FolderHttpHeaderReader.ReadHeader(httpContext, "Idempotency-Key");
        string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
        string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
        envelope = new MutationCommandEnvelope(string.Empty, string.Empty, string.Empty, string.Empty);

        if (FolderProvisioningService.MutationsFrozen(httpContext.RequestServices.GetService<IConfiguration>()))
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!(FolderCanonicalSegmentIdentifier.IsValid(idempotencyKey) || httpContext.Items["Folders:NativeRequest"] is true && WorkspaceNativeAddress.IsSdkKey(idempotencyKey))
            || !FolderCanonicalSegmentIdentifier.IsValid(correlationId)
            || !FolderCanonicalSegmentIdentifier.IsValid(taskId)
            || (folderId is not null && !FolderCanonicalSegmentIdentifier.IsValid(folderId))
            || (workspaceId is not null && !FolderCanonicalSegmentIdentifier.IsValid(workspaceId)))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: FolderCanonicalSegmentIdentifier.IsValid(correlationId) ? correlationId : null,
                taskId: FolderCanonicalSegmentIdentifier.IsValid(taskId) ? taskId : null);
        }

        if (string.IsNullOrWhiteSpace(tenantContext.AuthoritativeTenantId))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status401Unauthorized,
                category: "authentication_failure",
                code: "authentication_failure",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        if (string.Equals(tenantContext.AuthoritativeTenantId, ReservedSystemTenant, StringComparison.Ordinal))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status403Forbidden,
                category: "tenant_access_denied",
                code: "denied_safe",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        envelope = new MutationCommandEnvelope(
            idempotencyKey!,
            correlationId!,
            taskId!,
            tenantContext.AuthoritativeTenantId!);
        return null;
    }

    private static bool IsIdempotentReplay(JsonElement? resultPayload)
    {
        if (resultPayload is null || resultPayload.Value.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        JsonElement root = resultPayload.Value;
        if (root.TryGetProperty("idempotentReplay", out JsonElement replay)
            && replay.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return replay.GetBoolean();
        }

        if (TryReadString(root, "code", out string? code)
            || TryReadString(root, "status", out code)
            || TryReadString(root, "result", out code))
        {
            return string.Equals(code, "idempotent_replay", StringComparison.Ordinal)
                || string.Equals(code, "IdempotentReplay", StringComparison.Ordinal);
        }

        return false;
    }

    private static IResult? ProviderOutcomeProblem(JsonElement? payload, string correlationId, string taskId)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } value
            || !value.TryGetProperty("failureCode", out JsonElement failure)
            || failure.ValueKind != JsonValueKind.String
            || !Enum.TryParse(failure.GetString(), out FolderResultCode code)
            || !Enum.IsDefined(code)
            || FolderResult.IsAcceptedCode(code))
        {
            return null;
        }

        (int status, string category, bool retryable, _) = FolderCanonicalErrorMapper.ForDomain(code);
        return FolderProblemDetailsFactory.ForDomain(status, category, category, retryable, correlationId, taskId);
    }

    private static IResult ToArchiveGatewayProblem(EventStoreGatewayException exception, string correlationId, string taskId)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string safeCorrelationId = IsSafeGatewayCorrelationId(exception.CorrelationId)
            ? exception.CorrelationId!
            : correlationId;
        string? reasonCode = SafeGatewayReasonCode(exception.ReasonCode);

        // Domain category status lives in FolderCanonicalErrorMapper. Match only an explicit
        // table row whose status equals the gateway status: allowlisted reasons without a row
        // (commit_failed, provider_failure_known) must not ride StatusFor's 403 default, so a
        // 403 carrying them still collapses to denied_safe and only the 422 arm below surfaces them.
        if (reasonCode is not null
            && FolderCanonicalErrorMapper.TryGetStatus(reasonCode, out int tableStatus)
            && exception.StatusCode == tableStatus)
        {
            return FolderProblemDetailsFactory.ForDomain(
                exception.StatusCode,
                category: reasonCode,
                code: reasonCode,
                retryable: FolderCanonicalErrorMapper.RetryableFor(reasonCode),
                correlationId: safeCorrelationId,
                taskId: taskId);
        }

        if (exception.StatusCode == StatusCodes.Status422UnprocessableEntity
            && reasonCode is "commit_failed" or "provider_failure_known")
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status422UnprocessableEntity,
                category: reasonCode,
                code: reasonCode,
                retryable: false,
                correlationId: safeCorrelationId,
                taskId: taskId);
        }

        return exception.StatusCode switch
        {
            StatusCodes.Status400BadRequest => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: safeCorrelationId,
                taskId: taskId),
            StatusCodes.Status401Unauthorized => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status401Unauthorized,
                category: "authentication_failure",
                code: "authentication_failure",
                retryable: false,
                correlationId: safeCorrelationId,
                taskId: taskId),
            StatusCodes.Status404NotFound => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status404NotFound,
                category: "not_found",
                code: "not_found",
                retryable: false,
                correlationId: safeCorrelationId,
                taskId: taskId),
            StatusCodes.Status409Conflict => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status409Conflict,
                category: "idempotency_conflict",
                code: "idempotency_conflict",
                retryable: false,
                correlationId: safeCorrelationId,
                taskId: taskId),
            StatusCodes.Status429TooManyRequests => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status429TooManyRequests,
                category: "provider_rate_limited",
                code: "provider_rate_limited",
                retryable: true,
                correlationId: safeCorrelationId,
                taskId: taskId),
            StatusCodes.Status503ServiceUnavailable => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: safeCorrelationId,
                taskId: taskId),
            // Any 5xx from the gateway (500, 502, 504) is an upstream failure, not an
            // authorization decision. Surfacing it as 403 denied_safe would be active
            // misinformation to operators chasing a backend incident. Map to safe 503.
            >= 500 and < 600 => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "evidence_unavailable",
                retryable: true,
                correlationId: safeCorrelationId,
                taskId: taskId),
            _ => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status403Forbidden,
                category: "tenant_access_denied",
                code: "denied_safe",
                retryable: false,
                correlationId: safeCorrelationId,
                taskId: taskId),
        };
    }

    private static string? SafeGatewayReasonCode(string? reasonCode)
        => reasonCode switch
        {
            "duplicate_binding" => "duplicate_binding",
            "ProviderRateLimited" => "provider_rate_limited",
            "provider_rate_limited" => "provider_rate_limited",
            "provider_readiness_failed" => "provider_readiness_failed",
            "workspace_preparation_failed" => "workspace_preparation_failed",
            "workspace-preparation-failed" => "workspace_preparation_failed",
            "workspace_transition_invalid" => "workspace_transition_invalid",
            "workspace-transition-invalid" => "workspace_transition_invalid",
            "workspace-transition-invalid-rejected" => "workspace_transition_invalid",
            "lock_conflict" => "lock_conflict",
            "lock-conflict" => "lock_conflict",
            "duplicate-workspace-lock" => "lock_conflict",
            "duplicate-workspace-lock-rejected" => "lock_conflict",
            "lock_not_owned" => "lock_not_owned",
            "lock-not-owned" => "lock_not_owned",
            "LockNotOwned" => "lock_not_owned",
            "lock_expired" => "lock_expired",
            "lock-expired" => "lock_expired",
            "LockExpired" => "lock_expired",
            "path_policy_denied" => "path_policy_denied",
            "path-policy-denied" => "path_policy_denied",
            "PathPolicyDenied" => "path_policy_denied",
            "path_validation_failed" => "path_validation_failed",
            "path-validation-failed" => "path_validation_failed",
            "PathValidationFailed" => "path_validation_failed",
            "workspace_locked" => "workspace_locked",
            "workspace-locked" => "workspace_locked",
            "workspace-already-locked" => "workspace_locked",
            "workspace-already-locked-rejected" => "workspace_locked",
            "unknown_provider_outcome" => "unknown_provider_outcome",
            "unknown-provider-outcome" => "unknown_provider_outcome",
            "reconciliation_required" => "reconciliation_required",
            "reconciliation-required" => "reconciliation_required",
            "file_operation_failed" => "file_operation_failed",
            "file-operation-failed" => "file_operation_failed",
            "FileOperationFailed" => "file_operation_failed",
            "commit_failed" => "commit_failed",
            "commit-failed" => "commit_failed",
            "CommitFailed" => "commit_failed",
            "provider_failure_known" => "provider_failure_known",
            "provider-failure-known" => "provider_failure_known",
            "ProviderFailureKnown" => "provider_failure_known",
            "idempotency_conflict" => "idempotency_conflict",
            "idempotency-conflict" => "idempotency_conflict",
            "IdempotencyConflict" => "idempotency_conflict",
            "idempotency_key_expired" => "idempotency_key_expired",
            "idempotency-key-expired" => "idempotency_key_expired",
            "IdempotencyKeyExpired" => "idempotency_key_expired",
            "idempotency_admission_unavailable" => "idempotency_admission_unavailable",
            "idempotency-admission-unavailable" => "idempotency_admission_unavailable",
            "IdempotencyAdmissionUnavailable" => "idempotency_admission_unavailable",
            // Story 8.3: surface the canonical folder_acl_denied category (403) for an aggregate-gate ACL
            // rejection propagated through the gateway hop. The PascalCase variants are the FolderResultCode
            // names the /process rejection carries; the snake/kebab forms cover the gateway's problem reason.
            // The pre-gateway layered-auth safe-denial path (FolderAclDenied → 404 not_found_to_caller, see
            // FolderAuthorizationDenialMapper) is unaffected — this only completes the gateway-rejection leg.
            "folder_acl_denied" => "folder_acl_denied",
            "folder-acl-denied" => "folder_acl_denied",
            "FolderAclDenied" => "folder_acl_denied",
            "AclEvidenceMismatch" => "folder_acl_denied",
            "AclEvidenceForeignFolder" => "folder_acl_denied",
            "AclEvidenceUnsupportedAction" => "folder_acl_denied",
            "read_model_unavailable" => "read_model_unavailable",
            "read-model-unavailable" => "read_model_unavailable",
            "projection_stale" => "projection_stale",
            "projection-stale" => "projection_stale",
            "projection_unavailable" => "projection_unavailable",
            "projection-unavailable" => "projection_unavailable",
            "unsupported_provider_capability" => "unsupported_provider_capability",
            "unsupported-provider-capability" => "unsupported_provider_capability",
            "UnsupportedProviderCapability" => "unsupported_provider_capability",
            "provider_unavailable" => "provider_unavailable",
            "provider-unavailable" => "provider_unavailable",
            _ => null,
        };

    private static IResult ToHttpResult(HttpContext httpContext, FolderLifecycleStatusQueryResult result, string? correlationId, string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case FolderLifecycleStatusResultCode.Allowed:
                // Defensive: an Allowed result with null FolderId or LifecycleState is a
                // handler invariant break. Fail closed rather than synthesizing a Contract
                // Spine value the caller is told to trust.
                if (string.IsNullOrWhiteSpace(result.FolderId) || string.IsNullOrWhiteSpace(result.LifecycleState))
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status503ServiceUnavailable,
                        category: "read_model_unavailable",
                        code: "read_model_unavailable",
                        retryable: true,
                        correlationId: correlationId,
                        taskId: taskId);
                }

                AddLifecycleSuccessHeaders(httpContext, result);
                return Results.Json(
                    new FolderLifecycleStatusResponse(
                        result.FolderId,
                        result.LifecycleState,
                        result.Archived,
                        result.RepositoryBindingId,
                        result.ProviderBindingRef,
                        new FreshnessMetadataResponse(
                            result.Freshness.ReadConsistency,
                            result.Freshness.ObservedAt,
                            result.Freshness.ProjectionWatermark,
                            result.Freshness.Stale)),
                    FoldersServerJsonOptions.Response);

            case FolderLifecycleStatusResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.ArchiveStateUnsupported:
                // Permanent until Story 2.8 lands — non-retryable.
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "internal_error",
                    code: "archive_state_unsupported",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.AuthorizationDenied:
            default:
                // AuthorizationDenied without AuthorizationDenial details is a handler
                // invariant break — fail closed to read_model_unavailable.
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "internal_error",
                    code: "read_model_unavailable",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static async Task<IResult> FileContextQueryAsync(
        WorkspaceFileContextQueryKind kind,
        string folderId,
        string workspaceId,
        HttpContext httpContext,
        WorkspaceFileContextQueryHandler handler,
        ITenantContextAccessor tenantContext,
        IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
        IReadOnlyList<PathMetadata>? paths,
        string? queryText,
        string? globPattern,
        long? startOffset,
        long? endOffset,
        CancellationToken cancellationToken,
        int? requestLimit = null,
        string? requestCursor = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(claimTransformEvidence);

        string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
        string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");

        IResult? envelopeFailure = ValidateContextQueryEnvelope(
            folderId,
            workspaceId,
            httpContext,
            correlationId,
            taskId);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        int? limit = requestLimit ?? ReadOptionalIntQuery(httpContext, "limit");
        string? cursor = requestCursor ?? FolderHttpHeaderReader.ReadQuery(httpContext, "cursor");
        string actionToken = kind is WorkspaceFileContextQueryKind.Range or WorkspaceFileContextQueryKind.Search
            ? WorkspaceFileContextQueryHandler.ContentActionToken
            : WorkspaceFileContextQueryHandler.MetadataActionToken;

        WorkspaceFileContextQueryResult result = await handler.HandleAsync(
            new WorkspaceFileContextQuery(
                kind,
                folderId,
                workspaceId,
                tenantContext.AuthoritativeTenantId,
                tenantContext.PrincipalId,
                claimTransformEvidence.GetEvidence(actionToken),
                correlationId,
                taskId,
                FolderClientIdentityValues.TenantIds(httpContext),
                FolderClientIdentityValues.PrincipalIds(httpContext),
                paths,
                queryText,
                globPattern,
                limit,
                cursor,
                startOffset,
                endOffset),
            cancellationToken).ConfigureAwait(false);

        return ToHttpResult(httpContext, result, correlationId, taskId);
    }

    private static IResult? ValidateContextQueryEnvelope(
        string folderId,
        string workspaceId,
        HttpContext httpContext,
        string? correlationId,
        string? taskId)
    {
        if (ValidateReadQueryEnvelope(httpContext, correlationId, taskId, SnapshotPerTask, [folderId, workspaceId]) is { } envelopeFailure)
        {
            return envelopeFailure;
        }

        string? limit = FolderHttpHeaderReader.ReadQuery(httpContext, "limit");
        if (limit is not null && ReadOptionalIntQuery(httpContext, "limit") is null)
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        string? cursor = FolderHttpHeaderReader.ReadQuery(httpContext, "cursor");
        if (cursor is { Length: > 256 })
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status422UnprocessableEntity,
                category: "input_limit_exceeded",
                code: "input_limit_exceeded",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        return null;
    }

    private static async Task<T?> ReadContextBodyAsync<T>(HttpContext httpContext, CancellationToken cancellationToken)
    {
        try
        {
            return await httpContext.Request
                .ReadFromJsonAsync<T>(RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static bool IsSchemaVersionV1(string? requestSchemaVersion)
        => string.Equals(requestSchemaVersion, "v1", StringComparison.Ordinal);

    private static int? ReadOptionalIntQuery(HttpContext httpContext, string name)
    {
        string? raw = FolderHttpHeaderReader.ReadQuery(httpContext, name);
        return raw is null
            ? null
            : int.TryParse(raw, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value)
                ? value
                : null;
    }

    private static IResult ToHttpResult(HttpContext httpContext, WorkspaceFileContextQueryResult result, string? correlationId, string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            if (result.Code is not (WorkspaceFileContextResultCode.AuthenticationRequired or WorkspaceFileContextResultCode.ReadModelUnavailable))
                return ContentProblem("resource_unavailable", correlationId);
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case WorkspaceFileContextResultCode.PolicyUnavailable:
                return ContentProblem("file_policy_unavailable", correlationId);
            case WorkspaceFileContextResultCode.Allowed:
                AddFileContextSuccessHeaders(httpContext, result);
                if (result.Kind == WorkspaceFileContextQueryKind.Range)
                {
                    if (result.RangePath is null || result.Range is null || result.ContentBytes is null)
                    {
                        return FolderProblemDetailsFactory.ForDomain(
                            StatusCodes.Status503ServiceUnavailable,
                            category: "read_model_unavailable",
                            code: "read_model_unavailable",
                            retryable: true,
                            correlationId: correlationId,
                            taskId: taskId);
                    }

                    return Results.Json(
                        new FileRangeReadResultResponse(
                            result.RangePath,
                            result.Range,
                            result.ContentBytes,
                            result.Limits,
                            ToFreshnessResponse(result.Freshness)),
                        options: FoldersServerJsonOptions.Response,
                        statusCode: result.Range.Partial ? StatusCodes.Status206PartialContent : StatusCodes.Status200OK);
                }

                if (result.Kind == WorkspaceFileContextQueryKind.Metadata)
                {
                    return Results.Json(
                        new FileMetadataResultResponse(
                            result.Items,
                            result.Limits,
                            ToFreshnessResponse(result.Freshness)),
                        FoldersServerJsonOptions.Response);
                }

                return Results.Json(
                    new FileTreeResultResponse(
                        result.Items,
                        result.Page ?? new WorkspaceFileContextPage(null, result.Limits.ConfiguredLimit, false, null),
                        result.Limits,
                        ToFreshnessResponse(result.Freshness)),
                    FoldersServerJsonOptions.Response);

            case WorkspaceFileContextResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.NotFoundSafe:
                return ContentProblem("resource_unavailable", correlationId);

            case WorkspaceFileContextResultCode.ValidationFailed:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "validation_error",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.PathValidationFailed:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status422UnprocessableEntity,
                    category: "path_validation_failed",
                    code: "path_validation_failed",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.InputLimitExceeded:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status422UnprocessableEntity,
                    category: "input_limit_exceeded",
                    code: "input_limit_exceeded",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.ResponseLimitExceeded:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status413PayloadTooLarge,
                    category: "response_limit_exceeded",
                    code: "response_limit_exceeded",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.QueryTimeout:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status408RequestTimeout,
                    category: "query_timeout",
                    code: "query_timeout",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.Redacted:
                return ContentProblem("resource_unavailable", correlationId);

            case WorkspaceFileContextResultCode.RangeUnsatisfiable:
                return ContentProblem("range_unsatisfiable", correlationId);

            case WorkspaceFileContextResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceFileContextResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static FreshnessMetadataResponse ToFreshnessResponse(FolderLifecycleFreshness freshness)
        => new(
            freshness.ReadConsistency,
            freshness.ObservedAt,
            freshness.ProjectionWatermark,
            freshness.Stale);

    private static IResult ContextSearchToHttpResult(
        HttpContext httpContext,
        ContextSearchQueryResult result,
        string? correlationId,
        string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case ContextSearchResultCode.Allowed:
                AddContextSearchSuccessHeaders(httpContext, result);
                return Results.Json(
                    new ContextIndexSearchResultResponse(
                        [.. result.Items.Select(static item => new ContextIndexSearchItemResponse(
                            item.FileVersionReference,
                            item.IndexingStatus,
                            item.Sensitivity,
                            item.Redaction,
                            item.Score))],
                        result.NextCursor,
                        new ContextIndexSearchLimitsResponse(
                            result.Limits.QueryFamily,
                            result.Limits.ConfiguredLimit,
                            result.Limits.ActualCount,
                            result.Limits.ActualBytes,
                            result.Limits.ElapsedMilliseconds,
                            result.Limits.IsTruncated,
                            result.Limits.TruncatedReason),
                        ToFreshnessResponse(result.Freshness)),
                    FoldersServerJsonOptions.Response);

            case ContextSearchResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case ContextSearchResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case ContextSearchResultCode.ValidationFailed:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status400BadRequest,
                    category: "validation_error",
                    code: "validation_error",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case ContextSearchResultCode.InputLimitExceeded:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status422UnprocessableEntity,
                    category: "input_limit_exceeded",
                    code: "input_limit_exceeded",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case ContextSearchResultCode.ResponseLimitExceeded:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status413PayloadTooLarge,
                    category: "response_limit_exceeded",
                    code: "response_limit_exceeded",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case ContextSearchResultCode.QueryTimeout:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status408RequestTimeout,
                    category: "query_timeout",
                    code: "query_timeout",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case ContextSearchResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case ContextSearchResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static void AddContextSearchSuccessHeaders(HttpContext httpContext, ContextSearchQueryResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.CorrelationId)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
        {
            httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
        }

        if (!string.IsNullOrWhiteSpace(result.Freshness.ReadConsistency)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.Freshness.ReadConsistency))
        {
            httpContext.Response.Headers[FreshnessHeaderName] = result.Freshness.ReadConsistency;
        }
    }

    private static IResult FolderIndexingStatusToHttpResult(
        HttpContext httpContext,
        FolderIndexingStatusQueryResult result,
        string? correlationId,
        string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case FolderIndexingStatusResultCode.Allowed:
                if (!string.IsNullOrWhiteSpace(result.CorrelationId) && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
                {
                    httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
                }

                if (!string.IsNullOrWhiteSpace(result.Freshness.ReadConsistency) && FolderHttpHeaderReader.IsSafeHeaderValue(result.Freshness.ReadConsistency))
                {
                    httpContext.Response.Headers[FreshnessHeaderName] = result.Freshness.ReadConsistency;
                }

                return Results.Json(
                    new FolderIndexingStatusResultResponse(
                        [.. result.Items.Select(static item => new FolderIndexingStatusItemResponse(
                            item.FileVersionReference,
                            item.IndexingStatus,
                            item.ReasonCode,
                            item.Sensitivity,
                            item.Redaction,
                            item.CorrelationToken))],
                        result.IsTruncated,
                        ToFreshnessResponse(result.Freshness)),
                    FoldersServerJsonOptions.Response);

            case FolderIndexingStatusResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderIndexingStatusResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderIndexingStatusResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderIndexingStatusResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static IResult ToHttpResult(HttpContext httpContext, BranchRefPolicyQueryResult result, string? correlationId, string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case BranchRefPolicyQueryResultCode.Allowed:
                if (string.IsNullOrWhiteSpace(result.FolderId)
                    || string.IsNullOrWhiteSpace(result.RepositoryBindingId)
                    || string.IsNullOrWhiteSpace(result.PolicyRef)
                    || string.IsNullOrWhiteSpace(result.DefaultRef)
                    || result.AllowedRefPatterns.Count == 0)
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status503ServiceUnavailable,
                        category: "read_model_unavailable",
                        code: "read_model_unavailable",
                        retryable: true,
                        correlationId: correlationId,
                        taskId: taskId);
                }

                AddBranchRefPolicySuccessHeaders(httpContext, result);
                bool branchPolicyWithheld = ConfidentialCorrelationToken.TryParse(result.DefaultRef, out _)
                    || result.AllowedRefPatterns.Any(static p => ConfidentialCorrelationToken.TryParse(p, out _))
                    || result.ProtectedRefPatterns.Any(static p => ConfidentialCorrelationToken.TryParse(p, out _));
                return Results.Json(
                    new BranchRefPolicyResponse(
                        "v1",
                        result.RepositoryBindingId,
                        result.PolicyRef,
                        result.DefaultRef,
                        result.AllowedRefPatterns,
                        result.ProtectedRefPatterns.Count == 0 ? null : result.ProtectedRefPatterns,
                        new FreshnessMetadataResponse(
                            result.Freshness.ReadConsistency,
                            result.Freshness.ObservedAt,
                            result.Freshness.ProjectionWatermark,
                            result.Freshness.Stale),
                        branchPolicyWithheld ? ConfidentialDisclosureStateExtensions.WithheldWireValue : null),
                    FoldersServerJsonOptions.Response);

            case BranchRefPolicyQueryResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case BranchRefPolicyQueryResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case BranchRefPolicyQueryResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case BranchRefPolicyQueryResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case BranchRefPolicyQueryResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case BranchRefPolicyQueryResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static IResult ToHttpResult(HttpContext httpContext, WorkspaceLockStatusQueryResult result, string? correlationId, string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case WorkspaceLockStatusQueryResultCode.Allowed:
                if (string.IsNullOrWhiteSpace(result.WorkspaceId))
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status503ServiceUnavailable,
                        category: "read_model_unavailable",
                        code: "read_model_unavailable",
                        retryable: true,
                        correlationId: correlationId,
                        taskId: taskId);
                }

                AddWorkspaceLockSuccessHeaders(httpContext, result);
                return Results.Json(
                    new WorkspaceLockStatusResponse(
                        new RedactableIdentifierResponse(
                            result.WorkspaceId,
                            "operator_sanitized",
                            new RedactionMetadataResponse("metadata_only", "not_redacted")),
                        result.LockState,
                        result.Lease is null
                            ? null
                            : new LockLeaseMetadataResponse(
                                result.Lease.LockId,
                                result.Lease.LeaseStatus,
                                result.Lease.AcquiredAt,
                                result.Lease.EffectiveAt,
                                result.Lease.ExpiresAt,
                                result.Lease.HolderRef, result.Lease.LockFence),
                        new WorkspaceRetryEligibilityResponse(
                            result.RetryEligibility.Retryable,
                            result.RetryEligibility.RetryAfterSeconds,
                            result.RetryEligibility.ReasonCode,
                            result.RetryEligibility.CorrelationId,
                            result.RetryEligibility.TaskId,
                            result.RetryEligibility.CurrentState,
                            new FreshnessMetadataResponse(
                                result.RetryEligibility.Freshness.ReadConsistency,
                                result.RetryEligibility.Freshness.ObservedAt,
                                result.RetryEligibility.Freshness.ProjectionWatermark,
                                result.RetryEligibility.Freshness.Stale)),
                        new FreshnessMetadataResponse(
                            result.Freshness.ReadConsistency,
                            result.Freshness.ObservedAt,
                            result.Freshness.ProjectionWatermark,
                            result.Freshness.Stale)),
                    FoldersServerJsonOptions.Response);

            case WorkspaceLockStatusQueryResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static IResult ToWorkspaceRetryEligibilityHttpResult(
        HttpContext httpContext,
        WorkspaceLockStatusQueryResult result,
        string? correlationId,
        string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case WorkspaceLockStatusQueryResultCode.Allowed:
                WorkspaceLockRetryEligibility retry = result.RetryEligibility;
                if (string.IsNullOrWhiteSpace(retry.CurrentState) || string.IsNullOrWhiteSpace(retry.ReasonCode))
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status503ServiceUnavailable,
                        category: "read_model_unavailable",
                        code: "read_model_unavailable",
                        retryable: true,
                        correlationId: correlationId,
                        taskId: taskId);
                }

                if (!string.IsNullOrWhiteSpace(result.CorrelationId) && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
                {
                    httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
                }

                httpContext.Response.Headers[FreshnessHeaderName] = EventuallyConsistent;

                return Results.Json(
                    new WorkspaceRetryEligibilityResponse(
                        retry.Retryable,
                        retry.RetryAfterSeconds,
                        retry.ReasonCode,
                        retry.CorrelationId ?? correlationId,
                        retry.TaskId ?? taskId,
                        retry.CurrentState,
                        new FreshnessMetadataResponse(
                            EventuallyConsistent,
                            retry.Freshness.ObservedAt,
                            retry.Freshness.ProjectionWatermark,
                            retry.Freshness.Stale)),
                    FoldersServerJsonOptions.Response);

            case WorkspaceLockStatusQueryResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceLockStatusQueryResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static IResult ToWorkspaceTransitionEvidenceHttpResult(
        HttpContext httpContext,
        WorkspaceTransitionEvidenceQueryResult result,
        string? correlationId,
        string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case WorkspaceTransitionEvidenceQueryResultCode.Allowed:
                WorkspaceTransitionEvidenceSnapshot? snapshot = result.Snapshot;
                if (snapshot is null)
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status503ServiceUnavailable,
                        category: "read_model_unavailable",
                        code: "read_model_unavailable",
                        retryable: true,
                        correlationId: correlationId,
                        taskId: taskId);
                }

                if (!string.IsNullOrWhiteSpace(snapshot.CorrelationId) && FolderHttpHeaderReader.IsSafeHeaderValue(snapshot.CorrelationId))
                {
                    httpContext.Response.Headers["X-Correlation-Id"] = snapshot.CorrelationId;
                }

                httpContext.Response.Headers[FreshnessHeaderName] = SnapshotPerTask;

                return Results.Json(
                    new WorkspaceTransitionEvidenceResponse(
                        snapshot.WorkspaceId,
                        snapshot.CurrentState,
                        new WorkspaceTransitionAttemptResponse(snapshot.FromState, snapshot.EventName, snapshot.CurrentState),
                        snapshot.Result,
                        snapshot.ReasonCode,
                        snapshot.EvidenceAt,
                        snapshot.CorrelationId ?? correlationId,
                        snapshot.TaskId ?? taskId,
                        snapshot.LockEvidence is null
                            ? null
                            : new LockLeaseMetadataResponse(
                                snapshot.LockEvidence.LockId,
                                snapshot.LockEvidence.LeaseStatus,
                                snapshot.LockEvidence.AcquiredAt,
                                snapshot.LockEvidence.EffectiveAt,
                                snapshot.LockEvidence.ExpiresAt,
                                snapshot.LockEvidence.HolderRef, snapshot.LockEvidence.LockFence),
                        snapshot.AuditMetadata,
                        new FreshnessMetadataResponse(
                            SnapshotPerTask,
                            snapshot.Freshness.ObservedAt,
                            snapshot.Freshness.ProjectionWatermark,
                            snapshot.Freshness.Stale)),
                    FoldersServerJsonOptions.Response);

            case WorkspaceTransitionEvidenceQueryResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceTransitionEvidenceQueryResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceTransitionEvidenceQueryResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceTransitionEvidenceQueryResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceTransitionEvidenceQueryResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceTransitionEvidenceQueryResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static IResult ToHttpResult(HttpContext httpContext, WorkspaceStatusQueryResult result, string? correlationId, string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case WorkspaceStatusQueryResultCode.Allowed:
                if (string.IsNullOrWhiteSpace(result.FolderId)
                    || string.IsNullOrWhiteSpace(result.WorkspaceId)
                    || result.ProjectedState is null
                    || result.ProviderOutcome is null)
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status503ServiceUnavailable,
                        category: "read_model_unavailable",
                        code: "read_model_unavailable",
                        retryable: true,
                        correlationId: correlationId,
                        taskId: taskId);
                }

                AddWorkspaceStatusSuccessHeaders(httpContext, result);
                return Results.Json(
                    new WorkspaceStatusResponse(
                        result.FolderId,
                        result.WorkspaceId,
                        result.CurrentState,
                        result.AcceptedCommandState,
                        result.ProjectedState,
                        new WorkspaceProviderOutcomeResponse(
                            result.ProviderOutcome.OperationId,
                            result.ProviderOutcome.State,
                            result.ProviderOutcome.SanitizedStatusClass,
                            result.ProviderOutcome.ProviderCorrelationReference,
                            result.ProviderOutcome.RetryEligibility,
                            result.ProviderOutcome.RetryAfter,
                            new FreshnessMetadataResponse(
                                result.ProviderOutcome.Freshness.ReadConsistency,
                                result.ProviderOutcome.Freshness.ObservedAt,
                                result.ProviderOutcome.Freshness.ProjectionWatermark,
                                result.ProviderOutcome.Freshness.Stale)),
                        result.RetryEligibility,
                        result.RetryAfter,
                        new FreshnessMetadataResponse(
                            result.Freshness.ReadConsistency,
                            result.Freshness.ObservedAt,
                            result.Freshness.ProjectionWatermark,
                            result.Freshness.Stale),
                        result.ProjectionLag,
                        result.LastFailureCategory),
                    FoldersServerJsonOptions.Response);

            case WorkspaceStatusQueryResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceStatusQueryResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceStatusQueryResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceStatusQueryResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceStatusQueryResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceStatusQueryResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static async Task<IResult> WorkspaceEvidenceQueryAsync(
        WorkspaceEvidenceKind kind,
        string folderId,
        string workspaceId,
        string? operationId,
        string? secondaryId,
        HttpContext httpContext,
        WorkspaceStatusQueryHandler handler,
        ITenantContextAccessor tenantContext,
        IEventStoreClaimTransformEvidenceAccessor claimTransformEvidence,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(claimTransformEvidence);

        string? correlationId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Correlation-Id");
        string? taskId = FolderHttpHeaderReader.ReadHeader(httpContext, "X-Hexalith-Task-Id");
        string[] identifiers = operationId is null
            ? [folderId, workspaceId, secondaryId ?? string.Empty]
            : [folderId, workspaceId, operationId];
        IResult? envelopeFailure = ValidateReadQueryEnvelope(
            httpContext,
            correlationId,
            taskId,
            EventuallyConsistent,
            identifiers);
        if (envelopeFailure is not null)
        {
            return envelopeFailure;
        }

        WorkspaceStatusQueryResult result = await handler.HandleAsync(
            new WorkspaceStatusQuery(
                folderId,
                workspaceId,
                tenantContext.AuthoritativeTenantId,
                tenantContext.PrincipalId,
                claimTransformEvidence.GetEvidence(WorkspaceStatusQueryHandler.ActionToken),
                correlationId,
                taskId,
                FolderClientIdentityValues.TenantIds(httpContext),
                FolderClientIdentityValues.PrincipalIds(httpContext)),
            cancellationToken).ConfigureAwait(false);

        if (result.Code != WorkspaceStatusQueryResultCode.Allowed)
        {
            return ToHttpResult(httpContext, result, correlationId, taskId);
        }

        if (string.IsNullOrWhiteSpace(result.FolderId)
            || string.IsNullOrWhiteSpace(result.WorkspaceId)
            || result.ProviderOutcome is null
            || (operationId is not null && !string.Equals(result.ProviderOutcome.OperationId, operationId, StringComparison.Ordinal))
            || (kind == WorkspaceEvidenceKind.ReconciliationStatus && !string.Equals(result.ProviderOutcome.ReconciliationReference, secondaryId, StringComparison.Ordinal)))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status404NotFound,
                category: "not_found",
                code: "not_found",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId);
        }

        AddEvidenceSuccessHeaders(httpContext, correlationId);
        bool commitWithheld = string.Equals(result.ProviderOutcome.DisclosureState, ConfidentialDisclosureStateExtensions.WithheldWireValue, StringComparison.Ordinal)
            || string.Equals(result.ProviderOutcome.CommitReferenceClassification, ConfidentialDisclosureStateExtensions.WithheldWireValue, StringComparison.Ordinal)
            || ConfidentialCorrelationToken.TryParse(result.ProviderOutcome.ChangedPathMetadataDigest, out _);
        return kind switch
        {
            WorkspaceEvidenceKind.CommitEvidence => Results.Json(
                new CommitEvidenceResponse(
                    result.ProviderOutcome.OperationId,
                    result.CurrentState,
                    commitWithheld
                        ? "opaque_reference"
                        : result.ProviderOutcome.CommitReferenceClassification ?? CommitReferenceClassification(result.CurrentState),
                    result.ProviderOutcome.ChangedPathMetadataDigest ?? "digest_unavailable",
                    result.ProviderOutcome.ProviderCorrelationReference,
                    new RedactionMetadataResponse("metadata_only", commitWithheld ? ConfidentialDisclosureStateExtensions.WithheldWireValue : "not_redacted"),
                    [
                        "folder_id",
                        "workspace_id",
                        "operation_id",
                        "changed_path_metadata_digest",
                        "provider_correlation_reference",
                        "sensitive_metadata_tier",
                        "correlation_id",
                    ],
                    ToEventuallyConsistentFreshness(result.Freshness),
                    commitWithheld ? ConfidentialDisclosureStateExtensions.WithheldWireValue : null),
                FoldersServerJsonOptions.Response),
            WorkspaceEvidenceKind.ProviderOutcome => Results.Json(
                new WorkspaceProviderOutcomeResponse(
                    result.ProviderOutcome.OperationId,
                    result.ProviderOutcome.State,
                    result.ProviderOutcome.SanitizedStatusClass,
                    result.ProviderOutcome.ProviderCorrelationReference,
                    result.ProviderOutcome.RetryEligibility,
                    result.ProviderOutcome.RetryAfter,
                    ToEventuallyConsistentFreshness(result.ProviderOutcome.Freshness)),
                FoldersServerJsonOptions.Response),
            WorkspaceEvidenceKind.ReconciliationStatus => Results.Json(
                new ReconciliationStatusResponse(
                    secondaryId ?? "reconciliation_status",
                    result.ProviderOutcome.OperationId,
                    ReconciliationStateFor(result.CurrentState),
                    FinalStateEvidenceFor(result.CurrentState),
                    EscalationRequiredFor(result.CurrentState),
                    result.RetryEligibility,
                    result.RetryAfter,
                    ToEventuallyConsistentFreshness(result.Freshness)),
                FoldersServerJsonOptions.Response),
            _ => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "internal_error",
                code: "read_model_unavailable",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId),
        };
    }

    private static IResult ToHttpResult(HttpContext httpContext, TaskStatusQueryResult result, string? correlationId)
    {
        if (result.FolderAuthorizationDenial is { } folderDenial)
        {
            result = result with
            {
                Code = folderDenial.Decision.OutcomeCode switch
                {
                    LayeredAuthorizationOutcomeCodes.AuthenticationDenied => TaskStatusQueryResultCode.AuthenticationRequired,
                    LayeredAuthorizationOutcomeCodes.SafeNotFound or LayeredAuthorizationOutcomeCodes.FolderAclDenied => TaskStatusQueryResultCode.NotFoundSafe,
                    LayeredAuthorizationOutcomeCodes.TenantProjectionUnavailable
                        or LayeredAuthorizationOutcomeCodes.TenantProjectionStale
                        or LayeredAuthorizationOutcomeCodes.FolderAclUnavailable
                        or LayeredAuthorizationOutcomeCodes.FolderAclStale => TaskStatusQueryResultCode.ReadModelUnavailable,
                    _ when folderDenial.Decision.Retryable => TaskStatusQueryResultCode.ReadModelUnavailable,
                    _ => TaskStatusQueryResultCode.AuthorizationDenied,
                }
            };
        }

        if (result.AuthorizationDenial is not null)
        {
            return TenantAccessDenialToProblem(result.AuthorizationDenial, correlationId);
        }

        switch (result.Code)
        {
            case TaskStatusQueryResultCode.Allowed:
                if (string.IsNullOrWhiteSpace(result.TaskId))
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status503ServiceUnavailable,
                        category: "read_model_unavailable",
                        code: "read_model_unavailable",
                        retryable: true,
                        correlationId: correlationId,
                        taskId: null);
                }

                AddEvidenceSuccessHeaders(httpContext, result.CorrelationId);
                return Results.Json(
                    new TaskStatusResponse(
                        result.TaskId,
                        result.CurrentState,
                        result.TerminalState,
                        result.LastOperationId,
                        result.LastFailureCategory,
                        result.RetryEligibility,
                        result.RetryAfter,
                        ToEventuallyConsistentFreshness(result.Freshness)),
                    FoldersServerJsonOptions.Response);

            case TaskStatusQueryResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null);

            case TaskStatusQueryResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null);

            case TaskStatusQueryResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: null);

            case TaskStatusQueryResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: null);

            case TaskStatusQueryResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: result.FolderAuthorizationDenial?.Decision.Retryable ?? false,
                    correlationId: correlationId,
                    taskId: null);

            case TaskStatusQueryResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: null);
        }
    }

    private static IResult ToHttpResult(HttpContext httpContext, WorkspaceCleanupStatusQueryResult result, string? correlationId, string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case WorkspaceCleanupStatusQueryResultCode.Allowed:
                if (string.IsNullOrWhiteSpace(result.FolderId)
                    || string.IsNullOrWhiteSpace(result.WorkspaceId))
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status503ServiceUnavailable,
                        category: "read_model_unavailable",
                        code: "read_model_unavailable",
                        retryable: true,
                        correlationId: correlationId,
                        taskId: taskId);
                }

                AddWorkspaceCleanupStatusSuccessHeaders(httpContext, result);
                return Results.Json(
                    new WorkspaceCleanupStatusResponse(
                        result.FolderId,
                        result.WorkspaceId,
                        result.TaskId,
                        result.Status,
                        result.ReasonCode,
                        result.RetryEligibility,
                        new FreshnessMetadataResponse(
                            result.Freshness.ReadConsistency,
                            result.Freshness.ObservedAt,
                            result.Freshness.ProjectionWatermark,
                            result.Freshness.Stale),
                        result.CorrelationId,
                        result.ObservedAt,
                        result.LastAttemptedAt),
                    FoldersServerJsonOptions.Response);

            case WorkspaceCleanupStatusQueryResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceCleanupStatusQueryResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceCleanupStatusQueryResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceCleanupStatusQueryResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceCleanupStatusQueryResultCode.ReadModelUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case WorkspaceCleanupStatusQueryResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    private static IResult ToHttpResult(EffectivePermissionsQueryResult result, string? correlationId)
        => result.Code switch
        {
            EffectivePermissionsResultCode.Allowed
                or EffectivePermissionsResultCode.DeniedSafe
                or EffectivePermissionsResultCode.NotFoundSafe
                or EffectivePermissionsResultCode.ProjectionStale => Results.Json(
                    new EffectivePermissionsResponse(
                        result.FolderId ?? string.Empty,
                        result.Permissions.Select(PermissionToken).ToArray(),
                        result.AuthorizationOutcome,
                        new FreshnessMetadataResponse(
                            result.Freshness.ReadConsistency,
                            result.Freshness.ObservedAt,
                            result.Freshness.ProjectionWatermark,
                            result.Freshness.Stale)),
                    FoldersServerJsonOptions.Response),
            EffectivePermissionsResultCode.AuthenticationRequired => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status401Unauthorized,
                category: "authentication_failure",
                code: "denied_safe",
                retryable: false,
                correlationId: correlationId,
                taskId: null),
            EffectivePermissionsResultCode.ReadModelUnavailable => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "read_model_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: null),
            _ => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status403Forbidden,
                category: "tenant_access_denied",
                code: "denied_safe",
                retryable: false,
                correlationId: correlationId,
                taskId: null),
        };

    private static IResult? ValidateReadQueryEnvelope(
        HttpContext httpContext,
        string? correlationId,
        string? taskId,
        string expectedFreshness,
        IReadOnlyList<string> identifiers)
    {
        if (ValidateReadIdempotency(httpContext, correlationId, taskId) is { } idempotencyFailure)
        {
            return idempotencyFailure;
        }

        if (identifiers.Any(static identifier => !FolderCanonicalSegmentIdentifier.IsValid(identifier))
            || !FolderHttpHeaderReader.AreValidReadHeaderIdentifiers(correlationId, taskId))
        {
            return FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "validation_error",
                retryable: false,
                correlationId: FolderProblemDetailsFactory.SafeSegmentId(correlationId, redactSensitive: true),
                taskId: FolderProblemDetailsFactory.SafeSegmentId(taskId, redactSensitive: true));
        }

        return ValidateReadFreshness(httpContext, correlationId, taskId, expectedFreshness);
    }

    private static IResult? ValidateReadIdempotency(HttpContext httpContext, string? correlationId, string? taskId)
        => FolderHttpHeaderReader.HasReadIdempotencyKey(httpContext)
            ? FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "idempotency_key_not_allowed",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: "Idempotency-Key is not accepted on read operations.")
            : null;

    private static IResult? ValidateReadFreshness(HttpContext httpContext, string? correlationId, string? taskId, string expectedFreshness)
        => FolderHttpHeaderReader.HasUnsupportedReadFreshness(httpContext, expectedFreshness)
            ? FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status400BadRequest,
                category: "validation_error",
                code: "unsupported_read_consistency",
                retryable: false,
                correlationId: correlationId,
                taskId: taskId,
                message: $"Operation supports {expectedFreshness} only.")
            : null;

    private static IResult TenantAccessDenialToProblem(TenantAccessAuthorizationResult denial, string? correlationId)
        => denial.Outcome switch
        {
            TenantAccessOutcome.MissingAuthoritativeTenant => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status401Unauthorized,
                category: "authentication_failure",
                code: "authentication_failure",
                retryable: false,
                correlationId: correlationId,
                taskId: null),
            TenantAccessOutcome.StaleProjection => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "projection_stale",
                code: "projection_stale",
                retryable: true,
                correlationId: correlationId,
                taskId: null),
            TenantAccessOutcome.UnavailableProjection or TenantAccessOutcome.MalformedEvidence or TenantAccessOutcome.ReplayConflict => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status503ServiceUnavailable,
                category: "read_model_unavailable",
                code: "read_model_unavailable",
                retryable: true,
                correlationId: correlationId,
                taskId: null),
            TenantAccessOutcome.UnknownTenant or TenantAccessOutcome.DisabledTenant or TenantAccessOutcome.Denied => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status404NotFound,
                category: "not_found",
                code: "not_found",
                retryable: false,
                correlationId: correlationId,
                taskId: null),
            _ => FolderProblemDetailsFactory.ForDomain(
                StatusCodes.Status403Forbidden,
                category: "tenant_access_denied",
                code: "denied_safe",
                retryable: false,
                correlationId: correlationId,
                taskId: null),
        };

    private static FreshnessMetadataResponse ToEventuallyConsistentFreshness(FolderLifecycleFreshness freshness)
        => new(
            EventuallyConsistent,
            freshness.ObservedAt,
            freshness.ProjectionWatermark,
            freshness.Stale);

    private static void AddEvidenceSuccessHeaders(
        HttpContext httpContext,
        string? correlationId)
    {
        if (!string.IsNullOrWhiteSpace(correlationId) && FolderHttpHeaderReader.IsSafeHeaderValue(correlationId))
        {
            httpContext.Response.Headers["X-Correlation-Id"] = correlationId;
        }

        httpContext.Response.Headers[FreshnessHeaderName] = EventuallyConsistent;
    }

    /// <summary>Classifies an operation's commit reference for metadata responses.</summary>
    internal static string CommitReferenceClassification(string currentState)
        => currentState == "committed" ? "opaque_reference" : "unavailable";

    /// <summary>Maps workspace state to the canonical reconciliation state.</summary>
    internal static string ReconciliationStateFor(string currentState)
        => currentState switch
        {
            "reconciliation_required" => "required",
            "unknown_provider_outcome" => "in_progress",
            "committed" => "completed_clean",
            "dirty" => "completed_dirty",
            "failed" or "inaccessible" => "failed",
            _ => "not_required",
        };

    /// <summary>Maps workspace state to the canonical final-state evidence.</summary>
    internal static string FinalStateEvidenceFor(string currentState)
        => currentState switch
        {
            "committed" => "committed",
            "dirty" => "dirty",
            "failed" or "inaccessible" => "failed",
            "reconciliation_required" or "unknown_provider_outcome" => "pending",
            _ => "pending",
        };

    /// <summary>Reports whether the workspace state requires escalation.</summary>
    internal static bool EscalationRequiredFor(string currentState)
        => currentState is "reconciliation_required" or "failed" or "inaccessible";

    /// <summary>Maps an effective permission to its canonical wire token.</summary>
    internal static string PermissionToken(EffectivePermissionLevel permission)
        => permission switch
        {
            EffectivePermissionLevel.Read => "read",
            EffectivePermissionLevel.Write => "write",
            EffectivePermissionLevel.Administer => "administer",
            _ => "read",
        };

    private static void AddLifecycleSuccessHeaders(HttpContext httpContext, FolderLifecycleStatusQueryResult result)
    {
        // Only invoked on the Allowed branch — OpenAPI declares these headers only on the
        // 200 response. Writing them on denial paths would leak that the lifecycle handler
        // was reached vs other handlers.
        if (!string.IsNullOrWhiteSpace(result.CorrelationId)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
        {
            httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
        }

        if (!string.IsNullOrWhiteSpace(result.Freshness.ReadConsistency)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.Freshness.ReadConsistency))
        {
            httpContext.Response.Headers[FreshnessHeaderName] = result.Freshness.ReadConsistency;
        }
    }

    private static void AddBranchRefPolicySuccessHeaders(HttpContext httpContext, BranchRefPolicyQueryResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.CorrelationId)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
        {
            httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
        }

        if (!string.IsNullOrWhiteSpace(result.Freshness.ReadConsistency)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.Freshness.ReadConsistency))
        {
            httpContext.Response.Headers[FreshnessHeaderName] = result.Freshness.ReadConsistency;
        }
    }

    private static IResult ToRepositoryBindingHttpResult(
        HttpContext httpContext,
        FolderLifecycleStatusQueryResult result,
        string folderId,
        string repositoryBindingId,
        string? correlationId,
        string? taskId)
    {
        if (result.AuthorizationDenial is not null)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(result.AuthorizationDenial);
        }

        switch (result.Code)
        {
            case FolderLifecycleStatusResultCode.Allowed:
                string? bindingState = MapRepositoryBindingState(result.LifecycleState);

                // Safe 404 when there is no binding, the binding metadata is incomplete, the
                // lifecycle state has no repository-binding projection, or the requested id does
                // not match the folder's bound repository (id mismatch is indistinguishable from
                // a nonexistent binding).
                if (string.IsNullOrWhiteSpace(result.RepositoryBindingId)
                    || string.IsNullOrWhiteSpace(result.ProviderBindingRef)
                    || bindingState is null
                    || !string.Equals(result.RepositoryBindingId, repositoryBindingId, StringComparison.Ordinal))
                {
                    return FolderProblemDetailsFactory.ForDomain(
                        StatusCodes.Status404NotFound,
                        category: "not_found",
                        code: "not_found",
                        retryable: false,
                        correlationId: correlationId,
                        taskId: taskId);
                }

                if (!string.IsNullOrWhiteSpace(result.CorrelationId) && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
                {
                    httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
                }

                httpContext.Response.Headers[FreshnessHeaderName] = EventuallyConsistent;
                bool repoBindingWithheld = ConfidentialCorrelationToken.TryParse(result.RepositoryBindingId, out _)
                    || ConfidentialCorrelationToken.TryParse(result.ProviderBindingRef, out _);
                if (!repoBindingWithheld)
                {
                    IConfidentialOperationPolicySource? policySource = httpContext.RequestServices.GetService<IConfidentialOperationPolicySource>();
                    ITenantContextAccessor? tenantAccessor = httpContext.RequestServices.GetService<ITenantContextAccessor>();
                    if (policySource is not null && !string.IsNullOrWhiteSpace(tenantAccessor?.AuthoritativeTenantId))
                    {
                        ConfidentialOperationPolicySnapshot confidentialPolicy = policySource.ResolveForTenant(tenantAccessor.AuthoritativeTenantId);
                        repoBindingWithheld = confidentialPolicy.IsPolicyValid
                            && confidentialPolicy.IsConfidentialModeActive
                            && confidentialPolicy.IsFieldConfidential(ConfidentialOperationalFieldCatalog.RepositoryName);
                    }
                }

                return Results.Json(
                    new RepositoryBindingResponse(
                        result.RepositoryBindingId,
                        folderId,
                        result.ProviderBindingRef,
                        bindingState,
                        "tenant_sensitive",
                        new FreshnessMetadataResponse(
                            EventuallyConsistent,
                            result.Freshness.ObservedAt,
                            result.Freshness.ProjectionWatermark,
                            result.Freshness.Stale),
                        repoBindingWithheld ? ConfidentialDisclosureStateExtensions.WithheldWireValue : null),
                    FoldersServerJsonOptions.Response);

            case FolderLifecycleStatusResultCode.AuthenticationRequired:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status401Unauthorized,
                    category: "authentication_failure",
                    code: "authentication_failure",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.NotFoundSafe:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status404NotFound,
                    category: "not_found",
                    code: "not_found",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.ProjectionStale:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_stale",
                    code: "projection_stale",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.ProjectionUnavailable:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "projection_unavailable",
                    code: "projection_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.ReadModelUnavailable:
            case FolderLifecycleStatusResultCode.ArchiveStateUnsupported:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status503ServiceUnavailable,
                    category: "read_model_unavailable",
                    code: "read_model_unavailable",
                    retryable: true,
                    correlationId: correlationId,
                    taskId: taskId);

            case FolderLifecycleStatusResultCode.AuthorizationDenied:
            default:
                return FolderProblemDetailsFactory.ForDomain(
                    StatusCodes.Status403Forbidden,
                    category: "tenant_access_denied",
                    code: "denied_safe",
                    retryable: false,
                    correlationId: correlationId,
                    taskId: taskId);
        }
    }

    // Maps the folder lifecycle-status projection's repository lifecycle string onto the
    // canonical RepositoryBinding.bindingState enum (story 8.1 DD5). A Bound repository is
    // surfaced by the lifecycle handler as "ready" (active) or "inaccessible" (archived).
    /// <summary>Maps folder lifecycle state to the canonical repository binding state.</summary>
    internal static string? MapRepositoryBindingState(string? lifecycleState)
        => lifecycleState switch
        {
            "requested" => "requested",
            "ready" => "bound",
            "inaccessible" => "bound",
            "failed" => "failed",
            "unknown_provider_outcome" => "unknown_provider_outcome",
            "reconciliation_required" => "reconciliation_required",
            _ => null,
        };

    private static void AddWorkspaceLockSuccessHeaders(HttpContext httpContext, WorkspaceLockStatusQueryResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.CorrelationId)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
        {
            httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
        }

        if (!string.IsNullOrWhiteSpace(result.Freshness.ReadConsistency)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.Freshness.ReadConsistency))
        {
            httpContext.Response.Headers[FreshnessHeaderName] = result.Freshness.ReadConsistency;
        }
    }

    private static void AddWorkspaceStatusSuccessHeaders(HttpContext httpContext, WorkspaceStatusQueryResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.CorrelationId)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
        {
            httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
        }

        if (!string.IsNullOrWhiteSpace(result.Freshness.ReadConsistency)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.Freshness.ReadConsistency))
        {
            httpContext.Response.Headers[FreshnessHeaderName] = result.Freshness.ReadConsistency;
        }
    }

    private static void AddWorkspaceCleanupStatusSuccessHeaders(HttpContext httpContext, WorkspaceCleanupStatusQueryResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.CorrelationId)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
        {
            httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
        }

        if (!string.IsNullOrWhiteSpace(result.Freshness.ReadConsistency)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.Freshness.ReadConsistency))
        {
            httpContext.Response.Headers[FreshnessHeaderName] = result.Freshness.ReadConsistency;
        }
    }

    private static void AddFileContextSuccessHeaders(HttpContext httpContext, WorkspaceFileContextQueryResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.CorrelationId)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.CorrelationId))
        {
            httpContext.Response.Headers["X-Correlation-Id"] = result.CorrelationId;
        }

        if (!string.IsNullOrWhiteSpace(result.Freshness.ReadConsistency)
            && FolderHttpHeaderReader.IsSafeHeaderValue(result.Freshness.ReadConsistency))
        {
            httpContext.Response.Headers[FreshnessHeaderName] = result.Freshness.ReadConsistency;
        }
    }

    private static bool TryReadString(JsonElement root, string propertyName, out string? value)
    {
        value = root.TryGetProperty(propertyName, out JsonElement property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
        return !string.IsNullOrWhiteSpace(value);
    }

    private enum FileMutationRequestValidationResult
    {
        Accepted,
        ValidationFailed,
        PathValidationFailed,
        InputLimitExceeded,
        ContentLimitExceeded,
    }

    private sealed record FileMutationTransportValidation(
        FileMutationRequestValidationResult Result,
        string? MediaType,
        string? TransportEvidenceKind,
        long? ObservedByteLength)
    {
        public bool IsAccepted => Result == FileMutationRequestValidationResult.Accepted;

        public byte[]? Bytes { get; init; }

        public static FileMutationTransportValidation Accepted(
            string? mediaType,
            string? transportEvidenceKind,
            long? observedByteLength)
            => new(
                FileMutationRequestValidationResult.Accepted,
                mediaType,
                transportEvidenceKind,
                observedByteLength);

        public static FileMutationTransportValidation Rejected(FileMutationRequestValidationResult result)
            => new(result, null, null, null);
    }

    private sealed record ArchiveFolderHttpRequest(
        string? RequestSchemaVersion,
        string? ArchiveReasonCode);

    private sealed record CreateFolderHttpRequest(
        string? RequestSchemaVersion,
        string? ParentFolderId,
        FolderMetadataHttpRequest? FolderMetadata);

    private sealed record CreateFolderGatewayPayload(
        string? RequestSchemaVersion,
        string? FolderId,
        string? ParentFolderId,
        FolderMetadataHttpRequest? FolderMetadata);

    private sealed record UpdateFolderAclEntryHttpRequest(
        string? RequestSchemaVersion,
        string? SubjectRef,
        string? PermissionLevel,
        string? Effect);

    private sealed record FolderAccessGatewayPayload(
        string? RequestSchemaVersion,
        IReadOnlyList<FolderAccessOperationPayloadDto> Operations);

    private sealed record FolderAccessOperationPayloadDto(
        string PrincipalKind,
        string PrincipalId,
        string Action);

    private sealed record ConfigureProviderBindingHttpRequest(
        string? RequestSchemaVersion,
        string? ProviderFamilyRef,
        string? CapabilityProfileRef,
        string? NonSecretCredentialReference);

    private sealed record ConfigureProviderBindingGatewayPayload(
        string? RequestSchemaVersion,
        string? ProviderBindingRef,
        string? ProviderFamilyRef,
        string? CapabilityProfileRef,
        string? NonSecretCredentialReference);

    private sealed record FolderAclEntryListResponse(
        IReadOnlyList<FolderAclEntryResponse> Items,
        PaginationMetadataResponse Page,
        FreshnessMetadataResponse Freshness);

    private sealed record FolderAclEntryResponse(
        string AclEntryId,
        string SubjectRef,
        string PermissionLevel,
        string Effect);

    private sealed record PaginationMetadataResponse(
        string? Cursor,
        int Limit,
        bool IsTruncated,
        string? TruncatedReason);

    private sealed record CreateRepositoryBackedFolderHttpRequest(
        string? RequestSchemaVersion,
        string? FolderId,
        string? ProviderBindingRef,
        string? RepositoryProfileRef,
        FolderMetadataHttpRequest? FolderMetadata,
        BranchRefPolicyHttpRequest? BranchRefPolicy);

    private sealed record BindRepositoryHttpRequest(
        string? RequestSchemaVersion,
        string? ProviderBindingRef,
        string? ExternalRepositoryRef,
        BranchRefPolicyHttpRequest? BranchRefPolicy);

    private sealed record PrepareWorkspaceHttpRequest(
        string? RequestSchemaVersion,
        string? RepositoryBindingId,
        string? BranchRefPolicyRef,
        string? WorkspacePolicyRef);

    private sealed record LockWorkspaceHttpRequest(
        string? RequestSchemaVersion,
        string? LockIntent,
        int? RequestedLeaseSeconds);

    private sealed record ReleaseWorkspaceLockHttpRequest(
        string? RequestSchemaVersion,
        string? LockId,
        string? LockOwnershipProof,
        string? ReleaseReasonCode);

    private sealed record PathMetadataHttpRequest(
        string? NormalizedPath,
        string? DisplayName,
        string? PathPolicyClass,
        string? UnicodeNormalization);

    private sealed record FileMutationHttpRequest(
        string? RequestSchemaVersion,
        string? OperationId,
        string? FileOperationKind,
        string? TransportOperation,
        PathMetadataHttpRequest? PathMetadata,
        string? ContentHashReference,
        long? ByteLength,
        JsonElement? InlineContent,
        JsonElement? StreamDescriptor)
    {
        public string? OwnerFileId { get; init; }
        public long? ExpectedFileVersion { get; init; }
        public long? ExpectedLockFence { get; init; }
    }

    private sealed record CommitWorkspaceHttpRequest(
        string? RequestSchemaVersion,
        string? OperationId,
        string? TaskId,
        string? BranchRefTarget,
        string? ChangedPathMetadataDigest,
        string? AuthorMetadataReference,
        string? CommitMessageClassification,
        IReadOnlyList<string>? AuditMetadataKeys);

    private sealed record CreateRepositoryBackedFolderGatewayPayload(
        string? RequestSchemaVersion,
        string? FolderId,
        string? RepositoryBindingId,
        string? ProviderBindingRef,
        string? RepositoryProfileRef,
        FolderMetadataHttpRequest? FolderMetadata,
        BranchRefPolicyHttpRequest? BranchRefPolicy,
        string? CredentialScopeClass);

    private sealed record PrepareWorkspaceGatewayPayload(
        string? RequestSchemaVersion,
        string WorkspaceId,
        string? RepositoryBindingId,
        string? BranchRefPolicyRef,
        string? WorkspacePolicyRef,
        string TaskId);

    private sealed record LockWorkspaceGatewayPayload(
        string? RequestSchemaVersion,
        string WorkspaceId,
        string? LockIntent,
        int? RequestedLeaseSeconds,
        string TaskId);

    private sealed record ReleaseWorkspaceLockGatewayPayload(
        string? RequestSchemaVersion,
        string WorkspaceId,
        string? LockId,
        string? LockOwnershipProof,
        string? ReleaseReasonCode,
        string TaskId);

    private sealed record FileMutationGatewayPayload(
        string? RequestSchemaVersion,
        string WorkspaceId,
        string? OperationId,
        string? FileOperationKind,
        string? TransportOperation,
        PathMetadataHttpRequest? PathMetadata,
        string? ContentHashReference,
        long? ByteLength,
        string? MediaType,
        string? TransportEvidenceKind,
        long? ObservedByteLength,
        string TaskId)
    {
        public string? AcceptedSdkKey { get; init; }
        public string? ContentReceiptId { get; init; }
        public string? OwnerFileId { get; init; }
        public long? ExpectedFileVersion { get; init; }
        public long? ExpectedLockFence { get; init; }
    }

    private sealed record CommitWorkspaceGatewayPayload(
        string? RequestSchemaVersion,
        string WorkspaceId,
        string? OperationId,
        string? TaskId,
        string? BranchRefTarget,
        string? ChangedPathMetadataDigest,
        string? AuthorMetadataReference,
        string? CommitMessageClassification,
        IReadOnlyList<string>? AuditMetadataKeys);

    private sealed record FolderMetadataHttpRequest(
        string? DisplayName,
        string? MetadataClass);

    private sealed record BranchRefPolicyHttpRequest(
        string? RequestSchemaVersion,
        string? RepositoryBindingId,
        string? PolicyRef,
        string? DefaultRef,
        IReadOnlyList<string>? AllowedRefPatterns,
        IReadOnlyList<string>? ProtectedRefPatterns);

    private sealed record FileMetadataContextHttpRequest(
        string? RequestSchemaVersion,
        IReadOnlyList<PathMetadata>? Paths);

    private sealed record FileSearchContextHttpRequest(
        string? RequestSchemaVersion,
        string? QueryFamily,
        string? QueryText,
        IReadOnlyList<PathMetadata>? RequestedPaths,
        int? Limit,
        string? Cursor);

    private sealed record FileGlobContextHttpRequest(
        string? RequestSchemaVersion,
        string? QueryFamily,
        string? GlobPattern,
        IReadOnlyList<PathMetadata>? RequestedPaths,
        int? Limit,
        string? Cursor);

    private sealed record FileRangeReadContextHttpRequest(
        string? RequestSchemaVersion,
        PathMetadata? Path,
        long? StartOffset,
        long? EndOffset);

    private sealed record ContextIndexSearchHttpRequest(
        string? RequestSchemaVersion,
        string? QueryFamily,
        string? QueryText,
        int? Limit,
        string? Cursor);

    private sealed record ContextIndexSearchResultResponse(
        IReadOnlyList<ContextIndexSearchItemResponse> Items,
        string? NextCursor,
        ContextIndexSearchLimitsResponse Limits,
        FreshnessMetadataResponse Freshness);

    private sealed record ContextIndexSearchItemResponse(
        string FileVersionReference,
        string IndexingStatus,
        string Sensitivity,
        string Redaction,
        double Score);

    private sealed record ContextIndexSearchLimitsResponse(
        string QueryFamily,
        int ConfiguredLimit,
        int ActualCount,
        long ActualBytes,
        long ElapsedMilliseconds,
        bool IsTruncated,
        string TruncatedReason);

    private sealed record FolderIndexingStatusResultResponse(
        IReadOnlyList<FolderIndexingStatusItemResponse> Items,
        bool IsTruncated,
        FreshnessMetadataResponse Freshness);

    private sealed record FolderIndexingStatusItemResponse(
        string FileVersionReference,
        string IndexingStatus,
        string ReasonCode,
        string Sensitivity,
        string Redaction,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CorrelationToken = null);

    private sealed record AcceptedCommandResponse(
        DateTimeOffset AcceptedAt,
        string CorrelationId,
        string TaskId,
        string Status,
        bool IdempotentReplay);

    private sealed record CommitWorkspaceAcceptedResponse(
        DateTimeOffset AcceptedAt,
        string CorrelationId,
        string TaskId,
        string Status,
        bool IdempotentReplay,
        string OperationId,
        string AcceptedCommandState,
        string ProviderOutcomeState,
        RetryEligibilityResponse RetryEligibility);

    private sealed record RetryEligibilityResponse(
        bool Eligible,
        string ReasonCode,
        bool AdvisoryOnly);

    private readonly record struct MutationCommandEnvelope(
        string IdempotencyKey,
        string CorrelationId,
        string TaskId,
        string TenantId);

    private sealed record EffectivePermissionsResponse(
        string FolderId,
        IReadOnlyList<string> Permissions,
        string AuthorizationOutcome,
        FreshnessMetadataResponse Freshness);

    private sealed record FolderLifecycleStatusResponse(
        string FolderId,
        string LifecycleState,
        bool Archived,
        string? RepositoryBindingId,
        string? ProviderBindingRef,
        FreshnessMetadataResponse Freshness);

    private sealed record WorkspaceLockStatusResponse(
        RedactableIdentifierResponse WorkspaceReference,
        string LockState,
        LockLeaseMetadataResponse? Lease,
        WorkspaceRetryEligibilityResponse RetryEligibility,
        FreshnessMetadataResponse Freshness);

    private sealed record RedactableIdentifierResponse(
        string Value,
        string Classification,
        RedactionMetadataResponse Redaction);

    private sealed record RedactionMetadataResponse(
        string Visibility,
        string ReasonCode);

    private sealed record LockLeaseMetadataResponse(
        string LockId,
        string LeaseStatus,
        DateTimeOffset AcquiredAt,
        DateTimeOffset EffectiveAt,
        DateTimeOffset ExpiresAt,
        string? HolderRef, long? LockFence);

    private sealed record WorkspaceRetryEligibilityResponse(
        bool Retryable,
        int? RetryAfterSeconds,
        string ReasonCode,
        string? CorrelationId,
        string? TaskId,
        string CurrentState,
        FreshnessMetadataResponse Freshness);

    private sealed record RepositoryBindingResponse(
        string RepositoryBindingId,
        string FolderId,
        string ProviderBindingRef,
        string BindingState,
        string SensitiveMetadataTier,
        FreshnessMetadataResponse Freshness,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Disclosure = null);

    private sealed record WorkspaceTransitionEvidenceResponse(
        string WorkspaceId,
        string CurrentState,
        WorkspaceTransitionAttemptResponse AttemptedTransition,
        string Result,
        string ReasonCode,
        DateTimeOffset EvidenceAt,
        string? CorrelationId,
        string? TaskId,
        LockLeaseMetadataResponse? LockEvidence,
        IReadOnlyDictionary<string, DateTimeOffset> AuditMetadata,
        FreshnessMetadataResponse Freshness);

    private sealed record WorkspaceTransitionAttemptResponse(
        string FromState,
        string EventName,
        string ToState);

    private sealed record WorkspaceStatusResponse(
        string FolderId,
        string WorkspaceId,
        string CurrentState,
        WorkspaceAcceptedCommandState? AcceptedCommandState,
        WorkspaceProjectedState ProjectedState,
        WorkspaceProviderOutcomeResponse ProviderOutcome,
        WorkspaceStatusRetryEligibility RetryEligibility,
        WorkspaceStatusRetryAfter? RetryAfter,
        FreshnessMetadataResponse Freshness,
        WorkspaceProjectionLag ProjectionLag,
        string? LastFailureCategory);

    private sealed record WorkspaceProviderOutcomeResponse(
        string OperationId,
        string State,
        string SanitizedStatusClass,
        string ProviderCorrelationReference,
        WorkspaceStatusRetryEligibility RetryEligibility,
        WorkspaceStatusRetryAfter? RetryAfter,
        FreshnessMetadataResponse Freshness);

    private sealed record TaskStatusResponse(
        string TaskId,
        string CurrentState,
        string? TerminalState,
        string? LastOperationId,
        string? LastFailureCategory,
        WorkspaceStatusRetryEligibility RetryEligibility,
        WorkspaceStatusRetryAfter? RetryAfter,
        FreshnessMetadataResponse Freshness);

    private sealed record CommitEvidenceResponse(
        string OperationId,
        string CommitResultStatus,
        string CommitReferenceClassification,
        string ChangedPathMetadataDigest,
        string ProviderCorrelationReference,
        RedactionMetadataResponse Redaction,
        IReadOnlyList<string> AuditMetadataKeys,
        FreshnessMetadataResponse Freshness,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Disclosure = null);

    private sealed record ReconciliationStatusResponse(
        string ReconciliationId,
        string OperationId,
        string State,
        string FinalStateEvidence,
        bool EscalationRequired,
        WorkspaceStatusRetryEligibility RetryEligibility,
        WorkspaceStatusRetryAfter? RetryAfter,
        FreshnessMetadataResponse Freshness);

    private sealed record WorkspaceCleanupStatusResponse(
        string FolderId,
        string WorkspaceId,
        string? TaskId,
        string Status,
        string ReasonCode,
        WorkspaceStatusRetryEligibility RetryEligibility,
        FreshnessMetadataResponse Freshness,
        string? CorrelationId,
        DateTimeOffset? ObservedAt,
        DateTimeOffset? LastAttemptedAt);

    private sealed record BranchRefPolicyResponse(
        string RequestSchemaVersion,
        string RepositoryBindingId,
        string PolicyRef,
        string DefaultRef,
        IReadOnlyList<string> AllowedRefPatterns,
        IReadOnlyList<string>? ProtectedRefPatterns,
        FreshnessMetadataResponse Freshness,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Disclosure = null);

    private sealed record FileTreeResultResponse(
        IReadOnlyList<WorkspaceFileContextItem> Items,
        WorkspaceFileContextPage Page,
        WorkspaceFileContextLimits Limits,
        FreshnessMetadataResponse Freshness);

    private sealed record FileMetadataResultResponse(
        IReadOnlyList<WorkspaceFileContextItem> Items,
        WorkspaceFileContextLimits Limits,
        FreshnessMetadataResponse Freshness);

    private sealed record FileRangeReadResultResponse(
        PathMetadata Path,
        WorkspaceFileContextRange Range,
        string ContentBytes,
        WorkspaceFileContextLimits Limits,
        FreshnessMetadataResponse Freshness);

    private sealed record FreshnessMetadataResponse(
        string ReadConsistency,
        DateTimeOffset ObservedAt,
        string? ProjectionWatermark,
        bool Stale);

    private enum WorkspaceEvidenceKind
    {
        CommitEvidence,
        ProviderOutcome,
        ReconciliationStatus,
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Queries.FolderAccess;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Testing.Authentication;
using Hexalith.Folders.Testing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class FolderDomainProcessorRejectionTests
{
    [Theory]
    [InlineData("duplicate", nameof(FolderResultCode.LockConflict), typeof(DuplicateWorkspaceLockRejected))]
    [InlineData("transition-prepare", nameof(FolderResultCode.StateTransitionInvalid), typeof(WorkspaceTransitionInvalidRejected))]
    [InlineData("transition-commit", nameof(FolderResultCode.StateTransitionInvalid), typeof(WorkspaceTransitionInvalidRejected))]
    [InlineData("transition-lock", nameof(FolderResultCode.StateTransitionInvalid), typeof(WorkspaceTransitionInvalidRejected))]
    [InlineData("transition-release", nameof(FolderResultCode.StateTransitionInvalid), typeof(WorkspaceTransitionInvalidRejected))]
    [InlineData("not-owned", nameof(FolderResultCode.LockNotOwned), typeof(FolderCommandRejected))]
    [InlineData("expired", nameof(FolderResultCode.LockExpired), typeof(FolderCommandRejected))]
    [InlineData("unsafe-actor", nameof(FolderResultCode.MalformedEvidence), typeof(FolderCommandRejected))]
    public async Task ProcessorShouldSelectRejectionTypeAndCarryOnlySanitizedResultEvidence(
        string scenario, string expectedCode, Type expectedType)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        WorkspaceContentProductionFixture fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        using IServiceScope scope = fixture.Scope();
        IServiceProvider services = scope.ServiceProvider;
        FolderState state = fixture.State;
        InMemoryFolderRepository repository = services.GetRequiredService<IFolderRepository>().ShouldBeOfType<InMemoryFolderRepository>();
        FolderStreamName stream = FolderStreamName.Create("tenant-a", "folder-a");
        repository.AppendIfFingerprintAbsent(stream, "seed-key", "seed-fingerprint", fixture.Gateway.Events)
            .ShouldBe(FolderAppendOutcome.Appended);
        FolderState before = repository.Load(stream);
        bool release = scenario is "not-owned" or "expired" or "transition-release";
        string action = scenario switch
        {
            "transition-prepare" => WorkspacePreparationService.ActionToken,
            "transition-commit" => WorkspaceCommitService.ActionToken,
            _ => release ? WorkspaceLockReleaseService.ActionToken : WorkspaceLockAcquisitionService.ActionToken,
        };
        string commandType = scenario switch
        {
            "transition-prepare" => FoldersServerModule.PrepareWorkspaceCommandType,
            "transition-commit" => FoldersServerModule.CommitWorkspaceCommandType,
            _ => release ? FoldersServerModule.ReleaseWorkspaceLockCommandType : FoldersServerModule.LockWorkspaceCommandType,
        };
        string principal = scenario == "unsafe-actor" ? "user-token" : "user-a";
        string workspace = scenario.StartsWith("transition", StringComparison.Ordinal) ? "workspace-b" : "workspace-a";
        string proof = FolderCommandValidator.DeriveWorkspaceLockOwnershipProof(
            "tenant-a", "folder-a", workspace, "task-a", state.WorkspaceLockId!);
        if (scenario == "not-owned") proof = "wrong-proof";
        if (scenario == "expired") fixture.Clock.Now = fixture.Clock.Now.AddHours(2);

        object payload = release
            ? new { requestSchemaVersion = "v1", workspaceId = workspace, lockId = state.WorkspaceLockId, lockOwnershipProof = proof, releaseReasonCode = "caller_completed" }
            : new { requestSchemaVersion = "v1", workspaceId = workspace, lockIntent = "exclusive_write", requestedLeaseSeconds = 3600 };
        if (scenario == "transition-prepare") payload = new
        {
            requestSchemaVersion = "v1",
            workspaceId = workspace,
            repositoryBindingId = "binding-a",
            branchRefPolicyRef = "policy-a",
            workspacePolicyRef = "workspace-policy-a",
        };
        if (scenario == "transition-commit") payload = new
        {
            requestSchemaVersion = "v1",
            workspaceId = workspace,
            operationId = "commit-operation-a",
            taskId = "task-a",
            auditMetadataKeys = Array.Empty<string>(),
            authorMetadataReference = "authorref_service",
            branchRefTarget = "branchref_primary",
            commitMessageClassification = "generated_summary",
            changedPathMetadataDigest = "digest_workspace_a",
        };
        CommandEnvelope command = new("rejection-key-a", "tenant-a", "folders", "folder-a",
            commandType,
            JsonSerializer.SerializeToUtf8Bytes(payload), "rejection-correlation-a", null, principal,
            new Dictionary<string, string> { ["taskId"] = "task-a" });

        PreauthorizedRequestContext.Begin(new("tenant-a", principal, "folder-a", null, "tenant-a", action, action, null));
        ILayeredFolderAuthorizationResultAccessor accessor = services.GetRequiredService<ILayeredFolderAuthorizationResultAccessor>();
        try
        {
            LayeredFolderAuthorizationResult authorization = await services.GetRequiredService<LayeredFolderAuthorizationService>()
                .AuthorizeAsync(new("tenant-a", principal, principal, action, LayeredFolderOperationPolicy.Mutation(),
                    EventStoreClaimTransformEvidence.Allowed("tenant-a", principal, [action]), "folder-a",
                    "rejection-correlation-a", "task-a", null, null), TestContext.Current.CancellationToken).ConfigureAwait(true);
            authorization.IsAllowed.ShouldBeTrue();
            accessor.BeginScope(authorization);
            FolderDomainProcessor processor = services.GetServices<IDomainProcessor>().OfType<FolderDomainProcessor>().Single();
            var result = await processor.ProcessAsync(command, null).ConfigureAwait(true);

            result.IsRejection.ShouldBeTrue();
            IEventPayload rejection = result.Events.ShouldHaveSingleItem();
            JsonElement evidence = JsonSerializer.SerializeToElement(rejection, rejection.GetType());
            evidence.GetProperty("Code").GetString().ShouldBe(expectedCode);
            rejection.GetType().ShouldBe(expectedType);
            rejection.ShouldBeAssignableTo<IRejectionEvent>();
            evidence.GetProperty("CommandType").GetString().ShouldBe(command.CommandType);
            evidence.GetProperty("CorrelationId").GetString().ShouldBe(command.CorrelationId);
            evidence.GetProperty("TaskId").GetString().ShouldBe("task-a");
            evidence.GetProperty("IdempotencyKey").GetString().ShouldBe(command.MessageId);
            if (rejection is FolderCommandRejected general)
            {
                general.ManagedTenantId.ShouldBe("tenant-a");
                general.OrganizationId.ShouldBe("tenant-a");
                general.FolderId.ShouldBe("folder-a");
                if (scenario == "unsafe-actor")
                {
                    (general.ActorPrincipalId is null).ShouldBeTrue(
                        "An aggregate-sanitized actor must not be replaced with the raw envelope user.");
                }
                else general.ActorPrincipalId.ShouldBe("user-a");
            }

            repository.EventsAppended.ShouldBe(5);
            repository.Load(stream).ShouldBeSameAs(before);
        }
        finally
        {
            accessor.EndScope();
            PreauthorizedRequestContext.End();
        }
    }

    [Theory]
    [InlineData("tenant")]
    [InlineData("folder")]
    [InlineData("message")]
    [InlineData("correlation")]
    [InlineData("actor")]
    [InlineData("task")]
    public async Task ProcessorShouldRejectTrailingLfBeforeCommandDispatch(string field)
    {
        WorkspaceContentProductionFixture fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        using IServiceScope scope = fixture.Scope();
        FolderDomainProcessor processor = scope.ServiceProvider.GetServices<IDomainProcessor>().OfType<FolderDomainProcessor>().Single();
        CommandEnvelope command = new("key-a", "tenant-a", "folders", "folder-a", "Unsupported.Command",
            JsonSerializer.SerializeToUtf8Bytes(new { }), "correlation-a", null, "user-a",
            new Dictionary<string, string> { ["taskId"] = "task-a" });
        command = field switch
        {
            "tenant" => command with { TenantId = "tenant-a\n" },
            "folder" => command with { AggregateId = "folder-a\n" },
            "message" => command with { MessageId = "key-a\n" },
            "correlation" => command with { CorrelationId = "correlation-a\n" },
            "actor" => command with { UserId = "user-a\n" },
            _ => command with { Extensions = new Dictionary<string, string> { ["taskId"] = "task-a\n" } },
        };

        var result = await processor.ProcessAsync(command, null).ConfigureAwait(true);

        result.IsRejection.ShouldBeTrue();
        FolderCommandRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>();
        rejection.Code.ShouldBe(nameof(FolderResultCode.ValidationFailed));
        JsonElement evidence = JsonSerializer.SerializeToElement(rejection);
        evidence.EnumerateObject().Any(property => property.Value.ValueKind == JsonValueKind.String
            && property.Value.GetString()!.Contains('\n', StringComparison.Ordinal)).ShouldBeFalse(
                "Rejected envelope evidence must not retain a newline.");
    }

    [Fact]
    public async Task UnsupportedCommandShouldUseEnvelopeFallbackWithoutEchoingItsActor()
    {
        WorkspaceContentProductionFixture fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        using IServiceScope scope = fixture.Scope();
        FolderDomainProcessor processor = scope.ServiceProvider.GetServices<IDomainProcessor>().OfType<FolderDomainProcessor>().Single();
        CommandEnvelope command = new("fallback-key-a", "tenant-a", "folders", "folder-a", "Unsupported.Command",
            JsonSerializer.SerializeToUtf8Bytes(new { }), "fallback-correlation-a", null, "user-a",
            new Dictionary<string, string> { ["taskId"] = "fallback-task-a" });

        var result = await processor.ProcessAsync(command, null).ConfigureAwait(true);

        result.IsRejection.ShouldBeTrue();
        FolderCommandRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>();
        rejection.Code.ShouldBe(nameof(FolderResultCode.UnsupportedCommandType));
        rejection.CommandType.ShouldBe(command.CommandType);
        rejection.CorrelationId.ShouldBe(command.CorrelationId);
        rejection.TaskId.ShouldBe("fallback-task-a");
        rejection.IdempotencyKey.ShouldBe(command.MessageId);
        rejection.ActorPrincipalId.ShouldBeNull();
        rejection.ManagedTenantId.ShouldBeNull();
        rejection.OrganizationId.ShouldBeNull();
        rejection.FolderId.ShouldBeNull();
    }

    [Theory]
    [InlineData(FoldersServerModule.ConfigureProviderBindingCommandType, "configure_provider_binding", FoldersServerModule.ConfigureProviderBindingCommandType)]
    [InlineData(FoldersServerModule.CreateFolderCommandType, "create_folder", FoldersServerModule.CreateFolderCommandType)]
    [InlineData(FoldersServerModule.GrantFolderAccessCommandType, "grant_folder_access", FoldersServerModule.GrantFolderAccessCommandType)]
    [InlineData(FoldersServerModule.RevokeFolderAccessCommandType, "revoke_folder_access", FoldersServerModule.RevokeFolderAccessCommandType)]
    [InlineData("Unsupported.Command", "unsupported_command", "Unsupported.Command")]
    [InlineData("Unsupported Command", "unsupported_command", FolderCommandRejected.UnknownCommandTypeSentinel)]
    public async Task ProcessRejectionsShouldClassifyGatewayCommandsAndNormalizeCommandEvidence(
        string commandType, string classification, string expectedEvidence)
    {
        InMemoryFolderAuditObserver audit = new();
        var app = FileContextEndpointTests.BuildProductionApp(builder => builder.Services.AddSingleton<IFolderAuditObserver>(audit));
        await using var cleanup = app.ConfigureAwait(true);
        using IServiceScope scope = app.Services.CreateScope();
        FolderDomainProcessor processor = scope.ServiceProvider.GetServices<IDomainProcessor>().OfType<FolderDomainProcessor>().Single();
        CommandEnvelope command = new("key-a", "tenant-a", "folders", "folder-a", commandType,
            "{}"u8.ToArray(), "correlation-a\n", null, "user-a", new Dictionary<string, string> { ["taskId"] = "task-a" });

        DomainResult result = await processor.ProcessAsync(command, null).ConfigureAwait(true);

        result.IsRejection.ShouldBeTrue();
        FolderCommandRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>();
        rejection.Code.ShouldBe(nameof(FolderResultCode.ValidationFailed));
        rejection.CommandType.ShouldBe(expectedEvidence);
        FolderAuditObservation observation = audit.Observations.ShouldHaveSingleItem();
        observation.OperationKind.ShouldBe(FolderAuditOperationKind.ProcessCommand);
        observation.Result.ShouldBe(FolderAuditResult.Rejected);
        observation.Classifications["command.type"].ShouldBe(classification);
    }

    [Theory]
    [InlineData(FoldersServerModule.PrepareWorkspaceCommandType)]
    [InlineData(FoldersServerModule.LockWorkspaceCommandType)]
    [InlineData(FoldersServerModule.ReleaseWorkspaceLockCommandType)]
    [InlineData(FoldersServerModule.MutateFilesCommandType)]
    public async Task LegacyV1CommandsWithMismatchedPayloadTaskIdShouldRejectWithValidationFailed(string commandType)
    {
        WorkspaceContentProductionFixture fixture = await WorkspaceContentProductionFixture.CreateAsync().ConfigureAwait(true);
        await using var cleanup = fixture.ConfigureAwait(true);
        using IServiceScope scope = fixture.Scope();
        IServiceProvider services = scope.ServiceProvider;
        FolderState state = fixture.State;
        InMemoryFolderRepository repository = services.GetRequiredService<IFolderRepository>().ShouldBeOfType<InMemoryFolderRepository>();
        FolderStreamName stream = FolderStreamName.Create("tenant-a", "folder-a");
        repository.AppendIfFingerprintAbsent(stream, "seed-key", "seed-fingerprint", fixture.Gateway.Events)
            .ShouldBe(FolderAppendOutcome.Appended);
        FolderState before = repository.Load(stream);

        string action = commandType switch
        {
            FoldersServerModule.PrepareWorkspaceCommandType => WorkspacePreparationService.ActionToken,
            FoldersServerModule.LockWorkspaceCommandType => WorkspaceLockAcquisitionService.ActionToken,
            FoldersServerModule.ReleaseWorkspaceLockCommandType => WorkspaceLockReleaseService.ActionToken,
            FoldersServerModule.MutateFilesCommandType => WorkspaceFileMutationService.ActionToken,
            _ => throw new ArgumentOutOfRangeException(nameof(commandType)),
        };

        string proof = FolderCommandValidator.DeriveWorkspaceLockOwnershipProof(
            "tenant-a", "folder-a", "workspace-a", "task-a", state.WorkspaceLockId!);

        object payload = commandType switch
        {
            FoldersServerModule.PrepareWorkspaceCommandType => new
            {
                requestSchemaVersion = "v1",
                workspaceId = "workspace-a",
                repositoryBindingId = "binding-a",
                branchRefPolicyRef = "policy-a",
                workspacePolicyRef = "workspace-policy-a",
                taskId = "task-mismatch",
            },
            FoldersServerModule.LockWorkspaceCommandType => new
            {
                requestSchemaVersion = "v1",
                workspaceId = "workspace-a",
                lockIntent = "exclusive_write",
                requestedLeaseSeconds = 3600,
                taskId = "task-mismatch",
            },
            FoldersServerModule.ReleaseWorkspaceLockCommandType => new
            {
                requestSchemaVersion = "v1",
                workspaceId = "workspace-a",
                lockId = state.WorkspaceLockId,
                lockOwnershipProof = proof,
                releaseReasonCode = "caller_completed",
                taskId = "task-mismatch",
            },
            FoldersServerModule.MutateFilesCommandType => new
            {
                requestSchemaVersion = "v1",
                workspaceId = "workspace-a",
                operationId = "file-op-1",
                fileOperationKind = "remove",
                transportOperation = "metadataOnlyRemoval",
                pathMetadata = new
                {
                    normalizedPath = "docs/readme.md",
                    displayName = "readme.md",
                    pathPolicyClass = "content_allowed",
                    unicodeNormalization = "NFC",
                },
                taskId = "task-mismatch",
            },
            _ => throw new ArgumentOutOfRangeException(nameof(commandType)),
        };

        CommandEnvelope command = new(
            "v1-task-mismatch-key",
            "tenant-a",
            "folders",
            "folder-a",
            commandType,
            JsonSerializer.SerializeToUtf8Bytes(payload),
            "v1-task-mismatch-corr",
            null,
            "user-a",
            new Dictionary<string, string> { ["taskId"] = "task-a" });

        PreauthorizedRequestContext.Begin(new("tenant-a", "user-a", "folder-a", null, "tenant-a", action, action, null));
        ILayeredFolderAuthorizationResultAccessor accessor = services.GetRequiredService<ILayeredFolderAuthorizationResultAccessor>();
        try
        {
            LayeredFolderAuthorizationResult authorization = await services.GetRequiredService<LayeredFolderAuthorizationService>()
                .AuthorizeAsync(new("tenant-a", "user-a", "user-a", action, LayeredFolderOperationPolicy.Mutation(),
                    EventStoreClaimTransformEvidence.Allowed("tenant-a", "user-a", [action]), "folder-a",
                    "v1-task-mismatch-corr", "task-a", null, null), TestContext.Current.CancellationToken).ConfigureAwait(true);
            authorization.IsAllowed.ShouldBeTrue();
            accessor.BeginScope(authorization);
            FolderDomainProcessor processor = services.GetServices<IDomainProcessor>().OfType<FolderDomainProcessor>().Single();

            var result = await processor.ProcessAsync(command, null).ConfigureAwait(true);

            result.IsRejection.ShouldBeTrue();
            FolderCommandRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>();
            rejection.Code.ShouldBe(nameof(FolderResultCode.ValidationFailed));
            repository.EventsAppended.ShouldBe(5);
            repository.Load(stream).ShouldBeSameAs(before);
        }
        finally
        {
            accessor.EndScope();
            PreauthorizedRequestContext.End();
        }
    }

    /// <summary>
    /// Verifies that <see cref="FolderDomainProcessor.MapOrganizationResultCode"/> preserves distinct
    /// <see cref="FolderResultCode.ReplayConflict"/>, <see cref="FolderResultCode.InvalidTenant"/>,
    /// <see cref="FolderResultCode.ReservedTenant"/>, <see cref="FolderResultCode.UnknownTenant"/>,
    /// <see cref="FolderResultCode.DisabledTenant"/>, <see cref="FolderResultCode.TenantMismatch"/>, and
    /// <see cref="FolderResultCode.TenantAccessDenied"/> codes and aligns with
    /// <see cref="FolderCanonicalErrorMapper.ForDomain"/>.
    /// </summary>
    /// <param name="sourceCode">The organization provider-binding result code.</param>
    /// <param name="expectedFolderCode">The expected mapped <see cref="FolderResultCode"/>.</param>
    /// <param name="expectedStatusCode">The expected Domain HTTP status code.</param>
    /// <param name="expectedCategory">The expected canonical error category.</param>
    /// <param name="expectedRetryable">Whether the canonical error is retryable.</param>
    /// <param name="expectedClientAction">The expected canonical client action.</param>
    [Theory]
    [InlineData(OrganizationProviderBindingResultCode.ReplayConflict, FolderResultCode.ReplayConflict, StatusCodes.Status409Conflict, "repository_conflict", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.IdempotencyConflict, FolderResultCode.IdempotencyConflict, StatusCodes.Status409Conflict, "idempotency_conflict", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.DuplicateConflict, FolderResultCode.IdempotencyConflict, StatusCodes.Status409Conflict, "idempotency_conflict", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.InvalidTenant, FolderResultCode.InvalidTenant, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.ReservedTenant, FolderResultCode.ReservedTenant, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.UnknownTenant, FolderResultCode.UnknownTenant, StatusCodes.Status403Forbidden, "tenant_access_denied", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.DisabledTenant, FolderResultCode.DisabledTenant, StatusCodes.Status403Forbidden, "tenant_access_denied", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.TenantMismatch, FolderResultCode.TenantMismatch, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.TenantAccessDenied, FolderResultCode.TenantAccessDenied, StatusCodes.Status403Forbidden, "tenant_access_denied", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.MissingPermission, FolderResultCode.FolderAclDenied, StatusCodes.Status403Forbidden, "folder_acl_denied", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.StaleProjection, FolderResultCode.StaleProjection, StatusCodes.Status503ServiceUnavailable, "projection_stale", true, "retry")]
    [InlineData(OrganizationProviderBindingResultCode.UnavailableProjection, FolderResultCode.UnavailableProjection, StatusCodes.Status503ServiceUnavailable, "projection_unavailable", true, "retry")]
    [InlineData(OrganizationProviderBindingResultCode.MissingAuthoritativeTenant, FolderResultCode.MissingAuthoritativeTenant, StatusCodes.Status401Unauthorized, "authentication_failure", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.MalformedEvidence, FolderResultCode.MalformedEvidence, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.UnsupportedProviderKind, FolderResultCode.ValidationFailed, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.InvalidProviderBindingReference, FolderResultCode.ValidationFailed, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.InvalidCredentialReference, FolderResultCode.ValidationFailed, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.InvalidPolicy, FolderResultCode.ValidationFailed, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.InvalidOrganization, FolderResultCode.ValidationFailed, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationProviderBindingResultCode.ForbiddenCredentialMaterial, FolderResultCode.ValidationFailed, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    public void MapOrganizationResultCodeShouldPreserveDistinctResultCodes(
        OrganizationProviderBindingResultCode sourceCode,
        FolderResultCode expectedFolderCode,
        int expectedStatusCode,
        string expectedCategory,
        bool expectedRetryable,
        string expectedClientAction)
    {
        FolderResultCode mapped = FolderDomainProcessor.MapOrganizationResultCode(sourceCode);
        mapped.ShouldBe(expectedFolderCode);

        (int statusCode, string category, bool retryable, string clientAction) =
            FolderCanonicalErrorMapper.ForDomain(mapped);
        statusCode.ShouldBe(expectedStatusCode);
        category.ShouldBe(expectedCategory);
        retryable.ShouldBe(expectedRetryable);
        clientAction.ShouldBe(expectedClientAction);
    }

    /// <summary>
    /// Verifies that an unrecognized <see cref="OrganizationProviderBindingResultCode"/> fails closed to
    /// <see cref="FolderResultCode.TenantAccessDenied"/> and stamps
    /// <see cref="FolderDomainProcessor.OrganizationProviderBindingUnknownResultCodeTag"/> on the active
    /// <see cref="Activity"/>, whereas explicit codes do not stamp the unknown-code tag.
    /// </summary>
    [Fact]
    public void MapOrganizationResultCodeShouldTagUnknownResultCodeOnCurrentActivity()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.ReplayConflict)
                .ShouldBe(FolderResultCode.ReplayConflict);
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.InvalidTenant)
                .ShouldBe(FolderResultCode.InvalidTenant);
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.ReservedTenant)
                .ShouldBe(FolderResultCode.ReservedTenant);
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.UnknownTenant)
                .ShouldBe(FolderResultCode.UnknownTenant);
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.DisabledTenant)
                .ShouldBe(FolderResultCode.DisabledTenant);
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.TenantMismatch)
                .ShouldBe(FolderResultCode.TenantMismatch);
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.TenantAccessDenied)
                .ShouldBe(FolderResultCode.TenantAccessDenied);
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.MissingPermission)
                .ShouldBe(FolderResultCode.FolderAclDenied);
            FolderDomainProcessor.MapOrganizationResultCode(OrganizationProviderBindingResultCode.InvalidOrganization)
                .ShouldBe(FolderResultCode.ValidationFailed);
            activity.GetTagItem(FolderDomainProcessor.OrganizationProviderBindingUnknownResultCodeTag).ShouldBeNull();

            OrganizationProviderBindingResultCode unknownCode = (OrganizationProviderBindingResultCode)9999;
            FolderDomainProcessor.MapOrganizationResultCode(unknownCode)
                .ShouldBe(FolderResultCode.TenantAccessDenied);
            activity.GetTagItem(FolderDomainProcessor.OrganizationProviderBindingUnknownResultCodeTag).ShouldBe("9999");
        }
    }

    /// <summary>
    /// Verifies that <see cref="FolderDomainProcessor.RejectOrganizationProviderBinding"/> emits a
    /// <see cref="FolderCommandRejected"/> event and OpenTelemetry <c>hexalith.folders.rejection.result_code</c>
    /// tag carrying the distinct <see cref="FolderResultCode"/> string for each organization provider-binding
    /// rejection code.
    /// </summary>
    /// <param name="sourceCode">The organization provider-binding rejection code.</param>
    /// <param name="expectedFolderCode">The expected distinct <see cref="FolderResultCode"/>.</param>
    /// <param name="expectedStatusCode">The expected HTTP status code from <see cref="FolderCanonicalErrorMapper.ForDomain"/>.</param>
    /// <param name="expectedCategory">The expected canonical category from <see cref="FolderCanonicalErrorMapper.ForDomain"/>.</param>
    [Theory]
    [InlineData(OrganizationProviderBindingResultCode.ReplayConflict, FolderResultCode.ReplayConflict, StatusCodes.Status409Conflict, "repository_conflict")]
    [InlineData(OrganizationProviderBindingResultCode.IdempotencyConflict, FolderResultCode.IdempotencyConflict, StatusCodes.Status409Conflict, "idempotency_conflict")]
    [InlineData(OrganizationProviderBindingResultCode.InvalidTenant, FolderResultCode.InvalidTenant, StatusCodes.Status400BadRequest, "validation_error")]
    [InlineData(OrganizationProviderBindingResultCode.ReservedTenant, FolderResultCode.ReservedTenant, StatusCodes.Status400BadRequest, "validation_error")]
    [InlineData(OrganizationProviderBindingResultCode.UnknownTenant, FolderResultCode.UnknownTenant, StatusCodes.Status403Forbidden, "tenant_access_denied")]
    [InlineData(OrganizationProviderBindingResultCode.DisabledTenant, FolderResultCode.DisabledTenant, StatusCodes.Status403Forbidden, "tenant_access_denied")]
    [InlineData(OrganizationProviderBindingResultCode.TenantMismatch, FolderResultCode.TenantMismatch, StatusCodes.Status400BadRequest, "validation_error")]
    [InlineData(OrganizationProviderBindingResultCode.TenantAccessDenied, FolderResultCode.TenantAccessDenied, StatusCodes.Status403Forbidden, "tenant_access_denied")]
    [InlineData(OrganizationProviderBindingResultCode.MissingPermission, FolderResultCode.FolderAclDenied, StatusCodes.Status403Forbidden, "folder_acl_denied")]
    public void RejectOrganizationProviderBindingShouldEmitDistinctFolderCommandRejectedCodeAndOtelTag(
        OrganizationProviderBindingResultCode sourceCode,
        FolderResultCode expectedFolderCode,
        int expectedStatusCode,
        string expectedCategory)
    {
        CommandEnvelope envelope = CreateConfigureProviderBindingEnvelope(
            messageId: "message-provider-binding-rejection",
            providerFamilyRef: "github",
            nonSecretCredentialReference: "credential-ref-a");

        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            DomainResult result = FolderDomainProcessor.RejectOrganizationProviderBinding(envelope, sourceCode);

            result.IsRejection.ShouldBeTrue();
            FolderCommandRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>();
            rejection.Code.ShouldBe(expectedFolderCode.ToString());
            rejection.CommandType.ShouldBe(envelope.CommandType);
            rejection.CorrelationId.ShouldBe(envelope.CorrelationId);
            rejection.TaskId.ShouldBe("task-a");
            rejection.IdempotencyKey.ShouldBe(envelope.MessageId);
            activity.GetTagItem("hexalith.folders.rejection.result_code").ShouldBe(expectedFolderCode.ToString());
            activity.GetTagItem(FolderDomainProcessor.OrganizationProviderBindingUnknownResultCodeTag).ShouldBeNull();
        }

        (int statusCode, string category, bool retryable, string clientAction) =
            FolderCanonicalErrorMapper.ForDomain(expectedFolderCode);
        statusCode.ShouldBe(expectedStatusCode);
        category.ShouldBe(expectedCategory);
        retryable.ShouldBeFalse();
        clientAction.ShouldBe("no_action");
    }

    /// <summary>
    /// Verifies on the real <c>/process</c> HTTP pipeline that <c>ConfigureProviderBinding</c> rejections
    /// preserve distinct <see cref="FolderResultCode.TenantAccessDenied"/> vs <see cref="FolderResultCode.FolderAclDenied"/>,
    /// <see cref="FolderResultCode.IdempotencyConflict"/> (distinct from <see cref="FolderResultCode.ReplayConflict"/>),
    /// and <see cref="FolderResultCode.ValidationFailed"/> wire codes and OpenTelemetry tags without persisting events.
    /// </summary>
    [Fact]
    public async Task ProcessRouteConfigureProviderBindingRejectionsShouldEmitDistinctWireCodeAndOtelTag()
    {
        string sourceName = $"Hexalith.Folders.Server.Tests.ProviderBindingProcess.{Guid.NewGuid():N}";
        using ActivitySource source = new(sourceName);
        using ActivityListener listener = new()
        {
            ShouldListenTo = candidate => string.Equals(candidate.Name, sourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);

        // 1. Tenant access denial inside ConfigureProviderBindingService emits TenantAccessDenied (not FolderAclDenied).
        List<object?> tenantDenialTags = [];
        InMemoryOrganizationProviderBindingRepository tenantDenialRepository = new();
        await using (WebApplication app = CreateConfigureProviderBindingProcessApp(
            new ChangingTenantAccessProjectionStore("disabled", failureRead: 2),
            tenantDenialRepository,
            evidence: null,
            configurePipeline: webApp => webApp.Use(async (_, next) =>
            {
                using Activity? requestActivity = source.StartActivity("provider-binding-tenant-denied");
                await next().ConfigureAwait(false);
                tenantDenialTags.Add(requestActivity?.GetTagItem("hexalith.folders.rejection.result_code"));
            })))
        {
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            try
            {
                using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
                CommandEnvelope envelope = CreateConfigureProviderBindingEnvelope(
                    messageId: "message-tenant-denied",
                    providerFamilyRef: "github",
                    nonSecretCredentialReference: "credential-ref-a");
                using HttpResponseMessage response = await client.PostAsJsonAsync(
                    FoldersServerModule.ProcessRoute,
                    new DomainServiceRequest(envelope, CurrentState: null),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);

                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                    TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                wire.IsRejection.ShouldBeTrue();
                string? code = JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                    .GetProperty("Code").GetString();
                code.ShouldBe(nameof(FolderResultCode.TenantAccessDenied));
                code.ShouldNotBe(nameof(FolderResultCode.FolderAclDenied));
                tenantDenialRepository.EventsAppended.ShouldBe(0);
                tenantDenialTags.ShouldBe([nameof(FolderResultCode.TenantAccessDenied)]);
            }
            finally
            {
                await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            }
        }

        // 2. Folder ACL missing permission inside ConfigureProviderBindingService still emits FolderAclDenied.
        List<object?> aclDenialTags = [];
        InMemoryOrganizationProviderBindingRepository aclDenialRepository = new();
        await using (WebApplication app = CreateConfigureProviderBindingProcessApp(
            new ChangingTenantAccessProjectionStore("valid", failureRead: 99),
            aclDenialRepository,
            evidence: new ChangingOrganizationAclPermissionEvidenceProvider(),
            configurePipeline: webApp => webApp.Use(async (_, next) =>
            {
                using Activity? requestActivity = source.StartActivity("provider-binding-acl-denied");
                await next().ConfigureAwait(false);
                aclDenialTags.Add(requestActivity?.GetTagItem("hexalith.folders.rejection.result_code"));
            })))
        {
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            try
            {
                using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
                CommandEnvelope envelope = CreateConfigureProviderBindingEnvelope(
                    messageId: "message-acl-denied",
                    providerFamilyRef: "github",
                    nonSecretCredentialReference: "credential-ref-a");
                using HttpResponseMessage response = await client.PostAsJsonAsync(
                    FoldersServerModule.ProcessRoute,
                    new DomainServiceRequest(envelope, CurrentState: null),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);

                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                    TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                wire.IsRejection.ShouldBeTrue();
                string? code = JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                    .GetProperty("Code").GetString();
                code.ShouldBe(nameof(FolderResultCode.FolderAclDenied));
                code.ShouldNotBe(nameof(FolderResultCode.TenantAccessDenied));
                aclDenialRepository.EventsAppended.ShouldBe(0);
                aclDenialTags.ShouldBe([nameof(FolderResultCode.FolderAclDenied)]);
            }
            finally
            {
                await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            }
        }

        // 3. Idempotency conflict remains IdempotencyConflict (distinct from ReplayConflict) and unsupported provider emits ValidationFailed.
        List<object?> conflictAndValidationTags = [];
        InMemoryOrganizationProviderBindingRepository repository = new();
        await using (WebApplication app = CreateConfigureProviderBindingProcessApp(
            new ChangingTenantAccessProjectionStore("valid", failureRead: 99),
            repository,
            evidence: null,
            configurePipeline: webApp => webApp.Use(async (_, next) =>
            {
                using Activity? requestActivity = source.StartActivity("provider-binding-conflict-validation");
                await next().ConfigureAwait(false);
                conflictAndValidationTags.Add(requestActivity?.GetTagItem("hexalith.folders.rejection.result_code"));
            })))
        {
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            try
            {
                using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };

                CommandEnvelope initial = CreateConfigureProviderBindingEnvelope(
                    messageId: "message-binding-seed",
                    providerFamilyRef: "github",
                    nonSecretCredentialReference: "credential-ref-a");
                using (HttpResponseMessage response = await client.PostAsJsonAsync(
                    FoldersServerModule.ProcessRoute,
                    new DomainServiceRequest(initial, CurrentState: null),
                    TestContext.Current.CancellationToken).ConfigureAwait(true))
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.OK);
                    DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                        TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                    wire.IsRejection.ShouldBeFalse();
                    wire.Events.ShouldHaveSingleItem().EventTypeName.ShouldBe(typeof(ProviderBindingConfigured).FullName);
                    repository.EventsAppended.ShouldBe(1);
                }

                CommandEnvelope conflict = CreateConfigureProviderBindingEnvelope(
                    messageId: "message-binding-seed",
                    providerFamilyRef: "github",
                    nonSecretCredentialReference: "credential-ref-b");
                using (HttpResponseMessage response = await client.PostAsJsonAsync(
                    FoldersServerModule.ProcessRoute,
                    new DomainServiceRequest(conflict, CurrentState: null),
                    TestContext.Current.CancellationToken).ConfigureAwait(true))
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.OK);
                    DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                        TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                    wire.IsRejection.ShouldBeTrue();
                    string? code = JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                        .GetProperty("Code").GetString();
                    code.ShouldBe(nameof(FolderResultCode.IdempotencyConflict));
                    code.ShouldNotBe(nameof(FolderResultCode.ReplayConflict));
                    repository.EventsAppended.ShouldBe(1);
                }

                CommandEnvelope unsupportedProvider = CreateConfigureProviderBindingEnvelope(
                    messageId: "message-binding-unsupported",
                    providerFamilyRef: "unsupported-provider",
                    nonSecretCredentialReference: "credential-ref-a");
                using (HttpResponseMessage response = await client.PostAsJsonAsync(
                    FoldersServerModule.ProcessRoute,
                    new DomainServiceRequest(unsupportedProvider, CurrentState: null),
                    TestContext.Current.CancellationToken).ConfigureAwait(true))
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.OK);
                    DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                        TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                    wire.IsRejection.ShouldBeTrue();
                    JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                        .GetProperty("Code").GetString().ShouldBe(nameof(FolderResultCode.ValidationFailed));
                    repository.EventsAppended.ShouldBe(1);
                }

                conflictAndValidationTags.ShouldBe(
                [
                    null,
                    nameof(FolderResultCode.IdempotencyConflict),
                    nameof(FolderResultCode.ValidationFailed),
                ]);
            }
            finally
            {
                await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            }
        }
    }

    private static CommandEnvelope CreateConfigureProviderBindingEnvelope(
        string messageId,
        string providerFamilyRef,
        string nonSecretCredentialReference)
        => new(
            messageId,
            "tenant-a",
            FoldersServerModule.DomainName,
            ProviderBindingActorId.Create("binding-a"),
            FoldersServerModule.ConfigureProviderBindingCommandType,
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                requestSchemaVersion = "v1",
                providerBindingRef = "binding-a",
                providerFamilyRef,
                nonSecretCredentialReference,
            }),
            "correlation-a",
            null,
            "user-a",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["taskId"] = "task-a" });

    private static (ActivitySource Source, ActivityListener Listener, Activity Activity) StartIsolatedActivity()
    {
        string sourceName = $"Hexalith.Folders.Server.Tests.ProviderBindingRejection.{Guid.NewGuid():N}";
        ActivitySource source = new(sourceName);
        ActivityListener listener = new()
        {
            ShouldListenTo = candidate => string.Equals(candidate.Name, sourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        try
        {
            Activity activity = source.StartActivity("provider-binding-rejection-test").ShouldNotBeNull();
            return (source, listener, activity);
        }
        catch
        {
            listener.Dispose();
            source.Dispose();
            throw;
        }
    }

    private static WebApplication CreateConfigureProviderBindingProcessApp(
        IFolderTenantAccessProjectionStore tenants,
        IOrganizationProviderBindingRepository repository,
        IFolderPermissionEvidenceProvider? evidence,
        Action<WebApplication>? configurePipeline)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.Configuration["urls"] = "http://127.0.0.1:0";
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        builder.Services.RemoveAll<ITenantContextAccessor>();
        builder.Services.AddSingleton<ITenantContextAccessor>(new TestTenantContextAccessor("tenant-a", "user-a"));
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor("tenant-a", "user-a", requireIdentity: false, validateActionToken: false));
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton(tenants);
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, AllowingEventStoreAuthorizationValidator>();
        if (evidence is null)
        {
            InMemoryEffectivePermissionsReadModel permissions = new();
            permissions.Save(new EffectivePermissionsReadModelSnapshot(
                "tenant-a",
                "tenant-a",
                "organization_baseline",
                EffectivePermissionsFolderLifecycleState.Active,
                [new(EffectivePermissionEvidenceSource.OrganizationBaselineGrant,
                    EffectivePermissionPrincipal.User("user-a"), ConfigureProviderBindingService.ActionToken, 1, DateTimeOffset.UtcNow)],
                new("read_your_writes", DateTimeOffset.UtcNow, "2", false, null),
                true,
                null));
            builder.Services.RemoveAll<IEffectivePermissionsReadModel>();
            builder.Services.AddSingleton<IEffectivePermissionsReadModel>(permissions);
        }
        else
        {
            builder.Services.RemoveAll<IFolderPermissionEvidenceProvider>();
            builder.Services.AddSingleton(evidence);
        }

        builder.Services.RemoveAll<IOrganizationProviderBindingRepository>();
        builder.Services.AddSingleton(repository);

        WebApplication app = builder.Build();
        configurePipeline?.Invoke(app);
        app.MapFoldersServerEndpoints();
        return app;
    }
}

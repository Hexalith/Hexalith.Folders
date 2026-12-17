using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Dapr.Actors;
using Dapr.Actors.Client;
using Dapr.Actors.Runtime;
using Dapr.Client;

using Hexalith.EventStore.Contracts.Authorization;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Routing;
using Hexalith.EventStore.Contracts.Security;
using Hexalith.EventStore.Contracts.Snapshots;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Server.Actors;
using Hexalith.EventStore.Server.Commands;
using Hexalith.EventStore.Server.Configuration;
using Hexalith.EventStore.Server.DomainServices;
using Hexalith.EventStore.Server.Events;
using Hexalith.EventStore.Server.Pipeline;
using Hexalith.EventStore.Server.Pipeline.Commands;
using Hexalith.EventStore.Server.Projections;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.ServiceDefaults.Routing;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Contracts.Commands;
using Hexalith.Folders.Contracts.Commands.Models;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server;
using Hexalith.Folders.Server.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Shouldly;

using Xunit;

using ContractsCommitWorkspace = Hexalith.Folders.Contracts.Commands.CommitWorkspace;
using ContractsCreateFolder = Hexalith.Folders.Contracts.Commands.CreateFolder;
using ContractsGrantFolderAccess = Hexalith.Folders.Contracts.Commands.GrantFolderAccess;
using ContractsRevokeFolderAccess = Hexalith.Folders.Contracts.Commands.RevokeFolderAccess;
using ServerEventEnvelope = Hexalith.EventStore.Server.Events.EventEnvelope;

namespace Hexalith.Folders.EventStore.Tests;

/// <summary>
/// In-process Gateway-to-Actor-to-Server integration tests driving the production
/// <see cref="SubmitCommandHandler"/>, <see cref="IdempotencyAdmissionCoordinator"/>,
/// <see cref="IdempotencyAdmissionActor"/>, <see cref="CommandRouter"/>, <see cref="AggregateActor"/>,
/// <see cref="DaprDomainServiceInvoker"/>, and ASP.NET Core <c>POST /process</c> Folders server against
/// in-memory actor state managers without fabricated completions or manually-collected event lists.
/// </summary>
/// <remarks>
/// This harness runs in-process with <see cref="NoOpEventPayloadProtectionService"/> and synthetic route
/// catalogs; it is not a deployed multi-process qualification. Pre-admission zero-read and
/// zero-admission-write isolation on denials (before <see cref="AggregateActor"/> rehydration and Gateway
/// admission/status writes) and deployed-host qualification remain open upstream EventStore blockers.
/// </remarks>
public sealed class McpCliGatewayToActorPersistenceTests
{
    private const string WorkloadKey = "development-workload-signing-key-32-bytes-minimum";
    private static readonly string ReceiptKey = Convert.ToBase64String(
        SHA256.HashData("gateway-to-actor-human-receipt-signing-key"u8));
    private const string TenantId = "tenant-a";
    private const string ForeignTenantId = "tenant-b";
    private const string OpaqueUserId = "User_Opaque_01ARZ3NDEKTSV4";
    private const string OpaqueTargetUserId = "Target_User_01ARZ3NDEKTSV4";
    private const string OpaqueFolderId = "Opaque_Folder_01ARZ3NDEKTS";
    private const string OpaqueWorkspaceId = "Opaque_WorkSp_01ARZ3NDEKTS";
    private const string OpaqueTaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string OpaqueMismatchedTaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string CorrelationCreate = "01ARZ3NDEKTSV4RRFFQ69G5FB1";
    private const string CorrelationGrant = "01ARZ3NDEKTSV4RRFFQ69G5FB2";
    private const string CorrelationRevoke = "01ARZ3NDEKTSV4RRFFQ69G5FB3";
    private const string CorrelationReplay = "01ARZ3NDEKTSV4RRFFQ69G5FB4";
    private const string CorrelationDenied = "01ARZ3NDEKTSV4RRFFQ69G5FB5";
    private const string KeyCreate = "01ARZ3NDEKTSV4RRFFQ69G5FC1";
    private const string KeyGrant = "01ARZ3NDEKTSV4RRFFQ69G5FC2";
    private const string KeyRevoke = "01ARZ3NDEKTSV4RRFFQ69G5FC3";
    private const string KeyDenied1 = "01ARZ3NDEKTSV4RRFFQ69G5FC4";
    private const string KeyDenied2 = "01ARZ3NDEKTSV4RRFFQ69G5FC5";
    private const string KeyDenied3 = "01ARZ3NDEKTSV4RRFFQ69G5FC6";
    private const string KeyDenied4 = "01ARZ3NDEKTSV4RRFFQ69G5FC7";
    private const string MessageCreate = "01ARZ3NDEKTSV4RRFFQ69G5FD1";
    private const string MessageGrant = "01ARZ3NDEKTSV4RRFFQ69G5FD2";
    private const string MessageRevoke = "01ARZ3NDEKTSV4RRFFQ69G5FD3";
    private const string MessageReplay = "01ARZ3NDEKTSV4RRFFQ69G5FD4";
    private const string MessageConflict = "01ARZ3NDEKTSV4RRFFQ69G5FD5";
    private const string MessageExpired = "01ARZ3NDEKTSV4RRFFQ69G5FD6";
    private const string MessageDenied1 = "01ARZ3NDEKTSV4RRFFQ69G5FD7";
    private const string MessageDenied2 = "01ARZ3NDEKTSV4RRFFQ69G5FD8";
    private const string MessageDenied3 = "01ARZ3NDEKTSV4RRFFQ69G5FD9";
    private const string MessageDenied4 = "01ARZ3NDEKTSV4RRFFQ69G5FDA";

    private static readonly JsonSerializerOptions DecoratedJsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly PropertyInfo ActorStateManagerProperty =
        typeof(Actor).GetProperty("StateManager", BindingFlags.Public | BindingFlags.Instance)
        ?? throw new InvalidOperationException("Dapr Actor.StateManager property was not found.");

    /// <summary>
    /// Executes the decorated C06 -> C08 -> C13 command chain through the real Gateway handler,
    /// idempotency admission actors, <see cref="AggregateActor"/>, <see cref="DaprDomainServiceInvoker"/>,
    /// and signed <c>POST /process</c> server, asserting persisted actor state-store end-state and folded replay.
    /// </summary>
    [Fact]
    public async Task DecoratedCommandChainExecutesThroughGatewayAdmissionActorAndPersistsState()
    {
        GatewayToActorHarness harness = await GatewayToActorHarness.CreateAsync().ConfigureAwait(true);
        await using var harnessScope = harness.ConfigureAwait(true);
        CancellationToken token = TestContext.Current.CancellationToken;

        // C06: CreateFolder
        SubmitCommand createCommand = CreateSubmitCommand(
            messageId: MessageCreate,
            correlationId: CorrelationCreate,
            idempotencyKey: KeyCreate,
            commandType: FoldersServerModule.CreateFolderCommandType,
            payload: SerializeDecorated(new ContractsCreateFolder(
                new FolderMetadata("Persisted Gateway Folder", SensitiveMetadataTier.TenantSensitive),
                KeyCreate,
                OpaqueFolderId)),
            permissions: ["create_folder"]);

        SubmitCommandResult createResult = await harness.SubmitAsync(createCommand, token).ConfigureAwait(true);
        createResult.MessageId.ShouldBe(MessageCreate);
        createResult.CorrelationId.ShouldBe(CorrelationCreate);
        AssertProcessResultEcho(createResult.ResultPayload, CorrelationCreate, OpaqueTaskId, KeyCreate);

        // C08: GrantFolderAccess (rehydrates event:1 from persisted AggregateActor state store)
        string aclEntryId = FolderAclContract.DeriveAclEntryId("user", OpaqueTargetUserId, "write");
        SubmitCommand grantCommand = CreateSubmitCommand(
            messageId: MessageGrant,
            correlationId: CorrelationGrant,
            idempotencyKey: KeyGrant,
            commandType: FoldersServerModule.GrantFolderAccessCommandType,
            payload: SerializeDecorated(new ContractsGrantFolderAccess(
                OpaqueTargetUserId,
                FolderPermissionLevel.Write,
                OpaqueFolderId,
                aclEntryId,
                KeyGrant)),
            permissions: ["manage_folder_access"]);

        SubmitCommandResult grantResult = await harness.SubmitAsync(grantCommand, token).ConfigureAwait(true);
        grantResult.MessageId.ShouldBe(MessageGrant);
        grantResult.CorrelationId.ShouldBe(CorrelationGrant);
        AssertProcessResultEcho(grantResult.ResultPayload, CorrelationGrant, OpaqueTaskId, KeyGrant);

        // C13: RevokeFolderAccess (rehydrates events 1..2 from persisted AggregateActor state store)
        SubmitCommand revokeCommand = CreateSubmitCommand(
            messageId: MessageRevoke,
            correlationId: CorrelationRevoke,
            idempotencyKey: KeyRevoke,
            commandType: FoldersServerModule.RevokeFolderAccessCommandType,
            payload: SerializeDecorated(new ContractsRevokeFolderAccess(
                OpaqueTargetUserId,
                FolderPermissionLevel.Write,
                OpaqueFolderId,
                aclEntryId,
                KeyRevoke)),
            permissions: ["manage_folder_access"]);

        SubmitCommandResult revokeResult = await harness.SubmitAsync(revokeCommand, token).ConfigureAwait(true);
        revokeResult.MessageId.ShouldBe(MessageRevoke);
        revokeResult.CorrelationId.ShouldBe(CorrelationRevoke);
        AssertProcessResultEcho(revokeResult.ResultPayload, CorrelationRevoke, OpaqueTaskId, KeyRevoke);

        // Assert persisted AggregateActor state-store end-state directly (no manually collected events).
        harness.ProcessCallCount.ShouldBe(3);
        harness.ObservedProcessCurrentSequences.ShouldBe([0L, 1L, 2L]);

        AggregateIdentity identity = new(TenantId, FoldersServerModule.DomainName, OpaqueFolderId);
        AggregateMetadata metadata = harness.ReadPersistedMetadata(identity).ShouldNotBeNull();
        metadata.CurrentSequence.ShouldBe(3);

        ServerEventEnvelope[] persisted = harness.ReadPersistedEvents(identity, 3);
        persisted.Select(static evt => evt.EventTypeName).ShouldBe(
        [
            typeof(FolderCreated).FullName!,
            typeof(FolderAccessGranted).FullName!,
            typeof(FolderAccessRevoked).FullName!,
        ]);
        persisted[0].AggregateId.ShouldBe(OpaqueFolderId);
        persisted[0].CausationId.ShouldBe(MessageCreate);
        persisted[0].CorrelationId.ShouldBe(CorrelationCreate);
        persisted[1].CausationId.ShouldBe(MessageGrant);
        persisted[1].CorrelationId.ShouldBe(CorrelationGrant);
        persisted[2].CausationId.ShouldBe(MessageRevoke);
        persisted[2].CorrelationId.ShouldBe(CorrelationRevoke);

        // Fold persisted actor state-store events to prove durable domain end-state.
        FolderState folded = GatewayToActorHarness.FoldPersistedFolder(identity, persisted);
        folded.IsCreated.ShouldBeTrue();
        folded.FolderId.ShouldBe(OpaqueFolderId);
        folded.DisplayName.ShouldBe("Persisted Gateway Folder");
        folded.AccessOverrides.Values.ShouldContain(entry =>
            !entry.IsGranted
            && entry.Key.PrincipalKind == FolderAccessPrincipalKind.User
            && entry.Key.PrincipalId == OpaqueTargetUserId
            && entry.Key.Action == FolderAclContract.WriteAction);

        // Verify Gateway archive store recorded all three executions.
        (await harness.ArchiveStore.ReadCommandAsync(TenantId, MessageCreate, token).ConfigureAwait(true)).ShouldNotBeNull();
        (await harness.ArchiveStore.ReadCommandAsync(TenantId, MessageGrant, token).ConfigureAwait(true)).ShouldNotBeNull();
        (await harness.ArchiveStore.ReadCommandAsync(TenantId, MessageRevoke, token).ConfigureAwait(true)).ShouldNotBeNull();
    }

    /// <summary>
    /// Proves real Gateway replay, conflict, and TTL expiry without fabricated completions:
    /// replay returns the real persisted result with zero extra <c>/process</c> calls or stream appends,
    /// changed intent conflicts, and expired keys never re-execute.
    /// </summary>
    [Fact]
    public async Task RealGatewayReplayConflictAndExpiryPreservePersistedStreamState()
    {
        GatewayToActorHarness harness = await GatewayToActorHarness.CreateAsync().ConfigureAwait(true);
        await using var harnessScope = harness.ConfigureAwait(true);
        CancellationToken token = TestContext.Current.CancellationToken;
        AggregateIdentity identity = new(TenantId, FoldersServerModule.DomainName, OpaqueFolderId);

        byte[] createPayload = SerializeDecorated(new ContractsCreateFolder(
            new FolderMetadata("Idempotent Gateway Folder", SensitiveMetadataTier.TenantSensitive),
            KeyCreate,
            OpaqueFolderId));

        SubmitCommand initial = CreateSubmitCommand(
            messageId: MessageCreate,
            correlationId: CorrelationCreate,
            idempotencyKey: KeyCreate,
            commandType: FoldersServerModule.CreateFolderCommandType,
            payload: createPayload,
            permissions: ["create_folder"]);

        SubmitCommandResult initialResult = await harness.SubmitAsync(initial, token).ConfigureAwait(true);
        initialResult.MessageId.ShouldBe(MessageCreate);
        initialResult.ResultPayload.ShouldNotBeNullOrWhiteSpace();
        harness.ProcessCallCount.ShouldBe(1);

        RecordingActorStateManager aggregateState = harness.GetAggregateStateManager(identity);
        int writesAfterCreate = aggregateState.WriteCount;
        harness.ReadPersistedMetadata(identity)!.CurrentSequence.ShouldBe(1);

        // Replay with brand-new uppercase ULID MessageId and CorrelationId, same caller IdempotencyKey.
        SubmitCommand replay = CreateSubmitCommand(
            messageId: MessageReplay,
            correlationId: CorrelationReplay,
            idempotencyKey: KeyCreate,
            commandType: FoldersServerModule.CreateFolderCommandType,
            payload: createPayload,
            permissions: ["create_folder"]);

        SubmitCommandResult replayResult = await harness.SubmitAsync(replay, token).ConfigureAwait(true);
        replayResult.MessageId.ShouldBe(MessageCreate);
        replayResult.ResultPayload.ShouldBe(initialResult.ResultPayload);
        harness.ProcessCallCount.ShouldBe(1);
        aggregateState.WriteCount.ShouldBe(writesAfterCreate);
        harness.ReadPersistedMetadata(identity)!.CurrentSequence.ShouldBe(1);

        // Mutated intent with same caller IdempotencyKey conflicts without touching /process or stream state.
        byte[] mutatedPayload = SerializeDecorated(new ContractsCreateFolder(
            new FolderMetadata("Mutated Gateway Folder", SensitiveMetadataTier.TenantSensitive),
            KeyCreate,
            OpaqueFolderId));
        SubmitCommand conflict = CreateSubmitCommand(
            messageId: MessageConflict,
            correlationId: CorrelationReplay,
            idempotencyKey: KeyCreate,
            commandType: FoldersServerModule.CreateFolderCommandType,
            payload: mutatedPayload,
            permissions: ["create_folder"]);

        _ = await Should.ThrowAsync<IdempotencyConflictException>(() => harness.SubmitAsync(conflict, token))
            .ConfigureAwait(true);
        harness.ProcessCallCount.ShouldBe(1);
        aggregateState.WriteCount.ShouldBe(writesAfterCreate);
        harness.ReadPersistedMetadata(identity)!.CurrentSequence.ShouldBe(1);

        // Expiry past 24h Mutation TTL never re-executes /process or appends duplicate events.
        harness.Clock.Advance(TimeSpan.FromHours(25));
        SubmitCommand expired = CreateSubmitCommand(
            messageId: MessageExpired,
            correlationId: CorrelationReplay,
            idempotencyKey: KeyCreate,
            commandType: FoldersServerModule.CreateFolderCommandType,
            payload: createPayload,
            permissions: ["create_folder"]);

        _ = await Should.ThrowAsync<IdempotencyKeyExpiredException>(() => harness.SubmitAsync(expired, token))
            .ConfigureAwait(true);
        harness.ProcessCallCount.ShouldBe(1);
        aggregateState.WriteCount.ShouldBe(writesAfterCreate);
        harness.ReadPersistedMetadata(identity)!.CurrentSequence.ShouldBe(1);
    }

    /// <summary>
    /// Proves in-process that unauthorized, revoked-ACL, forged-tenant, and revoked-tenant commands
    /// dispatched through <see cref="SubmitCommandHandler"/> -> <see cref="AggregateActor"/> ->
    /// <c>POST /process</c> fail closed with metadata-only safe denials, append zero domain-stream events,
    /// and leave persisted stream metadata, event bytes, and folded <see cref="FolderState"/> unchanged.
    /// </summary>
    /// <remarks>
    /// Without an upstream EventStore pre-admission authorization seam, <see cref="AggregateActor"/> still
    /// rehydrates stream state and the Gateway may persist admission/status records before <c>/process</c>
    /// denies. Full pre-admission zero-read/zero-admission-write isolation and deployed-host qualification
    /// remain tracked upstream.
    /// </remarks>
    [Fact]
    public async Task UnauthorizedRevokedAndForgedTenantCommandsFailClosedWithZeroPersistedMutations()
    {
        GatewayToActorHarness harness = await GatewayToActorHarness.CreateAsync().ConfigureAwait(true);
        await using var harnessScope = harness.ConfigureAwait(true);
        CancellationToken token = TestContext.Current.CancellationToken;
        AggregateIdentity identity = new(TenantId, FoldersServerModule.DomainName, OpaqueFolderId);

        // Seed an active persisted folder at sequence 1 through the in-process Gateway pipeline.
        SubmitCommand create = CreateSubmitCommand(
            messageId: MessageCreate,
            correlationId: CorrelationCreate,
            idempotencyKey: KeyCreate,
            commandType: FoldersServerModule.CreateFolderCommandType,
            payload: SerializeDecorated(new ContractsCreateFolder(
                new FolderMetadata("Protected Confidential Folder Name", SensitiveMetadataTier.TenantSensitive),
                KeyCreate,
                OpaqueFolderId)),
            permissions: ["create_folder"]);
        _ = await harness.SubmitAsync(create, token).ConfigureAwait(true);

        ServerEventEnvelope[] baselineEvents = harness.ReadPersistedEvents(identity, 1);
        byte[] baselineEventBytes = [.. baselineEvents[0].Payload];
        string aclEntryId = FolderAclContract.DeriveAclEntryId("user", OpaqueTargetUserId, "write");

        // 1. Missing required action permission (lacks manage_folder_access)
        SubmitCommand missingPermission = CreateSubmitCommand(
            messageId: MessageDenied1,
            correlationId: CorrelationDenied,
            idempotencyKey: KeyDenied1,
            commandType: FoldersServerModule.GrantFolderAccessCommandType,
            payload: SerializeDecorated(new ContractsGrantFolderAccess(
                OpaqueTargetUserId, FolderPermissionLevel.Write, OpaqueFolderId, aclEntryId, KeyDenied1)),
            permissions: ["read_metadata"]);

        DomainServiceSafeDenialException missingPermDenial = await Should.ThrowAsync<DomainServiceSafeDenialException>(
            () => harness.SubmitAsync(missingPermission, token)).ConfigureAwait(true);
        missingPermDenial.StatusCode.ShouldBeOneOf(StatusCodes.Status403Forbidden, StatusCodes.Status404NotFound);
        AssertNoProtectedLeak(missingPermDenial.Message);
        AssertPersistedStreamUnchanged(harness, identity, baselineEventBytes);

        // 2. Revoked folder ACL (permission evidence provider returns Denied)
        harness.PermissionProvider.Mode = FolderPermissionEvidenceStatus.Denied;
        SubmitCommand revokedAcl = CreateSubmitCommand(
            messageId: MessageDenied2,
            correlationId: CorrelationDenied,
            idempotencyKey: KeyDenied2,
            commandType: FoldersServerModule.GrantFolderAccessCommandType,
            payload: SerializeDecorated(new ContractsGrantFolderAccess(
                OpaqueTargetUserId, FolderPermissionLevel.Write, OpaqueFolderId, aclEntryId, KeyDenied2)),
            permissions: ["manage_folder_access"]);

        DomainServiceSafeDenialException revokedAclDenial = await Should.ThrowAsync<DomainServiceSafeDenialException>(
            () => harness.SubmitAsync(revokedAcl, token)).ConfigureAwait(true);
        revokedAclDenial.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        AssertNoProtectedLeak(revokedAclDenial.Message);
        AssertPersistedStreamUnchanged(harness, identity, baselineEventBytes);
        harness.PermissionProvider.Mode = FolderPermissionEvidenceStatus.Allowed;

        // 3. Forged/cross-tenant authority (verified authority tenant differs from envelope tenant)
        // HumanAuthorityReceiptCodec.Issue fails closed inside SubmitCommandHandler before routing to the actor.
        int processCallsBeforeForged = harness.ProcessCallCount;
        SubmitCommand forgedTenant = CreateSubmitCommand(
            messageId: MessageDenied3,
            correlationId: CorrelationDenied,
            idempotencyKey: KeyDenied3,
            commandType: FoldersServerModule.GrantFolderAccessCommandType,
            payload: SerializeDecorated(new ContractsGrantFolderAccess(
                OpaqueTargetUserId, FolderPermissionLevel.Write, OpaqueFolderId, aclEntryId, KeyDenied3)),
            permissions: ["manage_folder_access"],
            authorityTenantOverride: ForeignTenantId);

        InvalidOperationException forgedDenial = await Should.ThrowAsync<InvalidOperationException>(
            () => harness.SubmitAsync(forgedTenant, token)).ConfigureAwait(true);
        AssertNoProtectedLeak(forgedDenial.Message);
        harness.ProcessCallCount.ShouldBe(processCallsBeforeForged);
        AssertPersistedStreamUnchanged(harness, identity, baselineEventBytes);

        // 4. Revoked tenant membership (caller removed from tenant access projection)
        await harness.RevokeTenantMembershipAsync(token).ConfigureAwait(true);
        SubmitCommand revokedTenant = CreateSubmitCommand(
            messageId: MessageDenied4,
            correlationId: CorrelationDenied,
            idempotencyKey: KeyDenied4,
            commandType: FoldersServerModule.GrantFolderAccessCommandType,
            payload: SerializeDecorated(new ContractsGrantFolderAccess(
                OpaqueTargetUserId, FolderPermissionLevel.Write, OpaqueFolderId, aclEntryId, KeyDenied4)),
            permissions: ["manage_folder_access"]);

        DomainServiceSafeDenialException revokedTenantDenial = await Should.ThrowAsync<DomainServiceSafeDenialException>(
            () => harness.SubmitAsync(revokedTenant, token)).ConfigureAwait(true);
        revokedTenantDenial.StatusCode.ShouldBeOneOf(StatusCodes.Status403Forbidden, StatusCodes.Status404NotFound);
        AssertNoProtectedLeak(revokedTenantDenial.Message);
        AssertPersistedStreamUnchanged(harness, identity, baselineEventBytes);
    }

    /// <summary>
    /// Proves that malformed decorated commands (caller-supplied C08 <c>effect</c>, missing
    /// <c>extensions["taskId"]</c>, duplicate C03 <c>auditMetadataKeys</c>, and C03
    /// <c>payload.taskId != extensions["taskId"]</c>) fail closed with a non-retryable HTTP 400
    /// <see cref="IdempotencyAdmissionFailureException"/> inside <see cref="SubmitCommandHandler"/>
    /// before routing to <see cref="AggregateActor"/> or <c>/process</c>.
    /// </summary>
    [Fact]
    public async Task MalformedDecoratedPayloadsFailAtGatewayAdmissionBeforeActorOrProcess()
    {
        GatewayToActorHarness harness = await GatewayToActorHarness.CreateAsync().ConfigureAwait(true);
        await using var harnessScope = harness.ConfigureAwait(true);
        CancellationToken token = TestContext.Current.CancellationToken;
        string aclEntryId = FolderAclContract.DeriveAclEntryId("user", OpaqueTargetUserId, "write");

        // 1. Caller-supplied effect on C08 GrantFolderAccess
        byte[] smuggledEffectPayload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            subjectRef = OpaqueTargetUserId,
            permissionLevel = "write",
            folderId = OpaqueFolderId,
            aclEntryId,
            idempotencyKey = KeyDenied1,
            effect = "revoke",
        }));
        SubmitCommand smuggledEffect = CreateSubmitCommand(
            messageId: MessageDenied1,
            correlationId: CorrelationDenied,
            idempotencyKey: KeyDenied1,
            commandType: FoldersServerModule.GrantFolderAccessCommandType,
            payload: smuggledEffectPayload,
            permissions: ["manage_folder_access"]);

        IdempotencyAdmissionFailureException effectRejected = await Should.ThrowAsync<IdempotencyAdmissionFailureException>(
            () => harness.SubmitAsync(smuggledEffect, token)).ConfigureAwait(true);
        effectRejected.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        effectRejected.Retryable.ShouldBeFalse();
        harness.ProcessCallCount.ShouldBe(0);

        // 2. Missing extensions["taskId"] on decorated C06 CreateFolder
        SubmitCommand missingTask = CreateSubmitCommand(
            messageId: MessageDenied2,
            correlationId: CorrelationDenied,
            idempotencyKey: KeyDenied2,
            commandType: FoldersServerModule.CreateFolderCommandType,
            payload: SerializeDecorated(new ContractsCreateFolder(
                new FolderMetadata("Missing Task Folder", SensitiveMetadataTier.TenantSensitive),
                KeyDenied2,
                OpaqueFolderId)),
            permissions: ["create_folder"]) with
        {
            Extensions = null,
        };

        IdempotencyAdmissionFailureException taskRejected = await Should.ThrowAsync<IdempotencyAdmissionFailureException>(
            () => harness.SubmitAsync(missingTask, token)).ConfigureAwait(true);
        taskRejected.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        taskRejected.Retryable.ShouldBeFalse();
        harness.ProcessCallCount.ShouldBe(0);

        // 3. Duplicate auditMetadataKeys on decorated C03 CommitWorkspace
        SubmitCommand duplicateAuditKeys = CreateSubmitCommand(
            messageId: MessageDenied3,
            correlationId: CorrelationDenied,
            idempotencyKey: KeyDenied3,
            commandType: FoldersServerModule.CommitWorkspaceCommandType,
            payload: SerializeDecorated(new ContractsCommitWorkspace(
                OperationId: "Opaque_CommitOp_01ARZ3NDEK",
                TaskId: OpaqueTaskId,
                BranchRefTarget: "branchref_main_target_01",
                ChangedPathMetadataDigest: "digest_0123456789abcdef01",
                AuthorMetadataReference: "authorref_opaque_0123456",
                CommitMessageClassification: "feature_update",
                AuditMetadataKeys: [AuditMetadataKey.TenantId, AuditMetadataKey.TenantId],
                FolderId: OpaqueFolderId,
                WorkspaceId: OpaqueWorkspaceId,
                IdempotencyKey: KeyDenied3)),
            permissions: ["commit_workspace"]);

        IdempotencyAdmissionFailureException duplicateKeysRejected = await Should.ThrowAsync<IdempotencyAdmissionFailureException>(
            () => harness.SubmitAsync(duplicateAuditKeys, token)).ConfigureAwait(true);
        duplicateKeysRejected.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        duplicateKeysRejected.Retryable.ShouldBeFalse();
        harness.ProcessCallCount.ShouldBe(0);

        // 4. Payload taskId != extensions["taskId"] on decorated C03 CommitWorkspace
        SubmitCommand mismatchedTask = CreateSubmitCommand(
            messageId: MessageDenied4,
            correlationId: CorrelationDenied,
            idempotencyKey: KeyDenied4,
            commandType: FoldersServerModule.CommitWorkspaceCommandType,
            payload: SerializeDecorated(new ContractsCommitWorkspace(
                OperationId: "Opaque_CommitOp_01ARZ3NDEL",
                TaskId: OpaqueMismatchedTaskId,
                BranchRefTarget: "branchref_main_target_01",
                ChangedPathMetadataDigest: "digest_0123456789abcdef01",
                AuthorMetadataReference: "authorref_opaque_0123456",
                CommitMessageClassification: "feature_update",
                AuditMetadataKeys: [AuditMetadataKey.TenantId],
                FolderId: OpaqueFolderId,
                WorkspaceId: OpaqueWorkspaceId,
                IdempotencyKey: KeyDenied4)),
            permissions: ["commit_workspace"]);

        IdempotencyAdmissionFailureException taskMismatchRejected = await Should.ThrowAsync<IdempotencyAdmissionFailureException>(
            () => harness.SubmitAsync(mismatchedTask, token)).ConfigureAwait(true);
        taskMismatchRejected.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        taskMismatchRejected.Retryable.ShouldBeFalse();
        harness.ProcessCallCount.ShouldBe(0);
    }

    private static SubmitCommand CreateSubmitCommand(
        string messageId,
        string correlationId,
        string idempotencyKey,
        string commandType,
        byte[] payload,
        string[] permissions,
        string? authorityTenantOverride = null)
        => new(
            MessageId: messageId,
            Tenant: TenantId,
            Domain: FoldersServerModule.DomainName,
            AggregateId: OpaqueFolderId,
            CommandType: commandType,
            Payload: payload,
            CorrelationId: correlationId,
            UserId: OpaqueUserId,
            Extensions: new Dictionary<string, string>(StringComparer.Ordinal) { ["taskId"] = OpaqueTaskId },
            IdempotencyKey: idempotencyKey)
        {
            AuthenticatedSubject = OpaqueUserId,
            HumanAuthority = new HumanAuthoritySource(
                authorityTenantOverride ?? TenantId,
                OpaqueUserId,
                permissions),
        };

    private static byte[] SerializeDecorated<T>(T command)
        => JsonSerializer.SerializeToUtf8Bytes(command, DecoratedJsonOptions);

    private static void AssertProcessResultEcho(
        string? resultPayload,
        string expectedCorrelationId,
        string expectedTaskId,
        string expectedIdempotencyKey)
    {
        resultPayload.ShouldNotBeNullOrWhiteSpace();
        using JsonDocument doc = JsonDocument.Parse(resultPayload);
        JsonElement root = doc.RootElement;
        root.GetProperty("correlationId").GetString().ShouldBe(expectedCorrelationId);
        root.GetProperty("taskId").GetString().ShouldBe(expectedTaskId);
        root.GetProperty("idempotencyKey").GetString().ShouldBe(expectedIdempotencyKey);
    }

    private static void AssertNoProtectedLeak(string message)
    {
        message.ShouldNotContain(TenantId);
        message.ShouldNotContain(OpaqueFolderId);
        message.ShouldNotContain(OpaqueUserId);
        message.ShouldNotContain("Protected Confidential Folder Name");
    }

    private static void AssertPersistedStreamUnchanged(
        GatewayToActorHarness harness,
        AggregateIdentity identity,
        byte[] baselineEventBytes)
    {
        AggregateMetadata metadata = harness.ReadPersistedMetadata(identity).ShouldNotBeNull();
        metadata.CurrentSequence.ShouldBe(1);
        ServerEventEnvelope[] events = harness.ReadPersistedEvents(identity, 1);
        events.Length.ShouldBe(1);
        events[0].Payload.ShouldBe(baselineEventBytes);
        harness.GetAggregateStateManager(identity).ContainsKey($"{identity.EventStreamKeyPrefix}2").ShouldBeFalse();
        FolderState folded = GatewayToActorHarness.FoldPersistedFolder(identity, events);
        folded.IsCreated.ShouldBeTrue();
        folded.FolderId.ShouldBe(OpaqueFolderId);
        folded.AccessOverrides.ShouldBeEmpty();
    }

    private sealed class GatewayToActorHarness : IAsyncDisposable
    {
        private readonly FoldersDeclaredAdmissionFixture _catalogFixture;
        private readonly WebApplication _serverApp;
        private readonly HttpClient _serverClient;
        private readonly DaprClient _daprClient;
        private readonly InMemoryFolderTenantAccessProjectionStore _tenants;
        private readonly InProcessActorProxyFactory _actorFactory;
        private readonly SubmitCommandHandler _handler;

        private GatewayToActorHarness(
            FoldersDeclaredAdmissionFixture catalogFixture,
            WebApplication serverApp,
            HttpClient serverClient,
            DaprClient daprClient,
            InMemoryFolderTenantAccessProjectionStore tenants,
            ControlledPermissionEvidenceProvider permissionProvider,
            InProcessActorProxyFactory actorFactory,
            SubmitCommandHandler handler,
            InMemoryCommandArchiveStore archiveStore,
            MutableClock clock,
            List<long> observedProcessCurrentSequences)
        {
            _catalogFixture = catalogFixture;
            _serverApp = serverApp;
            _serverClient = serverClient;
            _daprClient = daprClient;
            _tenants = tenants;
            PermissionProvider = permissionProvider;
            _actorFactory = actorFactory;
            _handler = handler;
            ArchiveStore = archiveStore;
            Clock = clock;
            ObservedProcessCurrentSequences = observedProcessCurrentSequences;
        }

        public ControlledPermissionEvidenceProvider PermissionProvider { get; }

        public InMemoryCommandArchiveStore ArchiveStore { get; }

        public MutableClock Clock { get; }

        public List<long> ObservedProcessCurrentSequences { get; }

        public int ProcessCallCount => ObservedProcessCurrentSequences.Count;

        public static async Task<GatewayToActorHarness> CreateAsync()
        {
            MutableClock clock = new(DateTimeOffset.UtcNow);
            FoldersDeclaredAdmissionFixture catalogFixture = await FoldersDeclaredAdmissionFixture.CreateAsync()
                .ConfigureAwait(false);
            await catalogFixture.ActivateAsync().ConfigureAwait(false);

            ControlledPermissionEvidenceProvider permissionProvider = new();
            InMemoryFolderTenantAccessProjectionStore tenants = new();
            await tenants.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = TenantId,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    [OpaqueUserId] = new(OpaqueUserId, "TenantOwner"),
                },
                Watermark = 1,
                LastEventTimestamp = clock.GetUtcNow(),
                ProjectionWatermark = $"{TenantId}:1",
            }, CancellationToken.None).ConfigureAwait(false);

            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                EnvironmentName = Environments.Development,
            });
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:JwtBearer:Authority"] = null,
                ["Authentication:JwtBearer:AllowedAlgorithms:0"] = "HS256",
                ["Authentication:JwtBearer:Issuer"] = "hexalith-dev",
                ["Authentication:JwtBearer:Audience"] = "folders",
                ["Authentication:JwtBearer:SigningKey"] = WorkloadKey,
                ["Authentication:HumanAuthorityReceipt:SigningKey"] = ReceiptKey,
                [DaprAppChannelToken.ConfigurationKey] = "test-sidecar-token",
            });
            builder.WebHost.UseTestServer();
            builder.AddFoldersServerHost();

            builder.Services.Configure<RouteCatalogHostOptions>(options => options.Identity = new(
                "folders",
                "folders",
                Convert.ToHexStringLower(SHA256.HashData("gateway-to-actor-source-fixture"u8)),
                Convert.ToHexStringLower(SHA256.HashData("isolated-test-server"u8)),
                Convert.ToHexStringLower(SHA256.HashData("gateway-to-actor-process-fixture"u8))));
            builder.Services.AddSingleton<ProcessServerRouteCatalog>(services => new(
                services,
                () => services.GetRequiredService<EventStoreDomainServiceEndpointSource>().Endpoints!.DataSources
                    .SelectMany(source => source.Endpoints)));
            builder.Services.RemoveAll<IRouteCatalogAuthority>();
            builder.Services.AddSingleton<IRouteCatalogAuthority>(services => services.GetRequiredService<ProcessServerRouteCatalog>());
            builder.Services.RemoveAll<TimeProvider>();
            builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
            builder.Services.AddAuthentication().AddEventStoreWorkloadScheme(
                EventStoreWorkloadAuthenticationDefaults.WorkloadScheme,
                "Authentication:Workload",
                static (options, _) =>
                {
                    options.Audience = "folders";
                    options.AllowedCallers.Add("eventstore");
                });
            builder.Services.AddEventStoreWorkloadPolicies(
                EventStoreWorkloadAuthenticationDefaults.WorkloadScheme,
                [EventStoreWorkloadOperations.DomainServiceProcess, EventStoreWorkloadOperations.DomainServiceProject]);
            builder.Services.AddSingleton<HumanAuthorityReceiptVerifier>();
            builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
            builder.Services.AddSingleton<IEventStoreAuthorizationValidator, VerifiedReceiptEventStoreAuthorizationValidator>();
            builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
            builder.Services.AddSingleton<IFolderTenantAccessProjectionStore>(tenants);
            builder.Services.RemoveAll<IFolderPermissionEvidenceProvider>();
            builder.Services.AddSingleton<IFolderPermissionEvidenceProvider>(permissionProvider);
            foreach (ServiceDescriptor hosted in builder.Services
                .Where(static d => d.ServiceType == typeof(IHostedService)
                    && d.ImplementationType?.Name == "DomainSharedProjectionScratchCleanupService")
                .ToArray())
            {
                builder.Services.Remove(hosted);
            }

            WebApplication serverApp = builder.Build();
            serverApp.UseFoldersServerPipeline();
            await serverApp.StartAsync(CancellationToken.None).ConfigureAwait(false);

            HttpClient serverClient = serverApp.GetTestClient();
            DateTime issued = DateTime.UtcNow;
            string assertion = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(
                new SecurityTokenDescriptor
                {
                    Issuer = "hexalith-dev",
                    Audience = "folders",
                    IssuedAt = issued,
                    NotBefore = issued,
                    Expires = issued.AddMinutes(5),
                    Claims = new Dictionary<string, object>
                    {
                        [RouteCatalogSurfacePolicy.ClaimType] = "service",
                        [EventStoreWorkloadAuthenticationDefaults.CallerClaimType] = "eventstore",
                        [EventStoreWorkloadAuthenticationDefaults.OperationClaimType] = EventStoreWorkloadOperations.DomainServiceProcess,
                    },
                    SigningCredentials = new SigningCredentials(
                        new SymmetricSecurityKey(Encoding.UTF8.GetBytes(WorkloadKey)),
                        SecurityAlgorithms.HmacSha256),
                });
            CommittedRouteCatalogSnapshot serverCatalog = serverApp.Services.GetRequiredService<ProcessServerRouteCatalog>().Snapshot;
            serverClient.DefaultRequestHeaders.Add(RouteCatalogInvocationHandler.RootHeader, serverCatalog.RootDigest);
            serverClient.DefaultRequestHeaders.Add(RouteCatalogInvocationHandler.EpochHeader, serverCatalog.Epoch.ToString(CultureInfo.InvariantCulture));
            serverClient.DefaultRequestHeaders.Add(DaprAppChannelToken.HeaderName, "test-sidecar-token");
            serverClient.DefaultRequestHeaders.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, assertion);
            serverClient.DefaultRequestHeaders.Add(EventStoreWorkloadAuthenticationDefaults.DaprCallerHeaderName, "eventstore");

            DaprClient daprClient = new DaprClientBuilder()
                .UseHttpEndpoint("http://127.0.0.1:3500")
                .UseGrpcEndpoint("http://127.0.0.1:50001")
                .Build();

            List<long> observedCurrentSequences = [];
            TestServerInvokeHttpClientFactory httpClientFactory = new(serverClient, observedCurrentSequences);
            DaprDomainServiceInvoker domainServiceInvoker = new(
                catalogFixture.Authority,
                daprClient,
                httpClientFactory,
                new StaticDomainServiceResolver(),
                Options.Create(new DomainServiceOptions()),
                clock,
                NullLogger<DaprDomainServiceInvoker>.Instance);

            StaticIdempotencyDigestKeyProvider keyProvider = new(
                "folders-test-v1",
                new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["folders-test-v1"] = new byte[32] },
                []);
            IdempotencyKeyProtector keyProtector = new(keyProvider);
            InMemoryCommandStatusStore statusStore = new();
            InMemoryCommandArchiveStore archiveStore = new();

            InProcessActorProxyFactory actorFactory = new(
                clock,
                domainServiceInvoker,
                statusStore,
                catalogFixture.AdmissionOptions,
                keyProvider);

            IdempotencyExecutionContextProtector executionContextProtector = new(keyProvider, actorFactory);
            actorFactory.BindExecutionContextProtector(executionContextProtector);

            IdempotencyAdmissionCoordinator admissionCoordinator = new(
                catalogFixture.Authority,
                actorFactory,
                keyProtector,
                catalogFixture.Registry,
                executionContextProtector,
                catalogFixture.AdmissionOptions,
                catalogFixture.ConsumerOptions);

            CommandRouter commandRouter = new(
                catalogFixture.Authority,
                actorFactory,
                Options.Create(new EventStoreActorOptions()),
                NullLogger<CommandRouter>.Instance);

            IConfiguration humanAuthorityConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:HumanAuthorityReceipt:SigningKey"] = ReceiptKey,
                })
                .Build();

            SubmitCommandHandler handler = new(
                catalogFixture.Authority,
                statusStore,
                archiveStore,
                commandRouter,
                activityTracker: null,
                streamActivityTracker: null,
                new NoOpProjectionUpdateOrchestrator(),
                NullLogger<SubmitCommandHandler>.Instance,
                correlationIndex: null,
                projectionActivationOutbox: null,
                idempotencyAdmissionCoordinator: admissionCoordinator,
                humanAuthorityConfiguration: humanAuthorityConfig);

            return new GatewayToActorHarness(
                catalogFixture,
                serverApp,
                serverClient,
                daprClient,
                tenants,
                permissionProvider,
                actorFactory,
                handler,
                archiveStore,
                clock,
                observedCurrentSequences);
        }

        public Task<SubmitCommandResult> SubmitAsync(SubmitCommand command, CancellationToken cancellationToken)
            => _handler.Handle(command, cancellationToken);

        public async Task RevokeTenantMembershipAsync(CancellationToken cancellationToken)
        {
            FolderTenantAccessProjection current = (await _tenants.GetAsync(TenantId, cancellationToken).ConfigureAwait(false))!;
            await _tenants.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = TenantId,
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal),
                Version = current.Version,
                Watermark = current.Watermark + 1,
                LastEventTimestamp = Clock.GetUtcNow(),
                ProjectionWatermark = $"{TenantId}:{current.Watermark + 1}",
            }, cancellationToken).ConfigureAwait(false);
        }

        public RecordingActorStateManager GetAggregateStateManager(AggregateIdentity identity)
            => _actorFactory.GetAggregateStateManager(identity.ActorId);

        public AggregateMetadata? ReadPersistedMetadata(AggregateIdentity identity)
            => GetAggregateStateManager(identity).TryGetRaw<AggregateMetadata>(identity.MetadataKey);

        public ServerEventEnvelope[] ReadPersistedEvents(AggregateIdentity identity, int count)
        {
            RecordingActorStateManager store = GetAggregateStateManager(identity);
            ServerEventEnvelope[] events = new ServerEventEnvelope[count];
            for (int sequence = 1; sequence <= count; sequence++)
            {
                events[sequence - 1] = store.TryGetRaw<ServerEventEnvelope>($"{identity.EventStreamKeyPrefix}{sequence}")
                    .ShouldNotBeNull($"Expected persisted event at sequence {sequence}.");
            }

            return events;
        }

        public static FolderState FoldPersistedFolder(AggregateIdentity identity, ServerEventEnvelope[] persisted)
        {
            List<IFolderEvent> domainEvents = new(persisted.Length);
            foreach (ServerEventEnvelope evt in persisted)
            {
                Type eventType = typeof(IFolderEvent).Assembly.GetType(evt.EventTypeName)
                    ?? throw new InvalidOperationException($"Unknown persisted folder event type '{evt.EventTypeName}'.");
                IFolderEvent domainEvent = (IFolderEvent)JsonSerializer.Deserialize(
                    evt.Payload,
                    eventType,
                    Hexalith.EventStore.Contracts.Serialization.EventStorePayloadSerialization.Options)!;
                domainEvents.Add(domainEvent);
            }

            return FolderState.Empty.Apply(domainEvents, FolderStreamName.Create(identity.TenantId, identity.AggregateId));
        }

        public async ValueTask DisposeAsync()
        {
            _serverClient.Dispose();
            _daprClient.Dispose();
            await _serverApp.DisposeAsync().ConfigureAwait(false);
            _catalogFixture.Dispose();
        }
    }

    private sealed class InProcessActorProxyFactory(
        TimeProvider clock,
        IDomainServiceInvoker domainServiceInvoker,
        ICommandStatusStore statusStore,
        IOptions<IdempotencyAdmissionOptions> admissionOptions,
        IIdempotencyDigestKeyProvider keyProvider) : IActorProxyFactory
    {
        // CACHE-NON-TENANT: isolated test-only actor registry keyed by Dapr ActorId.
        private readonly Dictionary<string, (AggregateActor Actor, RecordingActorStateManager State)> _aggregates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IdempotencyAdmissionActor> _admissions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IdempotencyAdmissionDirectoryActor> _directories = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IdempotencyLegacyInventoryActor> _inventories = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IdempotencyTenantLifecycleActor> _lifecycles = new(StringComparer.Ordinal);
        private IdempotencyExecutionContextProtector? _executionContextProtector;

        public void BindExecutionContextProtector(IdempotencyExecutionContextProtector protector)
            => _executionContextProtector = protector;

        public RecordingActorStateManager GetAggregateStateManager(string actorId)
            => _aggregates.TryGetValue(actorId, out (AggregateActor Actor, RecordingActorStateManager State) entry)
                ? entry.State
                : throw new KeyNotFoundException($"Aggregate actor '{actorId}' has not been activated.");

        public TActorInterface CreateActorProxy<TActorInterface>(ActorId actorId, string actorType, ActorProxyOptions? options = null)
            where TActorInterface : IActor
        {
            string id = actorId.GetId();
            if (typeof(TActorInterface) == typeof(IAggregateActor))
            {
                if (!_aggregates.TryGetValue(id, out (AggregateActor Actor, RecordingActorStateManager State) existing))
                {
                    ActorHost host = ActorHost.CreateForTest<AggregateActor>(new ActorTestOptions
                    {
                        ActorId = actorId,
                        TimerManager = new NoOpActorTimerManager(),
                    });
                    RecordingActorStateManager state = new();
                    AggregateActor actor = new(
                        host,
                        NullLogger<AggregateActor>.Instance,
                        domainServiceInvoker,
                        new NoOpSnapshotManager(),
                        new NoOpEventPayloadProtectionService(),
                        statusStore,
                        new NoOpEventPublisher(),
                        Options.Create(new EventDrainOptions()),
                        Options.Create(new BackpressureOptions()),
                        new NoOpDeadLetterPublisher(),
                        timeProvider: clock,
                        executionContextProtector: _executionContextProtector ?? new IdempotencyExecutionContextProtector(keyProvider, this));
                    ActorStateManagerProperty.SetValue(actor, state);
                    existing = (actor, state);
                    _aggregates[id] = existing;
                }

                return (TActorInterface)(object)existing.Actor;
            }

            if (typeof(TActorInterface) == typeof(IIdempotencyAdmissionActor))
            {
                if (!_admissions.TryGetValue(id, out IdempotencyAdmissionActor? actor))
                {
                    ActorHost host = ActorHost.CreateForTest<IdempotencyAdmissionActor>(new ActorTestOptions
                    {
                        ActorId = actorId,
                        TimerManager = new NoOpActorTimerManager(),
                    });
                    actor = new IdempotencyAdmissionActor(host, NullLogger<IdempotencyAdmissionActor>.Instance, clock);
                    ActorStateManagerProperty.SetValue(actor, new RecordingActorStateManager());
                    _admissions[id] = actor;
                }

                return (TActorInterface)(object)actor;
            }

            if (typeof(TActorInterface) == typeof(IIdempotencyAdmissionDirectoryActor))
            {
                if (!_directories.TryGetValue(id, out IdempotencyAdmissionDirectoryActor? actor))
                {
                    ActorHost host = ActorHost.CreateForTest<IdempotencyAdmissionDirectoryActor>(new ActorTestOptions
                    {
                        ActorId = actorId,
                        TimerManager = new NoOpActorTimerManager(),
                    });
                    actor = new IdempotencyAdmissionDirectoryActor(host, NullLogger<IdempotencyAdmissionDirectoryActor>.Instance);
                    ActorStateManagerProperty.SetValue(actor, new RecordingActorStateManager());
                    _directories[id] = actor;
                }

                return (TActorInterface)(object)actor;
            }

            if (typeof(TActorInterface) == typeof(IIdempotencyLegacyInventoryActor))
            {
                if (!_inventories.TryGetValue(id, out IdempotencyLegacyInventoryActor? actor))
                {
                    ActorHost host = ActorHost.CreateForTest<IdempotencyLegacyInventoryActor>(new ActorTestOptions
                    {
                        ActorId = actorId,
                        TimerManager = new NoOpActorTimerManager(),
                    });
                    actor = new IdempotencyLegacyInventoryActor(host, admissionOptions);
                    ActorStateManagerProperty.SetValue(actor, new RecordingActorStateManager());
                    _inventories[id] = actor;
                }

                return (TActorInterface)(object)actor;
            }

            if (typeof(TActorInterface) == typeof(IIdempotencyTenantLifecycleActor))
            {
                if (!_lifecycles.TryGetValue(id, out IdempotencyTenantLifecycleActor? actor))
                {
                    ActorHost host = ActorHost.CreateForTest<IdempotencyTenantLifecycleActor>(new ActorTestOptions
                    {
                        ActorId = actorId,
                        TimerManager = new NoOpActorTimerManager(),
                    });
                    actor = new IdempotencyTenantLifecycleActor(
                        host,
                        NullLogger<IdempotencyTenantLifecycleActor>.Instance,
                        clock,
                        this,
                        Options.Create(new EventStoreActorOptions()));
                    ActorStateManagerProperty.SetValue(actor, new RecordingActorStateManager());
                    _lifecycles[id] = actor;
                }

                return (TActorInterface)(object)actor;
            }

            throw new NotSupportedException($"Unsupported actor proxy interface '{typeof(TActorInterface).FullName}'.");
        }

        public object CreateActorProxy(ActorId actorId, Type actorInterfaceType, string actorType, ActorProxyOptions? options = null)
            => throw new NotSupportedException();

        public ActorProxy Create(ActorId actorId, string actorType, ActorProxyOptions? options = null)
            => throw new NotSupportedException();

        public TActorInterface CreateActorReminder<TActorInterface>(ActorId actorId, string actorType, ActorProxyOptions? options = null)
            where TActorInterface : IActor
            => throw new NotSupportedException();
    }

    private sealed class TestServerInvokeHttpClientFactory(
        HttpClient serverClient,
        List<long> observedCurrentSequences) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(new ForwardingHandler(serverClient, observedCurrentSequences), disposeHandler: false);

        private sealed class ForwardingHandler(
            HttpClient serverClient,
            List<long> observedCurrentSequences) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                byte[] bodyBytes = request.Content is null
                    ? []
                    : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                using (JsonDocument doc = JsonDocument.Parse(bodyBytes))
                {
                    long sequence = doc.RootElement.TryGetProperty("currentState", out JsonElement state)
                        && state.ValueKind == JsonValueKind.Object
                        && state.TryGetProperty("currentSequence", out JsonElement seq)
                        && seq.TryGetInt64(out long value)
                            ? value
                            : 0L;
                    observedCurrentSequences.Add(sequence);
                }

                using HttpRequestMessage forwarded = new(request.Method, FoldersServerModule.ProcessRoute)
                {
                    Content = new ByteArrayContent(bodyBytes),
                };
                if (request.Content?.Headers.ContentType is { } contentType)
                {
                    forwarded.Content.Headers.ContentType = contentType;
                }

                return await serverClient.SendAsync(forwarded, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private sealed class StaticDomainServiceResolver : IDomainServiceResolver
    {
        public Task<DomainServiceRegistration?> ResolveAsync(
            string tenantId,
            string domain,
            string version = "v1",
            CancellationToken cancellationToken = default)
            => Task.FromResult<DomainServiceRegistration?>(new("folders-server", "process", tenantId, domain, version)
            {
                SupportsSafeDenial = true,
            });
    }

    private sealed class ControlledPermissionEvidenceProvider : IFolderPermissionEvidenceProvider
    {
        public FolderPermissionEvidenceStatus Mode { get; set; } = FolderPermissionEvidenceStatus.Allowed;

        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Mode == FolderPermissionEvidenceStatus.Allowed
                ? FolderPermissionEvidenceResult.Allowed("perm_watermark_v1", organizationId: TenantId)
                : FolderPermissionEvidenceResult.FromStatus(Mode, Mode == FolderPermissionEvidenceStatus.Denied ? "perm_watermark_v1" : null));
    }

    private sealed class NoOpSnapshotManager : ISnapshotManager
    {
        public Task<bool> ShouldCreateSnapshotAsync(string tenantId, string domain, string aggregateType, long currentSequence, long lastSnapshotSequence, CancellationToken cancellationToken = default)
            => Task.FromResult(false);

        public Task<bool> ShouldCreateSnapshotAsync(string tenantId, string domain, long currentSequence, long lastSnapshotSequence)
            => Task.FromResult(false);

        public Task CreateSnapshotAsync(AggregateIdentity identity, long sequenceNumber, object state, IActorStateManager stateManager, string? correlationId = null, CancellationToken cancellationToken = default, bool throwOnFailure = false)
            => Task.CompletedTask;

        public Task<SnapshotRecord?> LoadSnapshotAsync(AggregateIdentity identity, IActorStateManager stateManager, string? correlationId = null, CancellationToken cancellationToken = default)
            => Task.FromResult<SnapshotRecord?>(null);

        public Task<SnapshotLoadResult> InspectSnapshotForManualOverwriteAsync(AggregateIdentity identity, IActorStateManager stateManager, string? correlationId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new SnapshotLoadResult(SnapshotLoadOutcome.Absent, null, null));
    }

    private sealed class NoOpEventPublisher : IEventPublisher
    {
        public Task<EventPublishResult> PublishEventsAsync(
            AggregateIdentity identity,
            IReadOnlyList<ServerEventEnvelope> events,
            string correlationId,
            CancellationToken cancellationToken = default,
            bool triggerProjectionUpdate = true)
            => Task.FromResult(new EventPublishResult(true, events.Count, null));
    }

    private sealed class NoOpDeadLetterPublisher : IDeadLetterPublisher
    {
        public Task<bool> PublishDeadLetterAsync(
            AggregateIdentity identity,
            DeadLetterMessage message,
            CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }

    // CACHE-NON-TENANT: isolated test double for command status store.
    private sealed class InMemoryCommandStatusStore : ICommandStatusStore
    {
        private readonly Dictionary<string, CommandStatusRecord> _records = new(StringComparer.Ordinal);

        public Task WriteStatusAsync(string tenantId, string messageId, CommandStatusRecord status, CancellationToken cancellationToken = default)
        {
            _records[$"{tenantId}:{messageId}"] = status;
            return Task.CompletedTask;
        }

        public Task<CommandStatusRecord?> ReadStatusAsync(string tenantId, string messageId, CancellationToken cancellationToken = default)
            => Task.FromResult(_records.TryGetValue($"{tenantId}:{messageId}", out CommandStatusRecord? status) ? status : null);
    }

    // CACHE-NON-TENANT: isolated test double for command archive store.
    private sealed class InMemoryCommandArchiveStore : ICommandArchiveStore
    {
        private readonly Dictionary<string, ArchivedCommand> _records = new(StringComparer.Ordinal);

        public Task WriteCommandAsync(string tenantId, string messageId, ArchivedCommand command, CancellationToken cancellationToken = default)
        {
            _records[$"{tenantId}:{messageId}"] = command;
            return Task.CompletedTask;
        }

        public Task<ArchivedCommand?> ReadCommandAsync(string tenantId, string messageId, CancellationToken cancellationToken = default)
            => Task.FromResult(_records.TryGetValue($"{tenantId}:{messageId}", out ArchivedCommand? command) ? command : null);
    }

    private sealed class ProcessServerRouteCatalog(IServiceProvider services, Func<IEnumerable<Endpoint>> endpoints) : IRouteCatalogAuthority
    {
        private CommittedRouteCatalogSnapshot? _snapshot;

        public CommittedRouteCatalogSnapshot Snapshot => _snapshot ??= CreateSnapshot();

        public Task<RouteCatalogDispatchLease> AcquireAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new RouteCatalogDispatchLease(Snapshot, static () => Task.CompletedTask));

        public Task<RouteCatalogGenerationReadback> ReadbackAsync(CancellationToken cancellationToken = default)
        {
            RouteCatalogEnvelope envelope = Snapshot.Envelope;
            return Task.FromResult(new RouteCatalogGenerationReadback(
                Snapshot.Epoch,
                envelope.Generation,
                Snapshot.RootDigest,
                envelope.RouteFacetDigest,
                envelope.IdempotencyFacetDigest,
                envelope.Profile,
                [],
                true));
        }

        public Task PrepareAsync(RouteCatalogActivation candidate, CancellationToken cancellationToken = default)
            => Task.FromException(new RouteCatalogUnavailableException("Immutable fixture catalog."));

        public Task<RouteCatalogHostAttestation> ReadyAsync(string attemptId, CancellationToken cancellationToken = default)
            => Task.FromException<RouteCatalogHostAttestation>(new RouteCatalogUnavailableException("Immutable fixture catalog."));

        public Task CommitAsync(string attemptId, CancellationToken cancellationToken = default)
            => Task.FromException(new RouteCatalogUnavailableException("Immutable fixture catalog."));

        public Task RollbackAsync(RouteCatalogRollbackRequest request, CancellationToken cancellationToken = default)
            => Task.FromException(new RouteCatalogUnavailableException("Immutable fixture catalog."));

        public Task ReconcileAsync(RouteCatalogQuiescenceRequest request, CancellationToken cancellationToken = default)
            => Task.FromException(new RouteCatalogUnavailableException("Immutable fixture catalog."));

        private CommittedRouteCatalogSnapshot CreateSnapshot()
        {
            using IServiceScope scope = services.CreateScope();
            IServiceProvider local = scope.ServiceProvider;
            DomainProjectionIdentityOptions identity = local.GetRequiredService<IOptions<DomainProjectionIdentityOptions>>().Value;
            List<RouteContractDeclaration> declarations = [];
            List<RouteCatalogEntry> targets = [];
            List<RouteOperationContract> operations = [];
            List<IdempotencyCatalogEntry> admission = [];

            foreach (CommandIntentDeclaration command in FoldersRuntimeCatalogDeclarations.Commands)
            {
                RouteContractDeclaration declaration = new(
                    command.Route.RouteId,
                    "command",
                    FoldersServerModule.DomainName,
                    command.Route.MessageType,
                    null,
                    "v1",
                    1,
                    "workload",
                    EventStoreOperationIdentifiers.DomainServiceProcess,
                    null,
                    [],
                    new(typeof(FolderDomainProcessor).FullName!, "exact", [command.Route.MessageType!], "domain-service", null, []));
                RouteOperationContract operation = RouteOperationSchema.Create(
                    declaration,
                    typeof(DomainServiceRequest),
                    typeof(DomainServiceWireResult),
                    "internal",
                    "agent-eligible",
                    JsonSerializerOptions.Web);
                declarations.Add(declaration);
                operations.Add(operation);
                targets.Add(new(
                    command.Route.RouteId,
                    1,
                    RouteCatalogCodec.ComputeDeclarationDigest(declaration),
                    identity.AppId,
                    "process",
                    identity.ServiceVersion,
                    declaration.CredentialKind,
                    declaration.Operation,
                    false,
                    TenantId,
                    operation.Digest));
                IdempotencyCatalogEntry entry = new(
                    command.Route.RouteId,
                    1,
                    FoldersServerModule.DomainName,
                    command.Route.MessageType!,
                    "hexalith-folders",
                    command.OperationId,
                    "folders-contract-spine-v2",
                    command.DescriptorSchema,
                    RouteCatalogCodec.ComputeDescriptorDigest(command.DescriptorSchema),
                    command.RetentionTier == IdempotencyReplayRetentionTier.Commit ? "commit" : "mutation",
                    "fixture-v1",
                    ["fixture-v1"],
                    "fixture-keys",
                    "fixture-idempotency-ring",
                    "fixture-v1",
                    [new("fixture-v1", "fixture-v1")],
                    "eventstore",
                    string.Empty);
                admission.Add(entry with { ContentDigest = RouteCatalogCodec.ComputeIdempotencyEntryDigest(entry) });
            }

            RouteCatalogEnvelope envelope = RouteCatalogCodec.Seal(new(
                3,
                1,
                "Production",
                false,
                declarations,
                targets,
                admission,
                string.Empty,
                string.Empty,
                operations,
                []));
            return new(
                RouteCatalogCodec.Encode(envelope),
                RouteCatalogCodec.ComputeRootDigest(envelope),
                1,
                RouteCatalogDomainObservation.Auxiliary(local, endpoints()),
                RouteCatalogDomainObservation.Capabilities(local),
                identity.AppId);
        }
    }

    private sealed class NoOpActorTimerManager : ActorTimerManager
    {
        public override Task<IActorReminder> GetReminderAsync(ActorReminderToken reminder) => Task.FromResult<IActorReminder>(null!);

        public override Task RegisterReminderAsync(ActorReminder reminder) => Task.CompletedTask;

        public override Task RegisterTimerAsync(ActorTimer timer) => Task.CompletedTask;

        public override Task UnregisterReminderAsync(ActorReminderToken reminder) => Task.CompletedTask;

        public override Task UnregisterTimerAsync(ActorTimerToken timer) => Task.CompletedTask;
    }

    private sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    // CACHE-NON-TENANT: isolated test-only actor state store recording persisted actor keys and write counts.
    private sealed class RecordingActorStateManager : IActorStateManager
    {
        private readonly Dictionary<string, object?> _store = new(StringComparer.Ordinal);

        public int WriteCount { get; private set; }

        public bool ContainsKey(string stateName) => _store.ContainsKey(stateName);

        public T? TryGetRaw<T>(string stateName)
            => _store.TryGetValue(stateName, out object? value) && value is T typed ? typed : default;

        public Task AddStateAsync<T>(string stateName, T value, CancellationToken cancellationToken = default)
        {
            if (!_store.TryAdd(stateName, value))
            {
                throw new InvalidOperationException($"State '{stateName}' already exists.");
            }

            WriteCount++;
            return Task.CompletedTask;
        }

        public Task AddStateAsync<T>(string stateName, T value, TimeSpan ttl, CancellationToken cancellationToken = default)
            => AddStateAsync(stateName, value, cancellationToken);

        public Task<T> AddOrUpdateStateAsync<T>(string stateName, T addValue, Func<string, T, T> updateValueFactory, CancellationToken cancellationToken = default)
        {
            T next = _store.TryGetValue(stateName, out object? existing) && existing is T typed
                ? updateValueFactory(stateName, typed)
                : addValue;
            _store[stateName] = next;
            WriteCount++;
            return Task.FromResult(next);
        }

        public Task<T> AddOrUpdateStateAsync<T>(string stateName, T addValue, Func<string, T, T> updateValueFactory, TimeSpan ttl, CancellationToken cancellationToken = default)
            => AddOrUpdateStateAsync(stateName, addValue, updateValueFactory, cancellationToken);

        public Task ClearCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> ContainsStateAsync(string stateName, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.ContainsKey(stateName));

        public Task<T> GetOrAddStateAsync<T>(string stateName, T value, CancellationToken cancellationToken = default)
        {
            if (_store.TryGetValue(stateName, out object? existing) && existing is T typed)
            {
                return Task.FromResult(typed);
            }

            _store[stateName] = value;
            WriteCount++;
            return Task.FromResult(value);
        }

        public Task<T> GetOrAddStateAsync<T>(string stateName, T value, TimeSpan ttl, CancellationToken cancellationToken = default)
            => GetOrAddStateAsync(stateName, value, cancellationToken);

        public Task<T> GetStateAsync<T>(string stateName, CancellationToken cancellationToken = default)
            => _store.TryGetValue(stateName, out object? existing) && existing is T typed
                ? Task.FromResult(typed)
                : throw new KeyNotFoundException(stateName);

        public Task RemoveStateAsync(string stateName, CancellationToken cancellationToken = default)
        {
            if (_store.Remove(stateName))
            {
                WriteCount++;
            }

            return Task.CompletedTask;
        }

        public Task SaveStateAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetStateAsync<T>(string stateName, T value, CancellationToken cancellationToken = default)
        {
            _store[stateName] = value;
            WriteCount++;
            return Task.CompletedTask;
        }

        public Task SetStateAsync<T>(string stateName, T value, TimeSpan ttl, CancellationToken cancellationToken = default)
            => SetStateAsync(stateName, value, cancellationToken);

        public Task<bool> TryAddStateAsync<T>(string stateName, T value, CancellationToken cancellationToken = default)
        {
            bool added = _store.TryAdd(stateName, value);
            if (added)
            {
                WriteCount++;
            }

            return Task.FromResult(added);
        }

        public Task<bool> TryAddStateAsync<T>(string stateName, T value, TimeSpan ttl, CancellationToken cancellationToken = default)
            => TryAddStateAsync(stateName, value, cancellationToken);

        public Task<ConditionalValue<T>> TryGetStateAsync<T>(string stateName, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.TryGetValue(stateName, out object? existing) && existing is T typed
                ? new ConditionalValue<T>(true, typed)
                : new ConditionalValue<T>(false, default!));

        public Task<bool> TryRemoveStateAsync(string stateName, CancellationToken cancellationToken = default)
        {
            bool removed = _store.Remove(stateName);
            if (removed)
            {
                WriteCount++;
            }

            return Task.FromResult(removed);
        }

        public Task UnloadStateAsync(string stateName, UnloadStateOptions? options = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}

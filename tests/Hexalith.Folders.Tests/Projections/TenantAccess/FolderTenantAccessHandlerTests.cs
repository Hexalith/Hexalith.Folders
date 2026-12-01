using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Projections.TenantAccess;

public sealed class FolderTenantAccessHandlerTests
{
    private static readonly DateTimeOffset EventTimestamp = new(2026, 5, 18, 12, 0, 0, TimeSpan.Zero);

    private static FolderTenantAccessHandler CreateHandler(IFolderTenantAccessProjectionStore store, DateTimeOffset now)
        => new(store, new FixedUtcClock(now), new TenantAccessOptions());

    [Fact]
    public async Task UserAddedToTenantShouldProjectMetadataOnlyAccessEvidence()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000001", 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000002", 2, principalId: "user-a", role: "TenantOwner"),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.TenantId.ShouldBe("tenant-a");
        projection.Enabled.ShouldBeTrue();
        projection.Watermark.ShouldBe(2);
        projection.LastEventTimestamp.ShouldBe(EventTimestamp);
        projection.Principals.Keys.ShouldContain("user-a");
        projection.Principals["user-a"].Role.ShouldBe("TenantOwner");
    }

    [Fact]
    public async Task DuplicateMessageWithDivergentMetadataShouldRecordReplayConflictWithoutAdvancingWatermark()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        string messageId = "01J00000000000000000000010";
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", messageId, 1, payloadFingerprint: "created"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantDisabled, "tenant-a", messageId, 2, payloadFingerprint: "disabled"),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.Watermark.ShouldBe(1);
        projection.ReplayConflict.ShouldBeTrue();
        projection.Enabled.ShouldBeTrue();
    }

    [Fact]
    public async Task NonFoldersConfigurationShouldBeIgnoredAndRemovedFoldersConfigurationShouldBeTombstoned()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000020", 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantConfigurationSet, "tenant-a", "01J00000000000000000000021", 2, configurationKey: "billing.plan"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantConfigurationSet, "tenant-a", "01J00000000000000000000022", 3, configurationKey: "folders.create.enabled"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantConfigurationRemoved, "tenant-a", "01J00000000000000000000023", 4, configurationKey: "folders.create.enabled"),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.ConfigurationKeys.ShouldNotContain("billing.plan");
        projection.ConfigurationKeys.ShouldNotContain("folders.create.enabled");
        projection.RemovedConfigurationKeys.ShouldContain("folders.create.enabled");
    }

    [Fact]
    public async Task FutureTimestampShouldMarkProjectionMalformedAndFailClosed()
    {
        DateTimeOffset now = EventTimestamp;
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, now);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000030", 1, timestamp: now.AddMinutes(5)),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.MalformedEvidence.ShouldBeTrue();
        projection.Watermark.ShouldBe(0);
    }

    [Fact]
    public async Task DuplicateMessageWithRotatedCorrelationIdShouldBeNoOp()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000040", 1, payloadFingerprint: "same", correlationId: "corr-a"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000040", 1, payloadFingerprint: "same", correlationId: "corr-b"),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.Watermark.ShouldBe(1);
        projection.ReplayConflict.ShouldBeFalse();
        projection.ProcessedMessages.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OutOfOrderDeliveryShouldNotAdvanceProjectionOrMarkMalformed()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000050", 2),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantDisabled, "tenant-a", "01J00000000000000000000049", 1),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.Enabled.ShouldBeTrue();
        projection.Watermark.ShouldBe(2);
        projection.MalformedEvidence.ShouldBeFalse();
        projection.ReplayConflict.ShouldBeFalse();
    }

    [Fact]
    public async Task MissingMessageIdOrMembershipPrincipalShouldMarkProjectionMalformed()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", string.Empty, 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-b", "01J00000000000000000000060", 1, role: "TenantReader"),
            cancellationToken);

        (await store.GetAsync("tenant-a", cancellationToken)).ShouldNotBeNull().MalformedEvidence.ShouldBeTrue();
        (await store.GetAsync("tenant-b", cancellationToken)).ShouldNotBeNull().MalformedEvidence.ShouldBeTrue();
    }

    [Fact]
    public async Task UserRemovalRoleChangeAndTenantDisabledShouldFailClosedThroughAuthorizer()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        TenantAccessOptions options = new();
        FolderTenantAccessHandler handler = new(store, new FixedUtcClock(EventTimestamp.AddMinutes(1)), options);
        TenantAccessAuthorizer authorizer = new(store, new FixedUtcClock(EventTimestamp.AddMinutes(1)), options);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000070", 1), cancellationToken);
        await handler.HandleAsync(Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000071", 2, principalId: "user-a", role: "TenantReader"), cancellationToken);
        await handler.HandleAsync(Event(FolderTenantAccessEventKind.UserRoleChanged, "tenant-a", "01J00000000000000000000072", 3, principalId: "user-a", role: "TenantOwner"), cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);
        projection.ShouldNotBeNull();
        projection.Principals["user-a"].Role.ShouldBe("TenantOwner");
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-a"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.Allowed);

        await handler.HandleAsync(Event(FolderTenantAccessEventKind.UserRemovedFromTenant, "tenant-a", "01J00000000000000000000073", 4, principalId: "user-a"), cancellationToken);
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-a"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.Denied);

        await handler.HandleAsync(Event(FolderTenantAccessEventKind.TenantDisabled, "tenant-a", "01J00000000000000000000074", 5), cancellationToken);
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-a"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.DisabledTenant);
    }

    [Fact]
    public async Task ConcurrencyConflictShouldRetryWithinConfiguredAttempts()
    {
        FlakySaveStore store = new(new TenantAccessConcurrencyException("tenant-a", 0, 1));
        FolderTenantAccessHandler handler = new(
            store,
            new FixedUtcClock(EventTimestamp.AddMinutes(1)),
            new TenantAccessOptions { ConcurrencyRetryAttempts = 2 });
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000080", 1),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);
        projection.ShouldNotBeNull();
        projection.Enabled.ShouldBeTrue();
        store.SaveAttempts.ShouldBe(2);
    }

    [Fact]
    public async Task TransientPersistenceFailureShouldRetryWithinConfiguredAttempts()
    {
        FlakySaveStore store = new(new TenantAccessTransientPersistenceException("tenant-a"));
        FolderTenantAccessHandler handler = new(
            store,
            new FixedUtcClock(EventTimestamp.AddMinutes(1)),
            new TenantAccessOptions { ConcurrencyRetryAttempts = 2 });
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000090", 1),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);
        projection.ShouldNotBeNull();
        projection.Enabled.ShouldBeTrue();
        store.SaveAttempts.ShouldBe(2);
    }

    [Fact]
    public async Task OutOfOrderEarlierGrantShouldBeAppliedWithoutRegressingWatermark()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        TenantAccessOptions options = new();
        DateTimeOffset laterTimestamp = EventTimestamp.AddSeconds(30);
        FolderTenantAccessHandler handler = new(store, new FixedUtcClock(laterTimestamp.AddMinutes(1)), options);
        TenantAccessAuthorizer authorizer = new(store, new FixedUtcClock(laterTimestamp.AddMinutes(1)), options);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000102", 2, timestamp: laterTimestamp),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000101", 1, principalId: "user-a", role: "TenantOwner", timestamp: EventTimestamp),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.Enabled.ShouldBeTrue();
        projection.LifecycleSequenceNumber.ShouldBe(2);
        projection.Principals.ShouldContainKey("user-a");
        projection.Principals["user-a"].Role.ShouldBe("TenantOwner");
        projection.PrincipalSequenceNumbers["user-a"].ShouldBe(1);
        projection.Watermark.ShouldBe(2);
        projection.ProjectionWatermark.ShouldBe("tenant-a:2");
        projection.LastEventTimestamp.ShouldBe(laterTimestamp);
        projection.ProcessedMessages.ShouldContainKey("01J00000000000000000000101");
        projection.ProcessedMessages.ShouldContainKey("01J00000000000000000000102");
        projection.MalformedEvidence.ShouldBeFalse();
        projection.ReplayConflict.ShouldBeFalse();
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-a"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.Allowed);
    }

    [Fact]
    public async Task OutOfOrderEarlierTenantCreatedAfterPrincipalGrantShouldEnableTenant()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        TenantAccessOptions options = new();
        FolderTenantAccessHandler handler = new(store, new FixedUtcClock(EventTimestamp.AddMinutes(1)), options);
        TenantAccessAuthorizer authorizer = new(store, new FixedUtcClock(EventTimestamp.AddMinutes(1)), options);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000112", 2, principalId: "user-a", role: "TenantOwner"),
            cancellationToken);
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-a"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.DisabledTenant);

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000111", 1),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);
        projection.ShouldNotBeNull();
        projection.Enabled.ShouldBeTrue();
        projection.LifecycleSequenceNumber.ShouldBe(1);
        projection.Watermark.ShouldBe(2);
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-a"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.Allowed);
    }

    [Fact]
    public async Task OutOfOrderEarlierRevokeShouldRevokePrincipalWithoutRegressingWatermark()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        TenantAccessOptions options = new();
        FolderTenantAccessHandler handler = new(store, new FixedUtcClock(EventTimestamp.AddMinutes(1)), options);
        TenantAccessAuthorizer authorizer = new(store, new FixedUtcClock(EventTimestamp.AddMinutes(1)), options);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000121", 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000122", 2, principalId: "user-a", role: "TenantOwner"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000124", 4, principalId: "user-b", role: "TenantReader"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserRemovedFromTenant, "tenant-a", "01J00000000000000000000123", 3, principalId: "user-a"),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.Watermark.ShouldBe(4);
        projection.ProjectionWatermark.ShouldBe("tenant-a:4");
        projection.Principals.ShouldNotContainKey("user-a");
        projection.PrincipalSequenceNumbers["user-a"].ShouldBe(3);
        projection.Principals.ShouldContainKey("user-b");
        projection.PrincipalSequenceNumbers["user-b"].ShouldBe(4);
        projection.MalformedEvidence.ShouldBeFalse();
        projection.ReplayConflict.ShouldBeFalse();
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-a"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.Denied);
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-b"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.Allowed);
    }

    [Fact]
    public async Task OutOfOrderEarlierTenantDisabledShouldApplyWhenNewerThanPriorLifecycleEvent()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        TenantAccessOptions options = new();
        FolderTenantAccessHandler handler = new(store, new FixedUtcClock(EventTimestamp.AddMinutes(1)), options);
        TenantAccessAuthorizer authorizer = new(store, new FixedUtcClock(EventTimestamp.AddMinutes(1)), options);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000131", 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000133", 3, principalId: "user-a", role: "TenantOwner"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantDisabled, "tenant-a", "01J00000000000000000000132", 2),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.Enabled.ShouldBeFalse();
        projection.LifecycleSequenceNumber.ShouldBe(2);
        projection.Watermark.ShouldBe(3);
        (await authorizer.AuthorizeMutationAsync(Context("tenant-a", "user-a"), cancellationToken)).Outcome.ShouldBe(TenantAccessOutcome.DisabledTenant);
    }

    [Fact]
    public async Task OutOfOrderStaleEventForSamePrincipalShouldNotOverwriteNewerRevokeOrGrant()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // Stale grant (seq 2) arriving after newer revoke (seq 3) must not resurrect principal.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000141", 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserRemovedFromTenant, "tenant-a", "01J00000000000000000000143", 3, principalId: "user-a"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000142", 2, principalId: "user-a", role: "TenantOwner", payloadFingerprint: "grant-a"),
            cancellationToken);
        // Exact redelivery of superseded message remains idempotent.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000142", 2, principalId: "user-a", role: "TenantOwner", payloadFingerprint: "grant-a", correlationId: "corr-retry"),
            cancellationToken);

        FolderTenantAccessProjection? revokedProjection = await store.GetAsync("tenant-a", cancellationToken);
        revokedProjection.ShouldNotBeNull();
        revokedProjection.Principals.ShouldNotContainKey("user-a");
        revokedProjection.PrincipalSequenceNumbers["user-a"].ShouldBe(3);
        revokedProjection.ProcessedMessages.ShouldContainKey("01J00000000000000000000142");
        revokedProjection.MalformedEvidence.ShouldBeFalse();
        revokedProjection.ReplayConflict.ShouldBeFalse();

        // Conflicting redelivery of superseded message ID must fail closed.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000142", 4, principalId: "user-a", role: "TenantOwner", payloadFingerprint: "tampered"),
            cancellationToken);
        (await store.GetAsync("tenant-a", cancellationToken)).ShouldNotBeNull().ReplayConflict.ShouldBeTrue();

        // Stale revoke (seq 2) arriving after newer grant (seq 3) must not revoke principal.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-b", "01J00000000000000000000151", 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-b", "01J00000000000000000000153", 3, principalId: "user-a", role: "TenantOwner"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserRemovedFromTenant, "tenant-b", "01J00000000000000000000152", 2, principalId: "user-a"),
            cancellationToken);

        FolderTenantAccessProjection? grantedProjection = await store.GetAsync("tenant-b", cancellationToken);
        grantedProjection.ShouldNotBeNull();
        grantedProjection.Principals.ShouldContainKey("user-a");
        grantedProjection.Principals["user-a"].Role.ShouldBe("TenantOwner");
        grantedProjection.PrincipalSequenceNumbers["user-a"].ShouldBe(3);
        grantedProjection.MalformedEvidence.ShouldBeFalse();
        grantedProjection.ReplayConflict.ShouldBeFalse();

        // Stale role change (seq 2) arriving after newer role change (seq 3) must not downgrade role.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-c", "01J00000000000000000000161", 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserRoleChanged, "tenant-c", "01J00000000000000000000163", 3, principalId: "user-a", role: "TenantOwner"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserRoleChanged, "tenant-c", "01J00000000000000000000162", 2, principalId: "user-a", role: "TenantReader"),
            cancellationToken);

        FolderTenantAccessProjection? roleProjection = await store.GetAsync("tenant-c", cancellationToken);
        roleProjection.ShouldNotBeNull();
        roleProjection.Principals["user-a"].Role.ShouldBe("TenantOwner");
        roleProjection.PrincipalSequenceNumbers["user-a"].ShouldBe(3);
    }

    [Fact]
    public async Task OutOfOrderConfigurationEventsShouldTrackSequencePerKey()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000171", 1),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantConfigurationRemoved, "tenant-a", "01J00000000000000000000173", 3, configurationKey: "folders.a"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantConfigurationSet, "tenant-a", "01J00000000000000000000176", 6, configurationKey: "folders.b"),
            cancellationToken);
        // Stale set (seq 2) for folders.a must not overwrite seq 3 removal.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantConfigurationSet, "tenant-a", "01J00000000000000000000172", 2, configurationKey: "folders.a"),
            cancellationToken);
        // Unseen earlier set (seq 4) for folders.c must apply even though watermark is 6.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantConfigurationSet, "tenant-a", "01J00000000000000000000174", 4, configurationKey: "folders.c"),
            cancellationToken);
        // Unseen earlier removal (seq 5) for folders.c (newer than seq 4) must tombstone folders.c.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantConfigurationRemoved, "tenant-a", "01J00000000000000000000175", 5, configurationKey: "folders.c"),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.Watermark.ShouldBe(6);
        projection.ConfigurationKeys.ShouldContain("folders.b");
        projection.ConfigurationKeys.ShouldNotContain("folders.a");
        projection.ConfigurationKeys.ShouldNotContain("folders.c");
        projection.RemovedConfigurationKeys.ShouldContain("folders.a");
        projection.RemovedConfigurationKeys.ShouldContain("folders.c");
        projection.ConfigurationKeySequenceNumbers["folders.a"].ShouldBe(3);
        projection.ConfigurationKeySequenceNumbers["folders.b"].ShouldBe(6);
        projection.ConfigurationKeySequenceNumbers["folders.c"].ShouldBe(5);
    }

    [Fact]
    public async Task DifferentMessageIdAtAlreadyProcessedSequenceNumberShouldRecordReplayConflict()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-a", "01J00000000000000000000181", 2),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000182", 2, principalId: "user-a", role: "TenantOwner"),
            cancellationToken);

        FolderTenantAccessProjection? projection = await store.GetAsync("tenant-a", cancellationToken);

        projection.ShouldNotBeNull();
        projection.ReplayConflict.ShouldBeTrue();
        projection.Principals.ShouldNotContainKey("user-a");
    }

    [Fact]
    public async Task LegacyPrincipalRemovalFloorShouldSurviveAnotherPrincipalEventWhileAllowingFreshGrants()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // Seed a legacy projection where alice was removed at seq 5 before PrincipalSequenceNumbers existed.
        await store.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = "tenant-a",
                Enabled = true,
                Watermark = 5,
                ProjectionWatermark = "tenant-a:5",
                LastEventTimestamp = EventTimestamp,
                ProcessedMessages =
                {
                    ["01J00000000000000000000201"] = new FolderTenantEventEvidence(
                        "01J00000000000000000000201",
                        "tenant-a",
                        nameof(FolderTenantAccessEventKind.UserRemovedFromTenant),
                        5,
                        EventTimestamp,
                        "tenant-a"),
                },
            },
            cancellationToken);

        // Adding bob at seq 10 populates PrincipalSequenceNumbers without erasing alice's legacy removal floor.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000210", 10, principalId: "bob", role: "TenantReader"),
            cancellationToken);

        // Delayed out-of-order grant for alice at seq 3 must remain ignored so alice is not resurrected.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000203", 3, principalId: "alice", role: "TenantOwner"),
            cancellationToken);

        FolderTenantAccessProjection? afterDelayedAlice = await store.GetAsync("tenant-a", cancellationToken);
        afterDelayedAlice.ShouldNotBeNull();
        afterDelayedAlice.Principals.ShouldNotContainKey("alice");
        afterDelayedAlice.Principals.ShouldContainKey("bob");
        afterDelayedAlice.PrincipalSequenceNumbers["bob"].ShouldBe(10);
        afterDelayedAlice.MalformedEvidence.ShouldBeFalse();
        afterDelayedAlice.ReplayConflict.ShouldBeFalse();

        // A new removal of bob at seq 11 is tracked in PrincipalSequenceNumbers["bob"] = 11, so it does
        // not raise the legacy removal floor above seq 5; a fresh grant for charlie at seq 6 still applies.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserRemovedFromTenant, "tenant-a", "01J00000000000000000000211", 11, principalId: "bob"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-a", "01J00000000000000000000206", 6, principalId: "charlie", role: "TenantReader"),
            cancellationToken);

        FolderTenantAccessProjection? finalProjection = await store.GetAsync("tenant-a", cancellationToken);
        finalProjection.ShouldNotBeNull();
        finalProjection.Principals.ShouldNotContainKey("alice");
        finalProjection.Principals.ShouldNotContainKey("bob");
        finalProjection.PrincipalSequenceNumbers["bob"].ShouldBe(11);
        finalProjection.Principals.ShouldContainKey("charlie");
        finalProjection.PrincipalSequenceNumbers["charlie"].ShouldBe(6);
        finalProjection.MalformedEvidence.ShouldBeFalse();
        finalProjection.ReplayConflict.ShouldBeFalse();
    }

    [Fact]
    public async Task LegacyDisabledProjectionShouldIgnoreOutOfOrderEnableAtOrBelowWatermark()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        FolderTenantAccessHandler handler = CreateHandler(store, EventTimestamp.AddMinutes(1));
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // Seeded/legacy disabled projection with Watermark = 5 and no lifecycle sequence recorded.
        await store.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = "tenant-disabled-a",
                Enabled = false,
                Watermark = 5,
                ProjectionWatermark = "tenant-disabled-a:5",
                LastEventTimestamp = EventTimestamp,
            },
            cancellationToken);

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-disabled-a", "01J00000000000000000000303", 3),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantEnabled, "tenant-disabled-a", "01J00000000000000000000305", 5),
            cancellationToken);

        FolderTenantAccessProjection? stillDisabled = await store.GetAsync("tenant-disabled-a", cancellationToken);
        stillDisabled.ShouldNotBeNull();
        stillDisabled.Enabled.ShouldBeFalse();
        stillDisabled.LifecycleSequenceNumber.ShouldBe(5);
        stillDisabled.MalformedEvidence.ShouldBeFalse();
        stillDisabled.ReplayConflict.ShouldBeFalse();

        // Also ensure an intervening non-lifecycle event on a seeded disabled projection preserves the legacy floor.
        await store.SaveAsync(
            new FolderTenantAccessProjection
            {
                TenantId = "tenant-disabled-b",
                Enabled = false,
                Watermark = 5,
                ProjectionWatermark = "tenant-disabled-b:5",
                LastEventTimestamp = EventTimestamp,
            },
            cancellationToken);

        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.UserAddedToTenant, "tenant-disabled-b", "01J00000000000000000000310", 10, principalId: "bob", role: "TenantReader"),
            cancellationToken);
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantCreated, "tenant-disabled-b", "01J00000000000000000000304", 4),
            cancellationToken);

        FolderTenantAccessProjection? preserved = await store.GetAsync("tenant-disabled-b", cancellationToken);
        preserved.ShouldNotBeNull();
        preserved.Enabled.ShouldBeFalse();
        preserved.LifecycleSequenceNumber.ShouldBe(5);

        // A genuinely newer TenantEnabled above the legacy watermark (seq 6 > 5) re-enables the tenant.
        await handler.HandleAsync(
            Event(FolderTenantAccessEventKind.TenantEnabled, "tenant-disabled-b", "01J00000000000000000000306", 6),
            cancellationToken);

        FolderTenantAccessProjection? reEnabled = await store.GetAsync("tenant-disabled-b", cancellationToken);
        reEnabled.ShouldNotBeNull();
        reEnabled.Enabled.ShouldBeTrue();
        reEnabled.LifecycleSequenceNumber.ShouldBe(6);
    }

    private static FolderTenantAccessEvent Event(
        FolderTenantAccessEventKind kind,
        string tenantId,
        string messageId,
        long sequenceNumber,
        string? principalId = null,
        string? role = null,
        string? configurationKey = null,
        string? payloadFingerprint = null,
        DateTimeOffset? timestamp = null,
        string correlationId = "correlation-a")
        => new(
            kind,
            tenantId,
            messageId,
            sequenceNumber,
            timestamp ?? EventTimestamp,
            correlationId,
            principalId,
            role,
            ConfigurationKey: configurationKey,
            PayloadFingerprint: payloadFingerprint ?? tenantId);

    private static TenantAccessAuthorizationContext Context(string tenantId, string principalId)
        => new(tenantId, principalId, tenantId);

    private sealed class FlakySaveStore(Exception firstSaveException) : IFolderTenantAccessProjectionStore
    {
        private readonly InMemoryFolderTenantAccessProjectionStore _inner = new();
        private bool _failed;

        public int SaveAttempts { get; private set; }

        public Task<FolderTenantAccessProjection?> GetAsync(string tenantId, CancellationToken cancellationToken = default)
            => _inner.GetAsync(tenantId, cancellationToken);

        public Task SaveAsync(FolderTenantAccessProjection projection, CancellationToken cancellationToken = default)
        {
            SaveAttempts++;
            if (!_failed)
            {
                _failed = true;
                throw firstSaveException;
            }

            return _inner.SaveAsync(projection, cancellationToken);
        }
    }
}

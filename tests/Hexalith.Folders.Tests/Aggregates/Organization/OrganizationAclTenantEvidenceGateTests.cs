using System.Diagnostics;

using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Tests.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Organization;

public sealed class OrganizationAclTenantEvidenceGateTests
{
    [Theory]
    [InlineData(TenantAccessOutcome.Denied, OrganizationAclResultCode.TenantAccessDenied)]
    [InlineData(TenantAccessOutcome.StaleProjection, OrganizationAclResultCode.StaleProjection)]
    [InlineData(TenantAccessOutcome.UnavailableProjection, OrganizationAclResultCode.UnavailableProjection)]
    [InlineData(TenantAccessOutcome.UnknownTenant, OrganizationAclResultCode.UnknownTenant)]
    [InlineData(TenantAccessOutcome.DisabledTenant, OrganizationAclResultCode.DisabledTenant)]
    [InlineData(TenantAccessOutcome.MalformedEvidence, OrganizationAclResultCode.MalformedEvidence)]
    [InlineData(TenantAccessOutcome.TenantMismatch, OrganizationAclResultCode.TenantMismatch)]
    [InlineData(TenantAccessOutcome.MissingAuthoritativeTenant, OrganizationAclResultCode.MissingAuthoritativeTenant)]
    [InlineData(TenantAccessOutcome.ReplayConflict, OrganizationAclResultCode.ReplayConflict)]
    public void RejectedTenantEvidenceShouldPreventAllStreamSideEffects(
        TenantAccessOutcome outcome,
        OrganizationAclResultCode expectedCode)
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);

        OrganizationAclResult result = gate.Handle(
            AclCommandFactory.Grant(),
            Evidence(outcome));

        result.Code.ShouldBe(expectedCode);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
        repository.DiagnosticsQueried.ShouldBe(0);
        repository.AuditResourcesQueried.ShouldBe(0);
    }

    [Fact]
    public async Task FutureTenantProjectionShouldRejectBeforeAnyStreamAccess()
    {
        DateTimeOffset now = EffectivePermissionsTestSupport.Now;
        FolderTenantAccessProjection projection = EffectivePermissionsTestSupport.TenantProjection("tenant-a", "user-a");
        projection.LastEventTimestamp = now.AddTicks(1);
        TenantAccessAuthorizer authorizer = new(
            new CountingTenantAccessProjectionStore(projection),
            new FixedUtcClock(now),
            new TenantAccessOptions());
        TenantAccessAuthorizationResult evidence = await authorizer.AuthorizeMutationAsync(
            new TenantAccessAuthorizationContext("tenant-a", "user-a", "tenant-a"),
            TestContext.Current.CancellationToken);
        RecordingOrganizationAclRepository repository = new();

        OrganizationAclResult result = new OrganizationAclTenantGate(repository).Handle(AclCommandFactory.Grant(), evidence);

        evidence.FreshnessStatus.ShouldBe(TenantProjectionFreshnessStatus.Future);
        evidence.Outcome.ShouldBe(TenantAccessOutcome.MalformedEvidence);
        result.Code.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public void AllowedTenantEvidenceShouldUseAuthoritativeTenantInsteadOfPayloadTenant()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);

        OrganizationAclResult result = gate.Handle(
            AclCommandFactory.Grant(payloadTenantId: "tenant-a"),
            Evidence(TenantAccessOutcome.Allowed, tenantId: "tenant-a"));

        result.Code.ShouldBe(OrganizationAclResultCode.Accepted);
        repository.LastStreamName.ShouldBe("tenant-a:organizations:organization-a");
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(1);
        repository.EventsAppended.ShouldBe(2);
    }

    [Fact]
    public void PayloadTenantMismatchShouldRejectBeforeStreamConstruction()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);

        OrganizationAclResult result = gate.Handle(
            AclCommandFactory.Grant(payloadTenantId: "tenant-from-payload"),
            Evidence(TenantAccessOutcome.Allowed, tenantId: "tenant-a"));

        result.Code.ShouldBe(OrganizationAclResultCode.TenantMismatch);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public void ConflictingCommandEntriesShouldRejectBeforeStreamConstruction()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        OrganizationAclOperation grant = AclCommandFactory.Operation(OrganizationAclOperationIntent.Grant);
        OrganizationAclOperation revoke = grant with { Intent = OrganizationAclOperationIntent.Revoke };

        OrganizationAclResult result = gate.Handle(
            AclCommandFactory.Initialize(grant, revoke),
            Evidence(TenantAccessOutcome.Allowed));

        result.Code.ShouldBe(OrganizationAclResultCode.ReplayConflict);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public void IdempotencyConflictShouldRejectAtAppendWithoutPreAppendLookup()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        GrantOrganizationAclPrincipal original = AclCommandFactory.Grant(idempotencyKey: "idem-a", principalId: "principal-a");
        string fingerprint = OrganizationAclCommandValidator.Validate(original).IdempotencyFingerprint;
        repository.RecordIdempotency("tenant-a", "organization-a", "idem-a", fingerprint);

        OrganizationAclResult result = gate.Handle(
            AclCommandFactory.Grant(idempotencyKey: "idem-a", principalId: "principal-b"),
            Evidence(TenantAccessOutcome.Allowed));

        result.Code.ShouldBe(OrganizationAclResultCode.IdempotencyConflict);
        result.Events.ShouldBeEmpty();
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(1);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public void IdempotencyReplayShouldRejectAtAppendWithoutPreAppendLookup()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        GrantOrganizationAclPrincipal original = AclCommandFactory.Grant(idempotencyKey: "idem-a", principalId: "principal-a");
        string fingerprint = OrganizationAclCommandValidator.Validate(original).IdempotencyFingerprint;
        repository.RecordIdempotency("tenant-a", "organization-a", "idem-a", fingerprint);

        OrganizationAclResult result = gate.Handle(
            original,
            Evidence(TenantAccessOutcome.Allowed));

        result.Code.ShouldBe(OrganizationAclResultCode.AlreadyApplied);
        result.Events.ShouldBeEmpty();
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(1);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public void ReplayAndConflictAfterAcceptedGrantShouldNotCallPreAppendLookupOrAppendEvents()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        GrantOrganizationAclPrincipal original = AclCommandFactory.Grant(idempotencyKey: "idem-a", principalId: "principal-a");

        OrganizationAclResult accepted = gate.Handle(original, Evidence(TenantAccessOutcome.Allowed));
        accepted.Code.ShouldBe(OrganizationAclResultCode.Accepted);
        int eventsAfterAccepted = repository.EventsAppended;
        eventsAfterAccepted.ShouldBeGreaterThan(0);

        OrganizationAclResult replay = gate.Handle(original, Evidence(TenantAccessOutcome.Allowed));
        OrganizationAclResult conflict = gate.Handle(
            AclCommandFactory.Grant(idempotencyKey: "idem-a", principalId: "principal-b"),
            Evidence(TenantAccessOutcome.Allowed));

        replay.Code.ShouldBe(OrganizationAclResultCode.AlreadyApplied);
        replay.Events.ShouldBeEmpty();
        conflict.Code.ShouldBe(OrganizationAclResultCode.IdempotencyConflict);
        conflict.Events.ShouldBeEmpty();
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(1);
        repository.EventsAppended.ShouldBe(eventsAfterAccepted);
    }

    [Theory]
    [InlineData(OrganizationAclAppendOutcome.FingerprintMatched, OrganizationAclResultCode.AlreadyApplied)]
    [InlineData(OrganizationAclAppendOutcome.FingerprintConflict, OrganizationAclResultCode.IdempotencyConflict)]
    public void AppendRaceOutcomesShouldReturnStableIdempotencyResults(
        OrganizationAclAppendOutcome appendOutcome,
        OrganizationAclResultCode expectedCode)
    {
        RecordingOrganizationAclRepository repository = new()
        {
            ForcedAppendOutcome = appendOutcome,
        };
        OrganizationAclTenantGate gate = new(repository);

        OrganizationAclResult result = gate.Handle(
            AclCommandFactory.Grant(),
            Evidence(TenantAccessOutcome.Allowed));

        result.Code.ShouldBe(expectedCode);
        result.Events.ShouldBeEmpty();
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(1);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public void ConstructorShouldRejectNullRepository()
    {
        Should.Throw<ArgumentNullException>(() => new OrganizationAclTenantGate(null!));
    }

    [Fact]
    public void AddOrganizationAclTenantGateShouldRegisterScopedGateOverRepository()
    {
        ServiceCollection services = new();
        RecordingOrganizationAclRepository repository = new();
        services.AddSingleton<IOrganizationAclRepository>(repository);
        services.AddOrganizationAclTenantGate();

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });

        using IServiceScope scopeA = provider.CreateScope();
        using IServiceScope scopeB = provider.CreateScope();

        OrganizationAclTenantGate gateA1 = scopeA.ServiceProvider.GetRequiredService<OrganizationAclTenantGate>();
        OrganizationAclTenantGate gateA2 = scopeA.ServiceProvider.GetRequiredService<OrganizationAclTenantGate>();
        OrganizationAclTenantGate gateB = scopeB.ServiceProvider.GetRequiredService<OrganizationAclTenantGate>();

        gateA1.ShouldBeSameAs(gateA2);
        gateA1.ShouldNotBeSameAs(gateB);
    }

    [Theory]
    [InlineData(TenantAccessOutcome.Denied, OrganizationAclResultCode.TenantAccessDenied)]
    [InlineData(TenantAccessOutcome.TenantMismatch, OrganizationAclResultCode.TenantMismatch)]
    [InlineData(TenantAccessOutcome.DisabledTenant, OrganizationAclResultCode.DisabledTenant)]
    [InlineData(TenantAccessOutcome.StaleProjection, OrganizationAclResultCode.StaleProjection)]
    [InlineData(TenantAccessOutcome.UnavailableProjection, OrganizationAclResultCode.UnavailableProjection)]
    [InlineData((TenantAccessOutcome)999, OrganizationAclResultCode.MalformedEvidence)]
    public async Task HandleAsyncDeniedTenantEvidenceShouldNeverTouchRepositoryOrHooks(
        TenantAccessOutcome outcome,
        OrganizationAclResultCode expectedCode)
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        bool beforeHandleCalled = false;
        bool beforeAppendCalled = false;

        OrganizationAclResult result = await gate.HandleAsync(
            AclCommandFactory.Grant(),
            Evidence(outcome),
            beforeHandle: (_, _) =>
            {
                beforeHandleCalled = true;
                return null;
            },
            beforeAppendAsync: (_, _, _) =>
            {
                beforeAppendCalled = true;
                return ValueTask.FromResult<OrganizationAclResult?>(null);
            },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(expectedCode);
        result.Events.ShouldBeEmpty();
        beforeHandleCalled.ShouldBeFalse();
        beforeAppendCalled.ShouldBeFalse();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
        repository.IdempotencyLookups.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsyncPayloadTenantMismatchShouldNeverTouchRepositoryOrHooks()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        bool beforeHandleCalled = false;
        bool beforeAppendCalled = false;

        OrganizationAclResult result = await gate.HandleAsync(
            AclCommandFactory.Grant(payloadTenantId: "tenant-other"),
            Evidence(TenantAccessOutcome.Allowed, tenantId: "tenant-a"),
            beforeHandle: (_, _) =>
            {
                beforeHandleCalled = true;
                return null;
            },
            beforeAppendAsync: (_, _, _) =>
            {
                beforeAppendCalled = true;
                return ValueTask.FromResult<OrganizationAclResult?>(null);
            },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(OrganizationAclResultCode.TenantMismatch);
        result.Events.ShouldBeEmpty();
        beforeHandleCalled.ShouldBeFalse();
        beforeAppendCalled.ShouldBeFalse();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsyncBeforeHandleRejectionShouldStopBeforeAppendHookAndRepositoryAppend()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        bool beforeAppendCalled = false;

        OrganizationAclResult result = await gate.HandleAsync(
            AclCommandFactory.Grant(),
            Evidence(TenantAccessOutcome.Allowed),
            beforeHandle: (_, authoritativeCommand) =>
                OrganizationAclResult.Rejected(authoritativeCommand, OrganizationAclResultCode.DuplicateEntry),
            beforeAppendAsync: (_, _, _) =>
            {
                beforeAppendCalled = true;
                return ValueTask.FromResult<OrganizationAclResult?>(null);
            },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(OrganizationAclResultCode.DuplicateEntry);
        result.Events.ShouldBeEmpty();
        beforeAppendCalled.ShouldBeFalse();
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsyncBeforeAppendRejectionShouldPreventAppend()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);

        OrganizationAclResult result = await gate.HandleAsync(
            AclCommandFactory.Grant(),
            Evidence(TenantAccessOutcome.Allowed),
            beforeAppendAsync: (authoritativeCommand, _, _) =>
                ValueTask.FromResult<OrganizationAclResult?>(
                    OrganizationAclResult.Rejected(authoritativeCommand, OrganizationAclResultCode.TenantAccessDenied)),
            cancellationToken: TestContext.Current.CancellationToken);

        result.Code.ShouldBe(OrganizationAclResultCode.TenantAccessDenied);
        result.Events.ShouldBeEmpty();
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsyncBeforeAppendExceptionShouldPropagateWithoutAppending()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(() =>
            gate.HandleAsync(
                AclCommandFactory.Grant(),
                Evidence(TenantAccessOutcome.Allowed),
                beforeAppendAsync: (_, _, _) => throw new InvalidOperationException("reauthorization denied"),
                cancellationToken: TestContext.Current.CancellationToken));

        ex.Message.ShouldBe("reauthorization denied");
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsyncShouldInvokeHooksInOrderAndSkipBeforeAppendOnAlreadyAppliedReplay()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        GrantOrganizationAclPrincipal command = AclCommandFactory.Grant(idempotencyKey: "idem-async");
        List<string> trace = [];

        OrganizationAclResult accepted = await gate.HandleAsync(
            command,
            Evidence(TenantAccessOutcome.Allowed),
            beforeHandle: (_, _) =>
            {
                trace.Add("beforeHandle");
                return null;
            },
            beforeAppendAsync: (_, produced, _) =>
            {
                trace.Add($"beforeAppend:{produced.Events.Count}");
                return ValueTask.FromResult<OrganizationAclResult?>(null);
            },
            TestContext.Current.CancellationToken);

        accepted.Code.ShouldBe(OrganizationAclResultCode.Accepted);
        trace.ShouldBe(["beforeHandle", "beforeAppend:2"]);
        repository.AppendsAttempted.ShouldBe(1);
        repository.EventsAppended.ShouldBe(2);

        trace.Clear();
        OrganizationAclResult replay = await gate.HandleAsync(
            command,
            Evidence(TenantAccessOutcome.Allowed),
            beforeHandle: (_, _) =>
            {
                trace.Add("beforeHandle");
                return null;
            },
            beforeAppendAsync: (_, _, _) =>
            {
                trace.Add("beforeAppend");
                return ValueTask.FromResult<OrganizationAclResult?>(null);
            },
            TestContext.Current.CancellationToken);

        replay.Code.ShouldBe(OrganizationAclResultCode.AlreadyApplied);
        replay.Events.ShouldBeEmpty();
        trace.ShouldBe(["beforeHandle"]);
        repository.AppendsAttempted.ShouldBe(1);
    }

    [Theory]
    [InlineData(OrganizationAclAppendOutcome.FingerprintMatched, OrganizationAclResultCode.AlreadyApplied)]
    [InlineData(OrganizationAclAppendOutcome.FingerprintConflict, OrganizationAclResultCode.IdempotencyConflict)]
    public async Task HandleAsyncAppendRaceOutcomesShouldReturnStableIdempotencyResults(
        OrganizationAclAppendOutcome appendOutcome,
        OrganizationAclResultCode expectedCode)
    {
        RecordingOrganizationAclRepository repository = new()
        {
            ForcedAppendOutcome = appendOutcome,
        };
        OrganizationAclTenantGate gate = new(repository);

        OrganizationAclResult result = await gate.HandleAsync(
            AclCommandFactory.Grant(),
            Evidence(TenantAccessOutcome.Allowed),
            cancellationToken: TestContext.Current.CancellationToken);

        result.Code.ShouldBe(expectedCode);
        result.Events.ShouldBeEmpty();
        repository.AppendsAttempted.ShouldBe(1);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsyncCancelledTokenShouldThrowBeforeTouchingRepository()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            gate.HandleAsync(
                AclCommandFactory.Grant(),
                Evidence(TenantAccessOutcome.Allowed),
                cancellationToken: cts.Token));

        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
    }

    [Fact]
    public void MapAllowedOutcomeShouldStampInvariantViolationTagAndFailClosed()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            OrganizationAclResultCode result = OrganizationAclTenantGate.Map(TenantAccessOutcome.Allowed);

            result.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
            activity.GetTagItem(OrganizationAclTenantGate.AllowedInvariantViolationTag).ShouldBe(true);
            activity.GetTagItem(OrganizationAclTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(OrganizationAclTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public async Task UnknownTenantAccessOutcomeShouldStampUnknownOutcomeTagAndFailClosedBeforeSideEffects()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingOrganizationAclRepository repository = new();
            OrganizationAclTenantGate gate = new(repository);
            const TenantAccessOutcome unknownOutcome = (TenantAccessOutcome)999;

            OrganizationAclResult syncResult = gate.Handle(
                AclCommandFactory.Grant(),
                Evidence(unknownOutcome));

            syncResult.Code.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
            syncResult.Events.ShouldBeEmpty();
            activity.GetTagItem(OrganizationAclTenantGate.UnknownOutcomeTag).ShouldBe("999");
            activity.GetTagItem(OrganizationAclTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(OrganizationAclTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();

            OrganizationAclResult asyncResult = await gate.HandleAsync(
                AclCommandFactory.Grant(),
                Evidence(unknownOutcome),
                cancellationToken: TestContext.Current.CancellationToken);

            asyncResult.Code.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
            asyncResult.Events.ShouldBeEmpty();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.IdempotencyLookups.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
        }
    }

    [Theory]
    [InlineData(TenantAccessOutcome.Denied, OrganizationAclResultCode.TenantAccessDenied)]
    [InlineData(TenantAccessOutcome.StaleProjection, OrganizationAclResultCode.StaleProjection)]
    [InlineData(TenantAccessOutcome.UnavailableProjection, OrganizationAclResultCode.UnavailableProjection)]
    [InlineData(TenantAccessOutcome.UnknownTenant, OrganizationAclResultCode.UnknownTenant)]
    [InlineData(TenantAccessOutcome.DisabledTenant, OrganizationAclResultCode.DisabledTenant)]
    [InlineData(TenantAccessOutcome.MalformedEvidence, OrganizationAclResultCode.MalformedEvidence)]
    [InlineData(TenantAccessOutcome.TenantMismatch, OrganizationAclResultCode.TenantMismatch)]
    [InlineData(TenantAccessOutcome.MissingAuthoritativeTenant, OrganizationAclResultCode.MissingAuthoritativeTenant)]
    [InlineData(TenantAccessOutcome.ReplayConflict, OrganizationAclResultCode.ReplayConflict)]
    public void KnownDeniedTenantAccessOutcomesShouldNotStampInvariantOrUnknownTags(
        TenantAccessOutcome outcome,
        OrganizationAclResultCode expectedCode)
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingOrganizationAclRepository repository = new();
            OrganizationAclTenantGate gate = new(repository);

            OrganizationAclResult result = gate.Handle(
                AclCommandFactory.Grant(),
                Evidence(outcome));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(OrganizationAclTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(OrganizationAclTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(OrganizationAclTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public async Task UnknownAppendOutcomeShouldStampUnknownAppendOutcomeTagAndThrow()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            const OrganizationAclAppendOutcome unknownAppendOutcome = (OrganizationAclAppendOutcome)999;
            RecordingOrganizationAclRepository repository = new()
            {
                ForcedAppendOutcome = unknownAppendOutcome,
            };
            OrganizationAclTenantGate gate = new(repository);

            InvalidOperationException syncEx = Should.Throw<InvalidOperationException>(() => gate.Handle(
                AclCommandFactory.Grant(),
                Evidence(TenantAccessOutcome.Allowed)));
            syncEx.Message.ShouldContain("999");
            activity.GetTagItem(OrganizationAclTenantGate.UnknownAppendOutcomeTag).ShouldBe("999");
            activity.GetTagItem(OrganizationAclTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(OrganizationAclTenantGate.UnknownOutcomeTag).ShouldBeNull();

            InvalidOperationException asyncEx = await Should.ThrowAsync<InvalidOperationException>(() => gate.HandleAsync(
                AclCommandFactory.Grant(),
                Evidence(TenantAccessOutcome.Allowed),
                cancellationToken: TestContext.Current.CancellationToken));
            asyncEx.Message.ShouldContain("999");
            repository.EventsAppended.ShouldBe(0);
        }
    }

    [Theory]
    [InlineData(OrganizationAclAppendOutcome.Appended, OrganizationAclResultCode.Accepted)]
    [InlineData(OrganizationAclAppendOutcome.FingerprintMatched, OrganizationAclResultCode.AlreadyApplied)]
    [InlineData(OrganizationAclAppendOutcome.FingerprintConflict, OrganizationAclResultCode.IdempotencyConflict)]
    public void KnownAppendOutcomesShouldNotStampUnknownAppendOutcomeTag(
        OrganizationAclAppendOutcome appendOutcome,
        OrganizationAclResultCode expectedCode)
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingOrganizationAclRepository repository = new()
            {
                ForcedAppendOutcome = appendOutcome,
            };
            OrganizationAclTenantGate gate = new(repository);

            OrganizationAclResult result = gate.Handle(
                AclCommandFactory.Grant(),
                Evidence(TenantAccessOutcome.Allowed));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(OrganizationAclTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(OrganizationAclTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(OrganizationAclTenantGate.UnknownOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void TaggedArmsShouldNotThrowWhenCurrentActivityIsNull()
    {
        Activity? previous = Activity.Current;
        try
        {
            Activity.Current = null;

            OrganizationAclTenantGate.Map(TenantAccessOutcome.Allowed)
                .ShouldBe(OrganizationAclResultCode.MalformedEvidence);
            OrganizationAclTenantGate.Map((TenantAccessOutcome)999)
                .ShouldBe(OrganizationAclResultCode.MalformedEvidence);

            RecordingOrganizationAclRepository deniedRepository = new();
            OrganizationAclTenantGate deniedGate = new(deniedRepository);
            OrganizationAclResult deniedResult = deniedGate.Handle(
                AclCommandFactory.Grant(),
                Evidence((TenantAccessOutcome)999));

            deniedResult.Code.ShouldBe(OrganizationAclResultCode.MalformedEvidence);
            deniedResult.Events.ShouldBeEmpty();
            deniedRepository.StreamNamesConstructed.ShouldBe(0);
            deniedRepository.EventsAppended.ShouldBe(0);

            RecordingOrganizationAclRepository appendRepository = new()
            {
                ForcedAppendOutcome = (OrganizationAclAppendOutcome)999,
            };
            OrganizationAclTenantGate appendGate = new(appendRepository);

            InvalidOperationException exception = Should.Throw<InvalidOperationException>(() => appendGate.Handle(
                AclCommandFactory.Grant(),
                Evidence(TenantAccessOutcome.Allowed)));

            exception.Message.ShouldContain("999");
            appendRepository.EventsAppended.ShouldBe(0);
        }
        finally
        {
            Activity.Current = previous;
        }
    }

    [Fact]
    public async Task CompetingManagedTenantIdShouldRejectWithTenantMismatchBeforeTouchingRepositoryOrHooks()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        bool beforeHandleCalled = false;
        bool beforeAppendCalled = false;

        GrantOrganizationAclPrincipal competing = AclCommandFactory.Grant(managedTenantId: "tenant-victim");

        OrganizationAclResult syncResult = gate.Handle(
            competing,
            Evidence(TenantAccessOutcome.Allowed, tenantId: "tenant-a"));
        syncResult.Code.ShouldBe(OrganizationAclResultCode.TenantMismatch);
        syncResult.Events.ShouldBeEmpty();

        OrganizationAclResult asyncResult = await gate.HandleAsync(
            competing,
            Evidence(TenantAccessOutcome.Allowed, tenantId: "tenant-a"),
            beforeHandle: (_, _) =>
            {
                beforeHandleCalled = true;
                return null;
            },
            beforeAppendAsync: (_, _, _) =>
            {
                beforeAppendCalled = true;
                return ValueTask.FromResult<OrganizationAclResult?>(null);
            },
            TestContext.Current.CancellationToken);

        asyncResult.Code.ShouldBe(OrganizationAclResultCode.TenantMismatch);
        asyncResult.Events.ShouldBeEmpty();
        beforeHandleCalled.ShouldBeFalse();
        beforeAppendCalled.ShouldBeFalse();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);

        // Blank/whitespace ManagedTenantId is still bound to the authoritative tenant.
        OrganizationAclResult reboundResult = gate.Handle(
            AclCommandFactory.Grant(managedTenantId: "   "),
            Evidence(TenantAccessOutcome.Allowed, tenantId: "tenant-a"));
        reboundResult.Code.ShouldBe(OrganizationAclResultCode.Accepted);
        repository.LastStreamName.ShouldBe("tenant-a:organizations:organization-a");
    }

    [Fact]
    public async Task HandleAsyncBeforeHandleReturningAcceptedShouldThrowWithoutInvokingAggregateOrAppending()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);
        bool beforeAppendCalled = false;

        await Should.ThrowAsync<InvalidOperationException>(() =>
            gate.HandleAsync(
                AclCommandFactory.Grant(),
                Evidence(TenantAccessOutcome.Allowed),
                beforeHandle: (_, authoritativeCommand) => OrganizationAclResult.Accepted(authoritativeCommand, []),
                beforeAppendAsync: (_, _, _) =>
                {
                    beforeAppendCalled = true;
                    return ValueTask.FromResult<OrganizationAclResult?>(null);
                },
                cancellationToken: TestContext.Current.CancellationToken));

        beforeAppendCalled.ShouldBeFalse();
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsyncBeforeAppendReturningAcceptedShouldThrowWithoutAppending()
    {
        RecordingOrganizationAclRepository repository = new();
        OrganizationAclTenantGate gate = new(repository);

        await Should.ThrowAsync<InvalidOperationException>(() =>
            gate.HandleAsync(
                AclCommandFactory.Grant(),
                Evidence(TenantAccessOutcome.Allowed),
                beforeAppendAsync: (authoritativeCommand, _, _) =>
                    ValueTask.FromResult<OrganizationAclResult?>(OrganizationAclResult.Accepted(authoritativeCommand, [])),
                cancellationToken: TestContext.Current.CancellationToken));

        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    private static (ActivitySource Source, ActivityListener Listener, Activity Activity) StartIsolatedActivity()
    {
        string sourceName = $"Hexalith.Folders.Tests.OrganizationAclGate.{Guid.NewGuid():N}";
        ActivitySource source = new(sourceName);
        ActivityListener listener = new()
        {
            ShouldListenTo = candidate => string.Equals(candidate.Name, sourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        try
        {
            Activity activity = source.StartActivity("organization-acl-gate-test").ShouldNotBeNull();
            return (source, listener, activity);
        }
        catch
        {
            listener.Dispose();
            source.Dispose();
            throw;
        }
    }

    private static TenantAccessAuthorizationResult Evidence(TenantAccessOutcome outcome, string? tenantId = "tenant-a")
        => new(
            outcome,
            outcome == TenantAccessOutcome.Allowed ? "allowed" : "denied",
            tenantId,
            "tenant-a:7",
            new DateTimeOffset(2026, 5, 18, 12, 0, 0, TimeSpan.Zero),
            TimeSpan.FromMinutes(1),
            TenantProjectionFreshnessStatus.Fresh,
            "local-projection");
}

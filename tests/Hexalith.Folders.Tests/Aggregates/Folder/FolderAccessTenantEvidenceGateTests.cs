using System.Diagnostics;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

public sealed class FolderAccessTenantEvidenceGateTests
{
    [Theory]
    [InlineData(TenantAccessOutcome.Denied, FolderResultCode.TenantAccessDenied)]
    [InlineData(TenantAccessOutcome.StaleProjection, FolderResultCode.StaleProjection)]
    [InlineData(TenantAccessOutcome.UnavailableProjection, FolderResultCode.UnavailableProjection)]
    [InlineData(TenantAccessOutcome.UnknownTenant, FolderResultCode.UnknownTenant)]
    [InlineData(TenantAccessOutcome.DisabledTenant, FolderResultCode.DisabledTenant)]
    [InlineData(TenantAccessOutcome.MalformedEvidence, FolderResultCode.MalformedEvidence)]
    [InlineData(TenantAccessOutcome.TenantMismatch, FolderResultCode.TenantMismatch)]
    [InlineData(TenantAccessOutcome.MissingAuthoritativeTenant, FolderResultCode.MissingAuthoritativeTenant)]
    [InlineData(TenantAccessOutcome.ReplayConflict, FolderResultCode.ReplayConflict)]
    public void RejectedTenantEvidenceShouldPreventAllProtectedResourceTouches(
        TenantAccessOutcome outcome,
        FolderResultCode expectedCode)
    {
        RecordingFolderRepository repository = new();
        FolderAccessTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.GrantAccess(),
            Evidence(outcome),
            FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

        result.Code.ShouldBe(expectedCode);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
        repository.DiagnosticsQueried.ShouldBe(0);
        repository.AuditResourcesQueried.ShouldBe(0);
        repository.ProviderReadinessChecked.ShouldBe(0);
        repository.RepositoriesCreated.ShouldBe(0);
    }

    [Fact]
    public void TenantDeniedResultShouldNotEchoAuthorizerSuppliedTenantId()
    {
        // P6 lock-in: the tenant-denied path must not echo the authorizer-supplied tenant
        // identity back to the caller. The caller has not proven the right to see whether
        // the tenant exists, so result.ManagedTenantId must be null.
        RecordingFolderRepository repository = new();
        FolderAccessTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.GrantAccess(),
            Evidence(TenantAccessOutcome.Denied, "tenant-private-victim"),
            FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

        result.Code.ShouldBe(FolderResultCode.TenantAccessDenied);
        result.ManagedTenantId.ShouldBeNull();
        result.FolderId.ShouldBeNull();
        result.OrganizationId.ShouldBeNull();
    }

    [Theory]
    [InlineData("payload")]
    [InlineData("route")]
    [InlineData("query")]
    [InlineData("header")]
    [InlineData("forwarded")]
    [InlineData("metadata")]
    [InlineData("envelope")]
    public void ClientControlledTenantIdsShouldRejectBeforeStreamConstruction(string source)
    {
        RecordingFolderRepository repository = new();
        FolderAccessTenantGate gate = new(repository);

        Dictionary<string, string?> clientTenantIds = new(StringComparer.Ordinal)
        {
            [source] = "tenant-from-client",
        };

        GrantFolderAccess command = source == "payload"
            ? FolderCommandFactory.GrantAccess(payloadTenantId: "tenant-from-client")
            : FolderCommandFactory.GrantAccess(clientTenantIds: clientTenantIds);

        FolderResult result = gate.Handle(
            command,
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

        result.Code.ShouldBe(FolderResultCode.TenantMismatch);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
    }

    [Theory]
    [InlineData("", "tenant-a")]
    [InlineData(" ", null)]
    [InlineData("\t", "tenant-a")]
    public void BlankClientTenantSourceShouldRejectBeforeStreamConstruction(string source, string? value)
    {
        RecordingFolderRepository repository = new();
        FolderAccessTenantGate gate = new(repository);
        GrantFolderAccess command = FolderCommandFactory.GrantAccess(
            clientTenantIds: new Dictionary<string, string?> { [source] = value });

        FolderResult result = gate.Handle(
            command,
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

        result.Code.ShouldBe(FolderResultCode.TenantMismatch);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
    }

    [Fact]
    public void CommandManagedTenantIdDifferingFromAuthoritativeShouldRejectBeforeStreamConstruction()
    {
        // P4 lock-in: the command's own ManagedTenantId field is part of the competing-tenant
        // ingress matrix. Submitting a victim-tenant ID via ManagedTenantId while the
        // authorizer resolves a different tenant must fail TenantMismatch instead of silently
        // being rebound by WithAuthoritativeTenant.
        RecordingFolderRepository repository = new();
        FolderAccessTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.GrantAccess(managedTenantId: "tenant-victim"),
            Evidence(TenantAccessOutcome.Allowed, "tenant-attacker"),
            FolderAccessAclEvidence.Allowed("tenant-attacker", "tenant-a", "folder-a", "principal-a"));

        result.Code.ShouldBe(FolderResultCode.TenantMismatch);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
    }

    [Fact]
    public void CommandManagedTenantIdMatchingAuthoritativeShouldProceed()
    {
        // Sanity check: the new ManagedTenantId check does not break the happy path.
        RecordingFolderRepository repository = SeededRepository();
        FolderAccessTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.GrantAccess(
                managedTenantId: "tenant-a",
                clientTenantIds: new Dictionary<string, string?> { ["route"] = "tenant-a", ["header"] = null }),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

        result.Code.ShouldBe(FolderResultCode.Accepted);
        repository.LastStreamName.ShouldBe("tenant-a:folders:folder-a");
    }

    [Fact]
    public void MapAllowedOutcomeShouldStampInvariantViolationTagAndFailClosed()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            FolderResultCode result = FolderAccessTenantGate.Map(TenantAccessOutcome.Allowed);

            result.ShouldBe(FolderResultCode.MalformedEvidence);
            activity.GetTagItem(FolderAccessTenantGate.AllowedInvariantViolationTag).ShouldBe(true);
            activity.GetTagItem(FolderAccessTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void UnknownTenantAccessOutcomeShouldStampUnknownOutcomeTagAndFailClosedBeforeResourceObservation()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = new();
            FolderAccessTenantGate gate = new(repository);
            const TenantAccessOutcome unknownOutcome = (TenantAccessOutcome)999;

            FolderResult result = gate.Handle(
                FolderCommandFactory.GrantAccess(),
                Evidence(unknownOutcome),
                FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

            result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            result.ManagedTenantId.ShouldBeNull();
            result.OrganizationId.ShouldBeNull();
            result.FolderId.ShouldBeNull();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.IdempotencyLookups.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderAccessTenantGate.UnknownOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderAccessTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(TenantAccessOutcome.Denied, FolderResultCode.TenantAccessDenied)]
    [InlineData(TenantAccessOutcome.StaleProjection, FolderResultCode.StaleProjection)]
    [InlineData(TenantAccessOutcome.UnavailableProjection, FolderResultCode.UnavailableProjection)]
    [InlineData(TenantAccessOutcome.UnknownTenant, FolderResultCode.UnknownTenant)]
    [InlineData(TenantAccessOutcome.DisabledTenant, FolderResultCode.DisabledTenant)]
    [InlineData(TenantAccessOutcome.MalformedEvidence, FolderResultCode.MalformedEvidence)]
    [InlineData(TenantAccessOutcome.TenantMismatch, FolderResultCode.TenantMismatch)]
    [InlineData(TenantAccessOutcome.MissingAuthoritativeTenant, FolderResultCode.MissingAuthoritativeTenant)]
    [InlineData(TenantAccessOutcome.ReplayConflict, FolderResultCode.ReplayConflict)]
    public void KnownDeniedTenantAccessOutcomesShouldNotStampInvariantOrUnknownTags(
        TenantAccessOutcome outcome,
        FolderResultCode expectedCode)
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = new();
            FolderAccessTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.GrantAccess(),
                Evidence(outcome),
                FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderAccessTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void UnknownAppendOutcomeShouldStampUnknownAppendOutcomeTagAndFailClosed()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            const FolderAppendOutcome unknownAppendOutcome = (FolderAppendOutcome)999;
            RecordingFolderRepository repository = SeededRepository();
            repository.SimulatedAppendOutcome = unknownAppendOutcome;
            FolderAccessTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.GrantAccess(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

            result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            repository.AppendsAttempted.ShouldBe(1);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderAccessTenantGate.UnknownAppendOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderAccessTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(FolderAppendOutcome.Appended, FolderResultCode.Accepted)]
    [InlineData(FolderAppendOutcome.FingerprintMatched, FolderResultCode.AlreadyApplied)]
    [InlineData(FolderAppendOutcome.FingerprintConflict, FolderResultCode.IdempotencyConflict)]
    [InlineData(FolderAppendOutcome.AppendConflict, FolderResultCode.AppendConflict)]
    public void KnownAppendOutcomesShouldNotStampUnknownAppendOutcomeTag(
        FolderAppendOutcome appendOutcome,
        FolderResultCode expectedCode)
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = SeededRepository();
            repository.SimulatedAppendOutcome = appendOutcome;
            FolderAccessTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.GrantAccess(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderAccessTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void UnknownAclOutcomeShouldStampUnknownAclOutcomeTagAndFailClosedBeforeResourceObservation()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = SeededRepository();
            FolderAccessTenantGate gate = new(repository);
            const FolderAccessAclOutcome unknownAclOutcome = (FolderAccessAclOutcome)999;

            FolderResult result = gate.Handle(
                FolderCommandFactory.GrantAccess(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                new FolderAccessAclEvidence(
                    unknownAclOutcome,
                    "tenant-a",
                    "tenant-a",
                    "folder-a",
                    "principal-a",
                    FolderAccessAclEvidence.ManagementAction));

            result.Code.ShouldBe(FolderResultCode.AclEvidenceUnavailable);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderAccessTenantGate.UnknownAclOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderAccessTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(FolderAccessAclOutcome.Denied, FolderResultCode.FolderAclDenied)]
    [InlineData(FolderAccessAclOutcome.Unavailable, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderAccessAclOutcome.Malformed, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderAccessAclOutcome.Stale, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderAccessAclOutcome.TenantMismatch, FolderResultCode.TenantMismatch)]
    [InlineData(FolderAccessAclOutcome.FolderMismatch, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderAccessAclOutcome.UnsupportedAction, FolderResultCode.AclEvidenceUnavailable)]
    public void KnownDeniedAclOutcomesShouldNotStampUnknownAclOutcomeTag(
        FolderAccessAclOutcome aclOutcome,
        FolderResultCode expectedCode)
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = SeededRepository();
            FolderAccessTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.GrantAccess(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                new FolderAccessAclEvidence(
                    aclOutcome,
                    "tenant-a",
                    "tenant-a",
                    "folder-a",
                    "principal-a",
                    FolderAccessAclEvidence.ManagementAction));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderAccessTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderAccessTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void TaggedArmsShouldNotThrowWhenCurrentActivityIsNull()
    {
        Activity? previous = Activity.Current;
        try
        {
            Activity.Current = null;

            FolderAccessTenantGate.Map(TenantAccessOutcome.Allowed).ShouldBe(FolderResultCode.MalformedEvidence);
            FolderAccessTenantGate.Map((TenantAccessOutcome)999).ShouldBe(FolderResultCode.MalformedEvidence);

            RecordingFolderRepository aclRepository = SeededRepository();
            FolderAccessTenantGate aclGate = new(aclRepository);
            FolderResult aclResult = aclGate.Handle(
                FolderCommandFactory.GrantAccess(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                new FolderAccessAclEvidence(
                    (FolderAccessAclOutcome)999,
                    "tenant-a",
                    "tenant-a",
                    "folder-a",
                    "principal-a",
                    FolderAccessAclEvidence.ManagementAction));

            aclResult.Code.ShouldBe(FolderResultCode.AclEvidenceUnavailable);
            aclResult.IsAccepted.ShouldBeFalse();
            aclResult.Events.ShouldBeEmpty();
            aclRepository.StreamNamesConstructed.ShouldBe(0);
            aclRepository.AppendsAttempted.ShouldBe(0);

            RecordingFolderRepository appendRepository = SeededRepository();
            appendRepository.SimulatedAppendOutcome = (FolderAppendOutcome)999;
            FolderAccessTenantGate appendGate = new(appendRepository);
            FolderResult appendResult = appendGate.Handle(
                FolderCommandFactory.GrantAccess(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderAccessAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"));

            appendResult.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            appendResult.IsAccepted.ShouldBeFalse();
            appendResult.Events.ShouldBeEmpty();
            appendRepository.AppendsAttempted.ShouldBe(1);
            appendRepository.EventsAppended.ShouldBe(0);
        }
        finally
        {
            Activity.Current = previous;
        }
    }

    private static (ActivitySource Source, ActivityListener Listener, Activity Activity) StartIsolatedActivity()
    {
        string sourceName = $"Hexalith.Folders.Tests.AccessGate.{Guid.NewGuid():N}";
        ActivitySource source = new(sourceName);
        ActivityListener listener = new()
        {
            ShouldListenTo = candidate => string.Equals(candidate.Name, sourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        try
        {
            Activity activity = source.StartActivity("access-gate-test").ShouldNotBeNull();
            return (source, listener, activity);
        }
        catch
        {
            listener.Dispose();
            source.Dispose();
            throw;
        }
    }

    internal static TenantAccessAuthorizationResult Evidence(
        TenantAccessOutcome outcome,
        string? tenantId = "tenant-a")
        => new(
            outcome,
            outcome == TenantAccessOutcome.Allowed ? "allowed" : "denied",
            tenantId,
            tenantId is null ? null : $"{tenantId}:7",
            new DateTimeOffset(2026, 5, 19, 8, 0, 0, TimeSpan.Zero),
            TimeSpan.FromMinutes(1),
            TenantProjectionFreshnessStatus.Fresh,
            "local-projection");

    internal static RecordingFolderRepository SeededRepository()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderResult created = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        repository.Seed(streamName, created.Events);
        return repository;
    }
}

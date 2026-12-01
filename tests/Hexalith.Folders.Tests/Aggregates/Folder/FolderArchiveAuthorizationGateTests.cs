using System.Diagnostics;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

public sealed class FolderArchiveAuthorizationGateTests
{
    [Fact]
    public void CancellationBeforeArchiveShouldLeaveTheRepositoryUntouched()
    {
        RecordingFolderRepository repository = new();
        FolderArchiveTenantGate gate = new(repository);

        Should.Throw<OperationCanceledException>(() => gate.HandleCancellable(
            FolderCommandFactory.Archive(),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
            FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"),
            new CancellationToken(canceled: true)));

        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
    }

    [Fact]
    public void CancellationDuringAnArchiveAppendShouldLeaveStateAndFingerprintUntouched()
    {
        using CancellationTokenSource cancellation = new();
        ArchiveCancellationClock repositoryClock = new();

        InMemoryFolderRepository repository = new(timeProvider: repositoryClock);
        FolderStreamName stream = FolderStreamName.Create("tenant-a", "folder-a");
        repository.Seed(stream, FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create()).Events);
        repositoryClock.OnRead = cancellation.Cancel;

        FolderArchiveTenantGate gate = new(repository);
        ArchiveFolder command = FolderCommandFactory.Archive();
        TenantAccessAuthorizationResult tenant = Evidence(TenantAccessOutcome.Allowed, "tenant-a");
        FolderArchiveAclEvidence acl = FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a");
        FolderArchivePolicyEvidence policy = FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1");
        long appendedBefore = repository.EventsAppended;

        Should.Throw<OperationCanceledException>(() => gate.HandleCancellable(command, tenant, acl, policy, cancellation.Token));

        repository.Load(stream).LifecycleState.ShouldBe(FolderLifecycleState.Active);
        repository.TryGetIdempotencyFingerprint(stream, command.IdempotencyKey, out _)
            .ShouldBe(FolderIdempotencyLookupResult.Missing);
        repository.EventsAppended.ShouldBe(appendedBefore);
        gate.Handle(command, tenant, acl, policy).Code.ShouldBe(FolderResultCode.Accepted);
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
    public void RejectedTenantEvidenceShouldPreventArchiveObservation(
        TenantAccessOutcome outcome,
        FolderResultCode expectedCode)
    {
        RecordingFolderRepository repository = new();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(),
            Evidence(outcome),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
            FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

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
    public void MapAllowedOutcomeShouldStampInvariantViolationTagAndFailClosed()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            FolderResultCode result = FolderArchiveTenantGate.Map(TenantAccessOutcome.Allowed);

            result.ShouldBe(FolderResultCode.MalformedEvidence);
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBe(true);
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBeNull();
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
            FolderArchiveTenantGate gate = new(repository);
            const TenantAccessOutcome unknownOutcome = (TenantAccessOutcome)999;

            FolderResult result = gate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(unknownOutcome),
                FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
                FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

            result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            result.ManagedTenantId.ShouldBeNull();
            result.OrganizationId.ShouldBeNull();
            result.FolderId.ShouldBeNull();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.IdempotencyLookups.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBeNull();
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
            FolderArchiveTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(outcome),
                FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
                FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBeNull();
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
            FolderArchiveTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
                FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

            result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            repository.AppendsAttempted.ShouldBe(1);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(FolderAppendOutcome.Appended, FolderResultCode.Accepted)]
    [InlineData(FolderAppendOutcome.FingerprintMatched, FolderResultCode.IdempotentReplay)]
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
            FolderArchiveTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
                FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBeNull();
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
            FolderArchiveTenantGate gate = new(repository);
            const FolderArchiveAclOutcome unknownAclOutcome = (FolderArchiveAclOutcome)999;

            FolderResult result = gate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                new FolderArchiveAclEvidence(
                    unknownAclOutcome,
                    "tenant-a",
                    "tenant-a",
                    "folder-a",
                    "principal-a",
                    FolderArchiveAclEvidence.ArchiveAction),
                FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

            result.Code.ShouldBe(FolderResultCode.AclEvidenceUnavailable);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(FolderArchiveAclOutcome.Denied, FolderResultCode.FolderAclDenied)]
    [InlineData(FolderArchiveAclOutcome.Unavailable, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderArchiveAclOutcome.Malformed, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderArchiveAclOutcome.Stale, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderArchiveAclOutcome.TenantMismatch, FolderResultCode.TenantMismatch)]
    [InlineData(FolderArchiveAclOutcome.FolderMismatch, FolderResultCode.AclEvidenceForeignFolder)]
    [InlineData(FolderArchiveAclOutcome.UnsupportedAction, FolderResultCode.AclEvidenceUnsupportedAction)]
    public void KnownDeniedAclOutcomesShouldNotStampUnknownAclOutcomeTag(
        FolderArchiveAclOutcome aclOutcome,
        FolderResultCode expectedCode)
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = SeededRepository();
            FolderArchiveTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                new FolderArchiveAclEvidence(
                    aclOutcome,
                    "tenant-a",
                    "tenant-a",
                    "folder-a",
                    "principal-a",
                    FolderArchiveAclEvidence.ArchiveAction),
                FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void UnknownPolicyOutcomeShouldStampUnknownPolicyOutcomeTagAndFailClosedBeforeResourceObservation()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = SeededRepository();
            FolderArchiveTenantGate gate = new(repository);
            const FolderArchivePolicyOutcome unknownPolicyOutcome = (FolderArchivePolicyOutcome)999;

            FolderResult result = gate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
                new FolderArchivePolicyEvidence(unknownPolicyOutcome, "tenant-a", "tenant-a", "folder-a", "policy-v1"));

            result.Code.ShouldBe(FolderResultCode.PolicyEvidenceMalformed);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(FolderArchivePolicyOutcome.Denied, FolderResultCode.ArchivePolicyDenied)]
    [InlineData(FolderArchivePolicyOutcome.ScopeMismatch, FolderResultCode.PolicyEvidenceScopeMismatch)]
    [InlineData(FolderArchivePolicyOutcome.Unavailable, FolderResultCode.PolicyEvidenceUnavailable)]
    [InlineData(FolderArchivePolicyOutcome.Malformed, FolderResultCode.PolicyEvidenceMalformed)]
    [InlineData(FolderArchivePolicyOutcome.Stale, FolderResultCode.PolicyEvidenceStale)]
    public void KnownDeniedPolicyOutcomesShouldNotStampUnknownPolicyOutcomeTag(
        FolderArchivePolicyOutcome policyOutcome,
        FolderResultCode expectedCode)
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = SeededRepository();
            FolderArchiveTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
                new FolderArchivePolicyEvidence(policyOutcome, "tenant-a", "tenant-a", "folder-a", "policy-v1"));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderArchiveTenantGate.UnknownPolicyOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderArchiveTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void TaggedArmsShouldNotThrowWhenCurrentActivityIsNull()
    {
        Activity? previous = Activity.Current;
        try
        {
            Activity.Current = null;

            FolderArchiveTenantGate.Map(TenantAccessOutcome.Allowed).ShouldBe(FolderResultCode.MalformedEvidence);
            FolderArchiveTenantGate.Map((TenantAccessOutcome)999).ShouldBe(FolderResultCode.MalformedEvidence);

            RecordingFolderRepository aclRepository = SeededRepository();
            FolderArchiveTenantGate aclGate = new(aclRepository);
            FolderResult aclResult = aclGate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                new FolderArchiveAclEvidence(
                    (FolderArchiveAclOutcome)999,
                    "tenant-a",
                    "tenant-a",
                    "folder-a",
                    "principal-a",
                    FolderArchiveAclEvidence.ArchiveAction),
                FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

            aclResult.Code.ShouldBe(FolderResultCode.AclEvidenceUnavailable);
            aclResult.IsAccepted.ShouldBeFalse();
            aclResult.Events.ShouldBeEmpty();
            aclRepository.StreamNamesConstructed.ShouldBe(0);
            aclRepository.AppendsAttempted.ShouldBe(0);

            RecordingFolderRepository policyRepository = SeededRepository();
            FolderArchiveTenantGate policyGate = new(policyRepository);
            FolderResult policyResult = policyGate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
                new FolderArchivePolicyEvidence((FolderArchivePolicyOutcome)999, "tenant-a", "tenant-a", "folder-a", "policy-v1"));

            policyResult.Code.ShouldBe(FolderResultCode.PolicyEvidenceMalformed);
            policyResult.IsAccepted.ShouldBeFalse();
            policyResult.Events.ShouldBeEmpty();
            policyRepository.StreamNamesConstructed.ShouldBe(0);
            policyRepository.AppendsAttempted.ShouldBe(0);

            RecordingFolderRepository appendRepository = SeededRepository();
            appendRepository.SimulatedAppendOutcome = (FolderAppendOutcome)999;
            FolderArchiveTenantGate appendGate = new(appendRepository);
            FolderResult appendResult = appendGate.Handle(
                FolderCommandFactory.Archive(),
                Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
                FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
                FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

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

    [Fact]
    public void ClientControlledTenantMismatchShouldRejectBeforeStreamConstruction()
    {
        RecordingFolderRepository repository = new();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(payloadTenantId: "tenant-from-payload"),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
            FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(FolderResultCode.TenantMismatch);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
    }

    [Fact]
    public void AclDeniedShouldRejectBeforeStreamConstruction()
    {
        RecordingFolderRepository repository = new();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Denied("tenant-a", "tenant-a", "folder-a", "principal-a"),
            FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(FolderResultCode.FolderAclDenied);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
    }

    [Theory]
    [InlineData(FolderArchiveAclOutcome.Unavailable, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderArchiveAclOutcome.Malformed, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderArchiveAclOutcome.Stale, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderArchiveAclOutcome.TenantMismatch, FolderResultCode.TenantMismatch)]
    [InlineData(FolderArchiveAclOutcome.FolderMismatch, FolderResultCode.AclEvidenceForeignFolder)]
    [InlineData(FolderArchiveAclOutcome.UnsupportedAction, FolderResultCode.AclEvidenceUnsupportedAction)]
    public void RejectedAclEvidenceShouldPreventArchiveObservation(
        FolderArchiveAclOutcome outcome,
        FolderResultCode expectedCode)
    {
        RecordingFolderRepository repository = SeededRepository();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            new FolderArchiveAclEvidence(
                outcome,
                "tenant-a",
                "tenant-a",
                "folder-a",
                "principal-a",
                FolderArchiveAclEvidence.ArchiveAction),
            FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(expectedCode);
        result.Events.ShouldBeEmpty();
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
    public void AllowedAclEvidenceForDifferentPrincipalShouldFailClosedBeforeStreamConstruction()
    {
        RecordingFolderRepository repository = new();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-b"),
            FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(FolderResultCode.AclEvidenceUnavailable);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
    }

    [Fact]
    public void PolicyDeniedShouldLeaveLifecycleStateUnchangedWithoutAppend()
    {
        RecordingFolderRepository repository = SeededRepository();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
            FolderArchivePolicyEvidence.Denied("tenant-a", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(FolderResultCode.ArchivePolicyDenied);
        result.Events.ShouldBeEmpty();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Theory]
    [InlineData(FolderArchivePolicyOutcome.Stale, FolderResultCode.PolicyEvidenceStale)]
    [InlineData(FolderArchivePolicyOutcome.Unavailable, FolderResultCode.PolicyEvidenceUnavailable)]
    [InlineData(FolderArchivePolicyOutcome.Malformed, FolderResultCode.PolicyEvidenceMalformed)]
    [InlineData(FolderArchivePolicyOutcome.ScopeMismatch, FolderResultCode.PolicyEvidenceScopeMismatch)]
    public void RejectedPolicyEvidenceShouldRejectBeforeStreamConstruction(
        FolderArchivePolicyOutcome outcome,
        FolderResultCode expectedCode)
    {
        RecordingFolderRepository repository = SeededRepository();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
            new FolderArchivePolicyEvidence(outcome, "tenant-a", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(expectedCode);
        result.Events.ShouldBeEmpty();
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
    public void PolicyEvidenceForDifferentTenantShouldFailClosedWithoutAppend()
    {
        RecordingFolderRepository repository = SeededRepository();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
            FolderArchivePolicyEvidence.Allowed("tenant-b", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(FolderResultCode.PolicyEvidenceMalformed);
        result.Events.ShouldBeEmpty();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Theory]
    [InlineData("tenant_denied", FolderResultCode.TenantAccessDenied, 0, 0)]
    [InlineData("acl_denied", FolderResultCode.FolderAclDenied, 0, 0)]
    [InlineData("policy_denied", FolderResultCode.ArchivePolicyDenied, 0, 0)]
    [InlineData("policy_unavailable", FolderResultCode.PolicyEvidenceUnavailable, 0, 0)]
    public void PreObservationArchiveDenialsShouldNotDependOnFolderExistence(
        string scenario,
        FolderResultCode expectedCode,
        int expectedStreamNames,
        int expectedIdempotencyLookups)
    {
        ArchiveDiscoveryShape emptyShape = EvaluateDiscoveryShape(new RecordingFolderRepository(), scenario);
        ArchiveDiscoveryShape seededShape = EvaluateDiscoveryShape(SeededRepository(), scenario);

        emptyShape.ShouldBe(seededShape);
        emptyShape.Code.ShouldBe(expectedCode);
        emptyShape.StreamNamesConstructed.ShouldBe(expectedStreamNames);
        emptyShape.IdempotencyLookups.ShouldBe(expectedIdempotencyLookups);
        emptyShape.StreamsLoaded.ShouldBe(0);
        emptyShape.AppendsAttempted.ShouldBe(0);
        emptyShape.EventsAppended.ShouldBe(0);
        emptyShape.DiagnosticsQueried.ShouldBe(0);
        emptyShape.AuditResourcesQueried.ShouldBe(0);
        emptyShape.ProviderReadinessChecked.ShouldBe(0);
    }

    [Fact]
    public void SafeNotFoundArchiveShouldNotEmitSideEffectOrDiagnosticSignals()
    {
        RecordingFolderRepository repository = new();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
            FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(FolderResultCode.FolderNotFound);
        result.Events.ShouldBeEmpty();
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
        repository.DiagnosticsQueried.ShouldBe(0);
        repository.AuditResourcesQueried.ShouldBe(0);
        repository.ProviderReadinessChecked.ShouldBe(0);
    }

    [Fact]
    public void AlreadyArchivedArchiveShouldNotEmitSideEffectOrDiagnosticSignals()
    {
        RecordingFolderRepository repository = ArchivedRepository();
        FolderArchiveTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Archive(idempotencyKey: "idempotency-archive-b"),
            Evidence(TenantAccessOutcome.Allowed, "tenant-a"),
            FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a"),
            FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"));

        result.Code.ShouldBe(FolderResultCode.AlreadyArchived);
        result.Events.ShouldBeEmpty();
        repository.AppendsAttempted.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
        repository.DiagnosticsQueried.ShouldBe(0);
        repository.AuditResourcesQueried.ShouldBe(0);
        repository.ProviderReadinessChecked.ShouldBe(0);
    }

    private static RecordingFolderRepository SeededRepository()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderResult created = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        repository.Seed(streamName, created.Events);
        return repository;
    }

    private static RecordingFolderRepository ArchivedRepository()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderResult created = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        FolderState createdState = FolderState.Empty.Apply(created.Events, streamName);
        FolderResult archived = FolderAggregate.Handle(createdState, FolderCommandFactory.Archive());
        repository.Seed(streamName, [.. created.Events, .. archived.Events]);
        return repository;
    }

    private static ArchiveDiscoveryShape EvaluateDiscoveryShape(RecordingFolderRepository repository, string scenario)
    {
        if (scenario == "idempotency_unavailable")
        {
            repository.IdempotencyUnavailable = true;
        }

        TenantAccessAuthorizationResult tenantAccess = scenario == "tenant_denied"
            ? Evidence(TenantAccessOutcome.Denied, "tenant-a")
            : Evidence(TenantAccessOutcome.Allowed, "tenant-a");
        FolderArchiveAclEvidence aclEvidence = scenario == "acl_denied"
            ? FolderArchiveAclEvidence.Denied("tenant-a", "tenant-a", "folder-a", "principal-a")
            : FolderArchiveAclEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "principal-a");
        FolderArchivePolicyEvidence policyEvidence = scenario switch
        {
            "policy_denied" => FolderArchivePolicyEvidence.Denied("tenant-a", "tenant-a", "folder-a", "policy-v1"),
            "policy_unavailable" => new FolderArchivePolicyEvidence(
                FolderArchivePolicyOutcome.Unavailable,
                "tenant-a",
                "tenant-a",
                "folder-a",
                "policy-v1"),
            _ => FolderArchivePolicyEvidence.Allowed("tenant-a", "tenant-a", "folder-a", "policy-v1"),
        };

        FolderArchiveTenantGate gate = new(repository);
        FolderResult result = gate.Handle(FolderCommandFactory.Archive(), tenantAccess, aclEvidence, policyEvidence);
        return new ArchiveDiscoveryShape(
            result.Code,
            repository.StreamNamesConstructed,
            repository.IdempotencyLookups,
            repository.StreamsLoaded,
            repository.AppendsAttempted,
            repository.EventsAppended,
            repository.DiagnosticsQueried,
            repository.AuditResourcesQueried,
            repository.ProviderReadinessChecked);
    }

    private static (ActivitySource Source, ActivityListener Listener, Activity Activity) StartIsolatedActivity()
    {
        string sourceName = $"Hexalith.Folders.Tests.ArchiveGate.{Guid.NewGuid():N}";
        ActivitySource source = new(sourceName);
        ActivityListener listener = new()
        {
            ShouldListenTo = candidate => string.Equals(candidate.Name, sourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        try
        {
            Activity activity = source.StartActivity("archive-gate-test").ShouldNotBeNull();
            return (source, listener, activity);
        }
        catch
        {
            listener.Dispose();
            source.Dispose();
            throw;
        }
    }

    private static TenantAccessAuthorizationResult Evidence(
        TenantAccessOutcome outcome,
        string? tenantId = "tenant-a")
        => new(
            outcome,
            outcome == TenantAccessOutcome.Allowed ? "allowed" : "denied",
            tenantId,
            tenantId is null ? null : $"{tenantId}:7",
            new DateTimeOffset(2026, 5, 20, 8, 0, 0, TimeSpan.Zero),
            TimeSpan.FromMinutes(1),
            TenantProjectionFreshnessStatus.Fresh,
            "local-projection");

    private sealed record ArchiveDiscoveryShape(
        FolderResultCode Code,
        int StreamNamesConstructed,
        int IdempotencyLookups,
        int StreamsLoaded,
        int AppendsAttempted,
        int EventsAppended,
        int DiagnosticsQueried,
        int AuditResourcesQueried,
        int ProviderReadinessChecked);
}

using System.Diagnostics;

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

public sealed class FolderCreationTenantEvidenceGateTests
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
    public void RejectedTenantEvidenceShouldPreventAllSideEffects(
        TenantAccessOutcome outcome,
        FolderResultCode expectedCode)
    {
        RecordingFolderRepository repository = new();
        FolderCreateTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Create(),
            Evidence(outcome),
            FolderCreateAclEvidence.Allowed("tenant-a", "tenant-a", "principal-a"));

        result.Code.ShouldBe(expectedCode);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
        repository.DiagnosticsQueried.ShouldBe(0);
        repository.AuditResourcesQueried.ShouldBe(0);
        repository.ProviderReadinessChecked.ShouldBe(0);
        repository.RepositoriesCreated.ShouldBe(0);
    }

    [Fact]
    public void AllowedTenantEvidenceShouldUseAuthoritativeTenantInsteadOfPayloadTenant()
    {
        RecordingFolderRepository repository = new();
        FolderCreateTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Create(managedTenantId: "payload-tenant", organizationId: "tenant-a", payloadTenantId: "tenant-a"),
            Evidence(TenantAccessOutcome.Allowed, tenantId: "tenant-a"),
            FolderCreateAclEvidence.Allowed("tenant-a", "tenant-a", "principal-a"));

        result.Code.ShouldBe(FolderResultCode.Created);
        repository.LastStreamName.ShouldBe("tenant-a:folders:folder-a");
    }

    [Fact]
    public void PayloadTenantMismatchShouldRejectBeforeStreamConstruction()
    {
        RecordingFolderRepository repository = new();
        FolderCreateTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Create(payloadTenantId: "tenant-from-payload"),
            Evidence(TenantAccessOutcome.Allowed, tenantId: "tenant-a"),
            FolderCreateAclEvidence.Allowed("tenant-a", "tenant-a", "principal-a"));

        result.Code.ShouldBe(FolderResultCode.TenantMismatch);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public void InvalidMetadataShouldRejectBeforeDurableKeyOrStreamConstruction()
    {
        RecordingFolderRepository repository = new();
        FolderCreateTenantGate gate = new(repository);

        FolderResult result = gate.Handle(
            FolderCommandFactory.Create(displayName: "github_pat_credential_material"),
            Evidence(TenantAccessOutcome.Allowed),
            FolderCreateAclEvidence.Allowed("tenant-a", "tenant-a", "principal-a"));

        result.Code.ShouldBe(FolderResultCode.InvalidFolderMetadata);
        repository.LastDurableKey.ShouldBeNull();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public void MapAllowedOutcomeShouldStampInvariantViolationTagAndFailClosed()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            FolderResultCode result = FolderCreateTenantGate.Map(TenantAccessOutcome.Allowed);

            result.ShouldBe(FolderResultCode.MalformedEvidence);
            activity.GetTagItem(FolderCreateTenantGate.AllowedInvariantViolationTag).ShouldBe(true);
            activity.GetTagItem(FolderCreateTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void UnknownTenantAccessOutcomeShouldStampUnknownOutcomeTagAndFailClosedBeforeSideEffects()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = new();
            FolderCreateTenantGate gate = new(repository);
            const TenantAccessOutcome unknownOutcome = (TenantAccessOutcome)999;

            FolderResult result = gate.Handle(
                FolderCommandFactory.Create(),
                Evidence(unknownOutcome),
                FolderCreateAclEvidence.Allowed("tenant-a", "tenant-a", "principal-a"));

            result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderCreateTenantGate.UnknownOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderCreateTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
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
            FolderCreateTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.Create(),
                Evidence(outcome),
                FolderCreateAclEvidence.Allowed("tenant-a", "tenant-a", "principal-a"));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderCreateTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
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
            RecordingFolderRepository repository = new() { SimulatedAppendOutcome = unknownAppendOutcome };
            FolderCreateTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.Create(),
                Evidence(TenantAccessOutcome.Allowed),
                FolderCreateAclEvidence.Allowed("tenant-a", "tenant-a", "principal-a"));

            result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            repository.AppendsAttempted.ShouldBe(1);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderCreateTenantGate.UnknownAppendOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderCreateTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownOutcomeTag).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(FolderAppendOutcome.Appended, FolderResultCode.Created)]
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
            CreateFolder command = FolderCommandFactory.Create();
            FolderResult appendedResult = FolderAggregate.Handle(FolderState.Empty, command);

            FolderResult result = FolderCreateTenantGate.MapAppendOutcome(appendOutcome, command, appendedResult);

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderCreateTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void MapAppendOutcomeShouldGuardNullArguments()
    {
        CreateFolder command = FolderCommandFactory.Create();
        FolderResult appendedResult = FolderAggregate.Handle(FolderState.Empty, command);

        ArgumentNullException commandException = Should.Throw<ArgumentNullException>(() =>
            FolderCreateTenantGate.MapAppendOutcome(FolderAppendOutcome.Appended, null!, appendedResult));
        commandException.ParamName.ShouldBe("authoritativeCommand");

        ArgumentNullException resultException = Should.Throw<ArgumentNullException>(() =>
            FolderCreateTenantGate.MapAppendOutcome(FolderAppendOutcome.Appended, command, null!));
        resultException.ParamName.ShouldBe("appendedResult");
    }

    [Fact]
    public void UnknownAclOutcomeShouldStampUnknownAclOutcomeTagAndFailClosedBeforeSideEffects()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = new();
            FolderCreateTenantGate gate = new(repository);
            const FolderCreateAclOutcome unknownAclOutcome = (FolderCreateAclOutcome)999;

            FolderResult result = gate.Handle(
                FolderCommandFactory.Create(),
                Evidence(TenantAccessOutcome.Allowed),
                new FolderCreateAclEvidence(unknownAclOutcome, "tenant-a", "tenant-a", "principal-a", "create_folder"));

            result.Code.ShouldBe(FolderResultCode.AclEvidenceUnavailable);
            result.IsAccepted.ShouldBeFalse();
            result.Events.ShouldBeEmpty();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            activity.GetTagItem(FolderCreateTenantGate.UnknownAclOutcomeTag).ShouldBe("999");
            activity.GetTagItem(FolderCreateTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(FolderCreateAclOutcome.Denied, FolderResultCode.FolderAclDenied)]
    [InlineData(FolderCreateAclOutcome.Unavailable, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderCreateAclOutcome.Malformed, FolderResultCode.AclEvidenceUnavailable)]
    [InlineData(FolderCreateAclOutcome.Stale, FolderResultCode.AclEvidenceUnavailable)]
    public void KnownDeniedAclOutcomesShouldNotStampUnknownAclOutcomeTag(
        FolderCreateAclOutcome aclOutcome,
        FolderResultCode expectedCode)
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            RecordingFolderRepository repository = new();
            FolderCreateTenantGate gate = new(repository);

            FolderResult result = gate.Handle(
                FolderCommandFactory.Create(),
                Evidence(TenantAccessOutcome.Allowed),
                new FolderCreateAclEvidence(aclOutcome, "tenant-a", "tenant-a", "principal-a", "create_folder"));

            result.Code.ShouldBe(expectedCode);
            activity.GetTagItem(FolderCreateTenantGate.UnknownAclOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.AllowedInvariantViolationTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownOutcomeTag).ShouldBeNull();
            activity.GetTagItem(FolderCreateTenantGate.UnknownAppendOutcomeTag).ShouldBeNull();
        }
    }

    [Fact]
    public void TaggedArmsShouldNotThrowWhenCurrentActivityIsNull()
    {
        Activity? previous = Activity.Current;
        try
        {
            Activity.Current = null;

            FolderCreateTenantGate.Map(TenantAccessOutcome.Allowed).ShouldBe(FolderResultCode.MalformedEvidence);
            FolderCreateTenantGate.Map((TenantAccessOutcome)999).ShouldBe(FolderResultCode.MalformedEvidence);

            RecordingFolderRepository aclRepository = new();
            FolderCreateTenantGate aclGate = new(aclRepository);
            FolderResult aclResult = aclGate.Handle(
                FolderCommandFactory.Create(),
                Evidence(TenantAccessOutcome.Allowed),
                new FolderCreateAclEvidence((FolderCreateAclOutcome)999, "tenant-a", "tenant-a", "principal-a", "create_folder"));

            aclResult.Code.ShouldBe(FolderResultCode.AclEvidenceUnavailable);
            aclResult.IsAccepted.ShouldBeFalse();
            aclResult.Events.ShouldBeEmpty();
            aclRepository.StreamNamesConstructed.ShouldBe(0);
            aclRepository.AppendsAttempted.ShouldBe(0);

            RecordingFolderRepository repository = new() { SimulatedAppendOutcome = (FolderAppendOutcome)999 };
            FolderCreateTenantGate gate = new(repository);

            FolderResult appendResult = gate.Handle(
                FolderCommandFactory.Create(),
                Evidence(TenantAccessOutcome.Allowed),
                FolderCreateAclEvidence.Allowed("tenant-a", "tenant-a", "principal-a"));

            appendResult.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            appendResult.IsAccepted.ShouldBeFalse();
            appendResult.Events.ShouldBeEmpty();
            repository.AppendsAttempted.ShouldBe(1);
            repository.EventsAppended.ShouldBe(0);
        }
        finally
        {
            Activity.Current = previous;
        }
    }

    private static (ActivitySource Source, ActivityListener Listener, Activity Activity) StartIsolatedActivity()
    {
        string sourceName = $"Hexalith.Folders.Tests.CreateGate.{Guid.NewGuid():N}";
        ActivitySource source = new(sourceName);
        ActivityListener listener = new()
        {
            ShouldListenTo = candidate => string.Equals(candidate.Name, sourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        try
        {
            Activity activity = source.StartActivity("create-gate-test").ShouldNotBeNull();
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

using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.GitHub;
using Hexalith.Folders.Queries.ProviderReadiness;
using Hexalith.Folders.Testing.Providers;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

public sealed class FolderRepositoryBindingGateTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 26, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MissingAuthenticationShouldDenyBeforeFolderReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = new();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(authoritativeTenantId: null),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.MissingAuthoritativeTenant);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task PayloadTenantMismatchShouldDenyBeforeFolderReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(payloadTenantId: "tenant-b"),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.TenantAccessDenied);
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task EquivalentReplayShouldReturnBeforeReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = RequestedRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessFailed());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.Failing(ProviderFailureCategory.ProviderUnavailable));
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.IdempotentReplay);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task BindingInProgressWithDifferentKeyShouldRejectBeforeReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = RequestedRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(idempotencyKey: "idempotency-bind-b"),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.StateTransitionInvalid);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task ArchivedFolderShouldRejectBeforeIdempotencyReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = ArchivedRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(idempotencyKey: "idempotency-bind-b"),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.StateTransitionInvalid);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task BoundRepositoryWithDifferentKeyShouldRejectBeforeIdempotencyReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = BoundRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(idempotencyKey: "idempotency-bind-b"),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.StateTransitionInvalid);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task FailedReadinessShouldRejectBeforeBindingReaderProviderOrAppend()
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessFailed());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.ProviderReadinessFailed);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(1);
        readiness.LastRequest.ShouldNotBeNull().RequestedCapability.ShouldBe(ProviderReadinessRequestedCapability.ExistingRepositoryBinding);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData(nameof(ProviderReadinessResultCode.ProjectionStale), nameof(ProviderFailureCategory.ProviderReadinessFailed), "failed", nameof(FolderResultCode.StaleProjection))]
    [InlineData(nameof(ProviderReadinessResultCode.ProjectionUnavailable), nameof(ProviderFailureCategory.ProviderReadinessFailed), "failed", nameof(FolderResultCode.UnavailableProjection))]
    [InlineData(nameof(ProviderReadinessResultCode.ReadModelUnavailable), nameof(ProviderFailureCategory.ProviderReadinessFailed), "failed", nameof(FolderResultCode.UnavailableProjection))]
    [InlineData(nameof(ProviderReadinessResultCode.AuthenticationRequired), nameof(ProviderFailureCategory.ProviderAuthenticationRequired), "failed", nameof(FolderResultCode.TenantAccessDenied))]
    [InlineData(nameof(ProviderReadinessResultCode.AuthorizationDenied), nameof(ProviderFailureCategory.ProviderPermissionInsufficient), "failed", nameof(FolderResultCode.TenantAccessDenied))]
    [InlineData(nameof(ProviderReadinessResultCode.Allowed), nameof(ProviderFailureCategory.UnsupportedProviderCapability), "failed", nameof(FolderResultCode.UnsupportedProviderCapability))]
    [InlineData(nameof(ProviderReadinessResultCode.Allowed), nameof(ProviderFailureCategory.UnknownProviderOutcome), "failed", nameof(FolderResultCode.UnknownProviderOutcome))]
    [InlineData(nameof(ProviderReadinessResultCode.Allowed), nameof(ProviderFailureCategory.ReconciliationRequired), "failed", nameof(FolderResultCode.ReconciliationRequired))]
    [InlineData(nameof(ProviderReadinessResultCode.Allowed), nameof(ProviderFailureCategory.ProviderUnavailable), "degraded", nameof(FolderResultCode.ProviderUnavailable))]
    [InlineData(nameof(ProviderReadinessResultCode.Allowed), nameof(ProviderFailureCategory.ProviderRateLimited), "degraded", nameof(FolderResultCode.ProviderRateLimited))]
    [InlineData(nameof(ProviderReadinessResultCode.Allowed), nameof(ProviderFailureCategory.ProviderTransientFailure), "degraded", nameof(FolderResultCode.ProviderUnavailable))]
    [InlineData(nameof(ProviderReadinessResultCode.Allowed), nameof(ProviderFailureCategory.ProviderPermissionInsufficient), "failed", nameof(FolderResultCode.ProviderPermissionInsufficient))]
    [InlineData(nameof(ProviderReadinessResultCode.Allowed), nameof(ProviderFailureCategory.ProviderConflict), "failed", nameof(FolderResultCode.RepositoryConflict))]
    public async Task ReadinessFailuresShouldMapToCanonicalFolderResultBeforeBindingReaderProviderOrAppend(
        string readinessCodeName,
        string failureCategoryName,
        string status,
        string expectedResultName)
    {
        RecordingFolderRepository repository = SeededRepository();
        ProviderReadinessResultCode readinessCode = Enum.Parse<ProviderReadinessResultCode>(readinessCodeName);
        ProviderFailureCategory failureCategory = Enum.Parse<ProviderFailureCategory>(failureCategoryName);
        FolderResultCode expectedResult = Enum.Parse<FolderResultCode>(expectedResultName);
        RecordingRepositoryBindingReadinessValidator readiness = new(
            Readiness(readinessCode, status, failureCategory));
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(expectedResult);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(1);
        readiness.LastRequest.ShouldNotBeNull().RequestedCapability.ShouldBe(ProviderReadinessRequestedCapability.ExistingRepositoryBinding);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task DurableEquivalentReplayShouldReturnBeforeReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = SeededRepository();
        repository.RecordIdempotency("tenant-a", "folder-a", "idempotency-bind-a", BindingFingerprint());
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessFailed());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.Failing(ProviderFailureCategory.ProviderUnavailable));
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.ProviderReadinessFailed);
        repository.StreamNamesConstructed.ShouldBe(1);
        repository.StreamsLoaded.ShouldBe(1);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(1);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task DurableIdempotencyConflictShouldReturnBeforeReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = SeededRepository();
        repository.RecordIdempotency("tenant-a", "folder-a", "idempotency-bind-a", "different-fingerprint");
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.IdempotencyConflict);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(1);
        readiness.Calls.ShouldBe(1);
        bindingReader.Calls.ShouldBe(1);
        resolver.Calls.ShouldBe(1);
        resolver.ProviderCalls.ShouldBe(1);
    }

    [Theory]
    [InlineData(nameof(ProviderFailureCategory.ProviderConflict), nameof(FolderResultCode.RepositoryConflict))]
    [InlineData(nameof(ProviderFailureCategory.ProviderRateLimited), nameof(FolderResultCode.ProviderRateLimited))]
    [InlineData(nameof(ProviderFailureCategory.UnknownProviderOutcome), nameof(FolderResultCode.UnknownProviderOutcome))]
    [InlineData(nameof(ProviderFailureCategory.ReconciliationRequired), nameof(FolderResultCode.ReconciliationRequired))]
    public async Task ProviderBindingFailuresShouldMapToCanonicalResultAndAppendMetadataOnlyOutcome(
        string failureCategoryName,
        string expectedResultName)
    {
        ProviderFailureCategory failureCategory = Enum.Parse<ProviderFailureCategory>(failureCategoryName);
        FolderResultCode expectedResult = Enum.Parse<FolderResultCode>(expectedResultName);
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.Failing(failureCategory));
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(expectedResult);
        repository.AppendsAttempted.ShouldBe(1);
        repository.LastAppendedEvents.Count.ShouldBe(2);
        result.Events.ShouldBe(repository.LastAppendedEvents);
        repository.LastAppendedEvents[0].ShouldBeOfType<ExistingRepositoryBindingRequested>();
        if (failureCategory is ProviderFailureCategory.UnknownProviderOutcome or ProviderFailureCategory.ReconciliationRequired)
        {
            result.Events.OfType<ProviderOutcomeUnknown>().ShouldHaveSingleItem()
                .ShouldBe(repository.LastAppendedEvents[1]);
            repository.LastAppendedEvents[1].ShouldBeOfType<ProviderOutcomeUnknown>();
        }
        else
        {
            repository.LastAppendedEvents[1].ShouldBeOfType<RepositoryBindingFailed>();
        }

        readiness.Calls.ShouldBe(1);
        bindingReader.Calls.ShouldBe(1);
        resolver.Calls.ShouldBe(1);
        resolver.ProviderCalls.ShouldBe(1);
    }

    [Fact]
    public async Task ReadyRequestShouldValidateProviderThenAppendRequestedAndBoundEvents()
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.Accepted);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(1);
        repository.LastAppendedEvents[0].ShouldBeOfType<ExistingRepositoryBindingRequested>();
        repository.LastAppendedEvents[1].ShouldBeOfType<RepositoryBound>();
        readiness.Calls.ShouldBe(1);
        bindingReader.Calls.ShouldBe(1);
        resolver.Calls.ShouldBe(1);
        resolver.ProviderCalls.ShouldBe(1);

        // The admission this service forwards is load-bearing: the GitHub provider short-circuits
        // on it before any target, credential, or client access.
        ProviderRepositoryBindingRequest forwarded = resolver.LastBindingRequest.ShouldNotBeNull();
        forwarded.IdempotencyAdmission.Disposition.ShouldBe(ProviderIdempotencyDisposition.Execute);
        forwarded.IdempotencyAdmission.IntentFingerprint.ShouldBe(BindingFingerprint());
    }

    [Fact]
    public async Task NullIdempotencyAdmissionShouldFailClosedBeforeRepositoryReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request() with { IdempotencyAdmission = null },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
        result.Events.ShouldBeEmpty();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.IdempotencyLookups.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData(ProviderIdempotencyDisposition.Execute, "")]
    [InlineData(ProviderIdempotencyDisposition.Execute, "   ")]
    [InlineData(ProviderIdempotencyDisposition.Execute, "mismatched-fingerprint")]
    [InlineData(ProviderIdempotencyDisposition.Expired, "mismatched-fingerprint")]
    [InlineData(ProviderIdempotencyDisposition.Conflict, "mismatched-fingerprint")]
    [InlineData(ProviderIdempotencyDisposition.EquivalentReplay, "mismatched-fingerprint")]
    public async Task MismatchedOrBlankAdmissionIntentFingerprintShouldFailClosedBeforeRepositoryReadinessBindingOrProviderObservation(
        ProviderIdempotencyDisposition disposition,
        string intentFingerprint)
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        ProviderIdempotencyAdmission admission = disposition == ProviderIdempotencyDisposition.EquivalentReplay
            ? new ProviderIdempotencyAdmission(
                disposition,
                intentFingerprint,
                PriorSafeOutcomeFingerprint: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                PriorOperationReference: "01JBQ8Z4R7WYVX2K5N9M3T6P0A",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "101")
            : new ProviderIdempotencyAdmission(disposition, intentFingerprint);

        FolderResult result = await service.BindAsync(
            Request() with { IdempotencyAdmission = admission },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
        result.Events.ShouldBeEmpty();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task FreshOrMalformedAdmissionShouldFailClosedBeforeRepositoryReadinessBindingOrProviderObservation()
    {
        string fingerprint = BindingFingerprint();
        ProviderIdempotencyAdmission[] malformedAdmissions =
        [
            new(ProviderIdempotencyDisposition.Fresh, fingerprint),
            new((ProviderIdempotencyDisposition)999, fingerprint),
            new(
                ProviderIdempotencyDisposition.Execute,
                fingerprint,
                PriorOperationReference: "01JBQ8Z4R7WYVX2K5N9M3T6P0A"),
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorOutcomeDisposition: null),
        ];

        foreach (ProviderIdempotencyAdmission admission in malformedAdmissions)
        {
            RecordingFolderRepository repository = SeededRepository();
            RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
            RecordingProviderBindingReader bindingReader = new(Binding());
            RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
            RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

            FolderResult result = await service.BindAsync(
                Request() with { IdempotencyAdmission = admission },
                TestContext.Current.CancellationToken);

            result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            result.Events.ShouldBeEmpty();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            readiness.Calls.ShouldBe(0);
            bindingReader.Calls.ShouldBe(0);
            resolver.Calls.ShouldBe(0);
            resolver.ProviderCalls.ShouldBe(0);
        }
    }

    [Fact]
    public async Task MalformedEquivalentReplayAdmissionShouldFailClosedBeforeRepositoryReadinessBindingOrProviderObservation()
    {
        const string validOutcomeFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string validOperationRef = "01JBQ8Z4R7WYVX2K5N9M3T6P0A";
        const string validReconciliationRef = "01JBQ8Z4R7WYVX2K5N9M3T6P0B";
        string fingerprint = BindingFingerprint();

        ProviderIdempotencyAdmission[] malformedReplayAdmissions =
        [
            // Missing PriorOperationReference
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorOperationReference: null,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "101"),
            // Invalid PriorOperationReference
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorOperationReference: "https://provider.invalid/secret",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "101"),
            // Success missing PriorSafeOutcomeFingerprint
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: null,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "101"),
            // Success missing or non-numeric PriorCanonicalRepositoryId
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "owner/repo"),
            // Success carrying stray failure/reconciliation fields
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorReconciliationReference: validReconciliationRef,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "101"),
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorFailureCategory: ProviderFailureCategory.ProviderConflict,
                PriorCanonicalRepositoryId: "101"),
            // Unknown missing PriorReconciliationReference
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorReconciliationReference: null,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown),
            // Unknown carrying PriorCanonicalRepositoryId
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorReconciliationReference: validReconciliationRef,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown,
                PriorCanonicalRepositoryId: "101"),
            // KnownFailure with PriorFailureCategory == None
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.KnownFailure,
                PriorFailureCategory: ProviderFailureCategory.None,
                PriorReasonCode: "github_repository_conflict"),
            // KnownFailure missing PriorReasonCode
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.KnownFailure,
                PriorFailureCategory: ProviderFailureCategory.ProviderConflict,
                PriorReasonCode: null),
            // KnownFailure carrying PriorReconciliationReference
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorReconciliationReference: validReconciliationRef,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.KnownFailure,
                PriorFailureCategory: ProviderFailureCategory.ProviderConflict,
                PriorReasonCode: "github_repository_conflict"),
            // KnownFailure with out-of-range PriorRetryAfter
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                fingerprint,
                PriorSafeOutcomeFingerprint: validOutcomeFingerprint,
                PriorOperationReference: validOperationRef,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.KnownFailure,
                PriorFailureCategory: ProviderFailureCategory.ProviderRateLimited,
                PriorReasonCode: "provider_rate_limited",
                PriorRetryable: true,
                PriorRetryAfter: TimeSpan.FromSeconds(-1)),
        ];

        foreach (ProviderIdempotencyAdmission admission in malformedReplayAdmissions)
        {
            RecordingFolderRepository repository = SeededRepository();
            RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
            RecordingProviderBindingReader bindingReader = new(Binding());
            RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
            RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

            FolderResult result = await service.BindAsync(
                Request() with { IdempotencyAdmission = admission },
                TestContext.Current.CancellationToken);

            result.Code.ShouldBe(FolderResultCode.MalformedEvidence);
            result.Events.ShouldBeEmpty();
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            readiness.Calls.ShouldBe(0);
            bindingReader.Calls.ShouldBe(0);
            resolver.Calls.ShouldBe(0);
            resolver.ProviderCalls.ShouldBe(0);
        }
    }

    [Fact]
    public async Task ExpiredIdempotencyAdmissionShouldRejectWithIdempotencyKeyExpiredBeforeRepositoryReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Expired,
                    BindingFingerprint()),
            },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.IdempotencyKeyExpired);
        result.Events.ShouldBeEmpty();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task ConflictIdempotencyAdmissionShouldRejectWithIdempotencyConflictBeforeRepositoryReadinessBindingOrProviderObservation()
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Conflict,
                    BindingFingerprint()),
            },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.IdempotencyConflict);
        result.Events.ShouldBeEmpty();
        repository.StreamNamesConstructed.ShouldBe(0);
        repository.StreamsLoaded.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
        readiness.Calls.ShouldBe(0);
        bindingReader.Calls.ShouldBe(0);
        resolver.Calls.ShouldBe(0);
        resolver.ProviderCalls.ShouldBe(0);
    }

    [Fact]
    public async Task EquivalentReplayAdmissionShouldPropagateToGitHubProviderAndAppendRepositoryBindingReplayedWithoutExternalCalls()
    {
        const string priorOutcomeFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string priorOperationRef = "01JBQ8Z4R7WYVX2K5N9M3T6P0A";
        ProviderIdempotencyAdmission replayAdmission = new(
            ProviderIdempotencyDisposition.EquivalentReplay,
            BindingFingerprint(),
            PriorSafeOutcomeFingerprint: priorOutcomeFingerprint,
            PriorOperationReference: priorOperationRef,
            PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
            PriorCanonicalRepositoryId: "101");

        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        CountingNoCallTargetResolver targetResolver = new();
        CountingNoCallGitHubCredentialResolver credentialResolver = new();
        CountingNoCallGitHubApiClientFactory apiClientFactory = new();
        GitHubProvider gitHubProvider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(Now));
        RecordingProviderCapabilityResolver resolver = new(gitHubProvider);
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request() with { IdempotencyAdmission = replayAdmission },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.Accepted);
        repository.AppendsAttempted.ShouldBe(1);
        repository.LastAppendedEvents[0].ShouldBeOfType<ExistingRepositoryBindingRequested>();
        RepositoryBindingReplayed replayed = repository.LastAppendedEvents[1].ShouldBeOfType<RepositoryBindingReplayed>();
        replayed.PriorSafeOutcomeFingerprint.ShouldBe(priorOutcomeFingerprint);
        replayed.PriorOperationReference.ShouldBe(priorOperationRef);
        replayed.SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();
        resolver.ProviderCalls.ShouldBe(1);
        resolver.LastBindingRequest.ShouldNotBeNull().IdempotencyAdmission.ShouldBe(replayAdmission);
        targetResolver.Calls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task EquivalentExistingProviderOutcomeShouldAppendRepositoryBindingReplayedWithBoundedPriorEvidence()
    {
        const string priorOutcomeFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string priorOperationRef = "01JBQ8Z4R7WYVX2K5N9M3T6P0A";
        const string safeTargetFingerprint = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(new EquivalentExistingBindingGitProvider(
            safeTargetFingerprint,
            priorOutcomeFingerprint,
            priorOperationRef));
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.Accepted);
        repository.AppendsAttempted.ShouldBe(1);
        repository.LastAppendedEvents[0].ShouldBeOfType<ExistingRepositoryBindingRequested>();
        RepositoryBindingReplayed replayed = repository.LastAppendedEvents[1].ShouldBeOfType<RepositoryBindingReplayed>();
        replayed.RepositoryBindingId.ShouldBe(repository.Load(FolderStreamName.Create("tenant-a", "folder-a")).RepositoryBindingId);
        replayed.ProviderBindingRef.ShouldBe("provider-binding-a");
        replayed.PriorSafeOutcomeFingerprint.ShouldBe(priorOutcomeFingerprint);
        replayed.PriorOperationReference.ShouldBe(priorOperationRef);
        replayed.SafeTargetFingerprint.ShouldBe(safeTargetFingerprint);

        FolderState folded = repository.Load(FolderStreamName.Create("tenant-a", "folder-a"));
        folded.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.Bound);
        folded.WorkspaceLifecycleState.ShouldBe(FolderWorkspaceLifecycleState.Preparing);
        folded.WorkspaceLifecycleEvent.ShouldBe(FolderWorkspaceLifecycleEvent.RepositoryBound);
    }

    [Fact]
    public async Task EquivalentExistingProviderOutcomeShouldSanitizeUnsafePriorEvidenceBeforePersisting()
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(new EquivalentExistingBindingGitProvider(
            safeTargetFingerprint: "https://provider.invalid/org/repo?token=secret",
            priorSafeOutcomeFingerprint: "not-a-sha256-digest",
            priorOperationReference: "ghp_123456789012345678901234567890123456"));
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.Accepted);
        RepositoryBindingReplayed replayed = repository.LastAppendedEvents[1].ShouldBeOfType<RepositoryBindingReplayed>();
        replayed.PriorSafeOutcomeFingerprint.ShouldBeNull();
        replayed.PriorOperationReference.ShouldBeNull();
        replayed.SafeTargetFingerprint.ShouldBeNull();
    }

    [Theory]
    [InlineData("op-credential-123")]
    [InlineData("op-CREDENTIAL-123")]
    [InlineData("op-bearer-123")]
    [InlineData("op-Bearer-123")]
    [InlineData("op-apikey-123")]
    [InlineData("op-ApiKey-123")]
    public void RepositoryBindingReplayedShouldRejectCredentialBearerAndApiKeyMarkersInPriorEvidence(string sensitiveValue)
    {
        RepositoryBindingReplayed.SanitizePriorOperationReference(sensitiveValue).ShouldBeNull();
        RepositoryBindingReplayed.SanitizeSafeTargetFingerprint(sensitiveValue).ShouldBeNull();

        RepositoryBindingReplayed sanitized = RepositoryBindingReplayed.Create(
            "tenant-a",
            "tenant-a",
            "folder-a",
            "binding-a",
            "provider-binding-a",
            priorSafeOutcomeFingerprint: null,
            priorOperationReference: sensitiveValue,
            safeTargetFingerprint: sensitiveValue,
            "correlation-a",
            "task-a",
            "idempotency-a",
            "fingerprint-a",
            Now);
        sanitized.PriorOperationReference.ShouldBeNull();
        sanitized.SafeTargetFingerprint.ShouldBeNull();
        RepositoryBindingReplayed.HasValidPriorEvidence(sanitized).ShouldBeTrue();

        RepositoryBindingReplayed rawWithOperationRef = new(
            "tenant-a",
            "tenant-a",
            "folder-a",
            "binding-a",
            "provider-binding-a",
            PriorSafeOutcomeFingerprint: null,
            PriorOperationReference: sensitiveValue,
            SafeTargetFingerprint: null,
            "correlation-a",
            "task-a",
            "idempotency-a",
            "fingerprint-a",
            Now);
        RepositoryBindingReplayed.HasValidPriorEvidence(rawWithOperationRef).ShouldBeFalse();

        RepositoryBindingReplayed rawWithTargetFingerprint = rawWithOperationRef with
        {
            PriorOperationReference = null,
            SafeTargetFingerprint = sensitiveValue,
        };
        RepositoryBindingReplayed.HasValidPriorEvidence(rawWithTargetFingerprint).ShouldBeFalse();
    }

    [Fact]
    public async Task ForgejoBindingWithoutVersionMetadataForwardsUnknownEvidenceInsteadOfGuessingSupportedVersion()
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding() with { ProviderKind = "forgejo" });
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.ForgejoLike());
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.Accepted);
        ProviderRepositoryBindingRequest forwarded = resolver.LastBindingRequest.ShouldNotBeNull();
        forwarded.ProviderFamily.ShouldBe("forgejo");
        forwarded.TargetEvidence.ProductVersion.ShouldBe("forgejo_product_version_evidence_missing");
        forwarded.TargetEvidence.Metadata["authorized_base_url"].ShouldBe("forgejo_authorized_base_url_evidence_missing");
        forwarded.TargetEvidence.Metadata["operation_scope"].ShouldBe("existing_repository_binding");
        forwarded.TargetEvidence.ProductVersion.ShouldNotBe("15.0.7");
    }

    [Fact]
    public async Task ForgejoBindingForwardsOneSharedAliasUnchanged()
    {
        ProviderRepositoryBindingRequest forwarded = await BindForgejoAsync(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["provider_product_version"] = "16.0.3",
                ["authorized_base_url"] = "https://forgejo.example.test/",
            },
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["snapshot_version"] = "16.0.3",
                ["authorized_base_url"] = "https://forgejo.example.test/",
            });

        forwarded.TargetEvidence.ProductVersion.ShouldBe("16.0.3");
        forwarded.TargetEvidence.Metadata["authorized_base_url"].ShouldBe("https://forgejo.example.test/");
    }

    [Fact]
    public async Task ForgejoBindingForwardsDistinctAliasesAsConflicting()
    {
        ProviderRepositoryBindingRequest forwarded = await BindForgejoAsync(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["product_version"] = "16.0.3",
                ["authorized_base_url"] = "https://forgejo.example.test/",
            },
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["forgejo_snapshot_version"] = "15.0.7",
                ["authorized_base_url"] = "https://other.example.test/",
            });

        forwarded.TargetEvidence.ProductVersion.ShouldBe("forgejo_product_version_evidence_conflicting");
        forwarded.TargetEvidence.Metadata["authorized_base_url"].ShouldBe("forgejo_authorized_base_url_evidence_conflicting");
    }

    [Fact]
    public async Task ForgejoBindingForwardsUnsafeAliasesAsMalformed()
    {
        ProviderRepositoryBindingRequest forwarded = await BindForgejoAsync(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["provider_product_version"] = "16.0.3-token",
                ["authorized_base_url"] = "http://forgejo.example.test/",
            },
            new Dictionary<string, string>(StringComparer.Ordinal));

        forwarded.TargetEvidence.ProductVersion.ShouldBe("forgejo_product_version_evidence_malformed");
        forwarded.TargetEvidence.Metadata["authorized_base_url"].ShouldBe("forgejo_authorized_base_url_evidence_malformed");
    }

    [Theory]
    [InlineData(ProviderFailureCategory.ProviderConflict, "idempotency_conflict", FolderResultCode.IdempotencyConflict)]
    [InlineData(ProviderFailureCategory.ProviderConflict, "idempotency_key_expired", FolderResultCode.IdempotencyKeyExpired)]
    [InlineData(ProviderFailureCategory.ProviderConflict, "repository_conflict", FolderResultCode.RepositoryConflict)]
    [InlineData(ProviderFailureCategory.ProviderValidationFailed, "provider_validation_failed", FolderResultCode.ValidationFailed)]
    public async Task ProviderFailuresMapToSpecificBindingResults(
        ProviderFailureCategory category,
        string reasonCode,
        FolderResultCode expectedResult)
    {
        RecordingFolderRepository repository = SeededRepository();
        RecordingRepositoryBindingReadinessValidator readiness = new(ReadinessReady());
        RecordingProviderBindingReader bindingReader = new(Binding());
        RecordingProviderCapabilityResolver resolver = new(new FailingBindingGitProvider(category, reasonCode));
        RepositoryBindingService service = Service(repository, readiness, bindingReader, resolver);

        FolderResult result = await service.BindAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(expectedResult);
        resolver.ProviderCalls.ShouldBe(1);
    }

    [Fact]
    public async Task BindAsyncWithConfiguredTargetResolverReusesVerifiedBindingAndPreservesAllThreeAuthorizationChecks()
    {
        OrganizationProviderBinding configuredBinding = TargetConfiguredBinding();
        RecordingProviderBindingReader bindingReader = new(configuredBinding);
        ConfiguredProviderRepositoryTargetResolver targetResolver = new(bindingReader);
        RecordingFolderPermissionEvidenceProvider permissionProvider = new();
        TargetResolvingBindingGitProvider gitProvider = new(targetResolver, resolveCount: 1);
        RecordingFolderRepository repository = SeededRepository();
        RepositoryBindingService service = new(
            AuthorizationService(permissionProvider),
            new RecordingRepositoryBindingReadinessValidator(ReadinessReady()),
            bindingReader,
            new RecordingProviderCapabilityResolver(gitProvider),
            repository,
            new FixedTimeProvider(Now));

        FolderResult result = await service.BindAsync(Request(), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.Accepted);
        gitProvider.LastTarget.ShouldNotBeNull().Owner.ShouldBe("owner-a");
        gitProvider.LastTarget.RepositoryName.ShouldBe("repo-a");
        // Reduced from 2 (RepositoryBindingService + ConfiguredProviderRepositoryTargetResolver) to 1.
        bindingReader.Calls.ShouldBe(1);
        // All three Org ACL / Folder ACL checks (AuthorizeAsync + pre-provider + post-provider ReauthorizeMutationAsync) remain intact.
        permissionProvider.Calls.ShouldBe(3);

        // Post-dispose call outside BindAsync must fall back to bindingReader.GetAsync.
        ProviderRepositoryTargetResolutionResult afterBind = await targetResolver.ResolveBindingAsync(
            new ProviderRepositoryBindingTargetResolutionRequest(
                "tenant-a", "tenant-a", "provider-binding-a", "repo-binding-a",
                "external-repository-a", "fingerprint", "branch-ref-policy-a", "authz", "correlation-a"),
            TestContext.Current.CancellationToken);
        afterBind.IsSuccess.ShouldBeTrue();
        bindingReader.Calls.ShouldBe(2);

        // Second target resolution inside the same provider call proves single-use fallback to bindingReader.GetAsync.
        RecordingProviderBindingReader secondReader = new(configuredBinding);
        ConfiguredProviderRepositoryTargetResolver secondResolver = new(secondReader);
        TargetResolvingBindingGitProvider doubleResolveProvider = new(secondResolver, resolveCount: 2);
        RepositoryBindingService secondService = new(
            AuthorizationService(),
            new RecordingRepositoryBindingReadinessValidator(ReadinessReady()),
            secondReader,
            new RecordingProviderCapabilityResolver(doubleResolveProvider),
            SeededRepository(),
            new FixedTimeProvider(Now));

        FolderResult secondResult = await secondService.BindAsync(
            Request(idempotencyKey: "idempotency-bind-double"), TestContext.Current.CancellationToken);
        secondResult.Code.ShouldBe(FolderResultCode.Accepted);
        secondReader.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task EndToEndReadinessThroughRepositoryBindingToConfiguredTargetResolverCallsBindingReaderOnce()
    {
        OrganizationProviderBinding configuredBinding = TargetConfiguredBinding();
        RecordingProviderBindingReader sharedReader = new(configuredBinding);
        ConfiguredProviderRepositoryTargetResolver targetResolver = new(sharedReader);
        RecordingFolderPermissionEvidenceProvider permissionProvider = new();
        EndToEndTargetResolvingGitProvider gitProvider = new(targetResolver);
        RecordingProviderCapabilityResolver capabilityResolver = new(gitProvider);
        ProviderCapabilityDiscoveryService discoveryService = new(
            new AllowingProviderCapabilityAuthorizer(Now),
            capabilityResolver,
            new InMemoryProviderCapabilityEvidenceStore());
        ProviderReadinessValidationService readinessService = new(
            new TenantAccessAuthorizer(
                TenantStore(),
                new FixedUtcClock(Now),
                new TenantAccessOptions
                {
                    MutationFreshnessBudget = TimeSpan.FromMinutes(5),
                    DiagnosticStalenessBudget = TimeSpan.FromMinutes(5),
                }),
            sharedReader,
            discoveryService,
            new InMemoryProviderReadinessEvidenceStore(),
            new FixedUtcClock(Now));
        RepositoryBindingService service = new(
            AuthorizationService(permissionProvider),
            new ProviderReadinessRepositoryBindingValidator(readinessService),
            sharedReader,
            capabilityResolver,
            SeededRepository(),
            new FixedTimeProvider(Now));

        FolderResult result = await service.BindAsync(Request(), TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.Accepted);
        gitProvider.LastTarget.ShouldNotBeNull().Owner.ShouldBe("owner-a");
        gitProvider.LastTarget.RepositoryName.ShouldBe("repo-a");
        // Entire chain: ProviderReadinessValidationService -> WithResolvedBinding(binding, sharedReader)
        // -> RepositoryBindingService -> VerifiedProviderBindingScope -> ConfiguredProviderRepositoryTargetResolver
        // executes exactly 1 binding reader call.
        sharedReader.Calls.ShouldBe(1);
        permissionProvider.Calls.ShouldBe(3);

        // Foreign validator attaching a different issuing reader cannot bypass RepositoryBindingService's own _bindingReader.
        RecordingProviderBindingReader ownReader = new(configuredBinding);
        RecordingProviderBindingReader foreignReader = new(configuredBinding);
        ConfiguredProviderRepositoryTargetResolver ownResolver = new(ownReader);
        TargetResolvingBindingGitProvider ownProvider = new(ownResolver, resolveCount: 1);
        ProviderReadinessValidationResult foreignAttached = ReadinessReady().WithResolvedBinding(
            configuredBinding with { CredentialReferenceId = "foreign-cred" },
            foreignReader);
        RepositoryBindingService foreignCheckedService = new(
            AuthorizationService(),
            new RecordingRepositoryBindingReadinessValidator(foreignAttached),
            ownReader,
            new RecordingProviderCapabilityResolver(ownProvider),
            SeededRepository(),
            new FixedTimeProvider(Now));

        FolderResult foreignResult = await foreignCheckedService.BindAsync(
            Request(idempotencyKey: "idempotency-foreign-reader"), TestContext.Current.CancellationToken);
        foreignResult.Code.ShouldBe(FolderResultCode.Accepted);
        ownReader.Calls.ShouldBe(1);
        foreignReader.Calls.ShouldBe(0);

        // Exception unwinding from provider.ValidateRepositoryBindingAsync invalidates the active scope.
        RecordingProviderBindingReader throwingReader = new(configuredBinding);
        RepositoryBindingService throwingService = new(
            AuthorizationService(),
            new RecordingRepositoryBindingReadinessValidator(ReadinessReady()),
            throwingReader,
            new RecordingProviderCapabilityResolver(new ThrowingBindingGitProvider()),
            SeededRepository(),
            new FixedTimeProvider(Now));

        await Should.ThrowAsync<InvalidOperationException>(() =>
            throwingService.BindAsync(Request(idempotencyKey: "idempotency-throw"), TestContext.Current.CancellationToken));
        VerifiedProviderBindingScope.TryConsume(
            throwingReader, "tenant-a", "tenant-a", "provider-binding-a", "correlation-a", out _)
            .ShouldBeFalse();
    }

    private static async Task<ProviderRepositoryBindingRequest> BindForgejoAsync(
        IReadOnlyDictionary<string, string> namingMetadata,
        IReadOnlyDictionary<string, string> branchMetadata)
    {
        OrganizationProviderBinding binding = Binding() with
        {
            ProviderKind = "forgejo",
            NamingPolicy = new OrganizationProviderBindingPolicy("naming-policy-a", namingMetadata),
            BranchPolicy = new OrganizationProviderBindingPolicy("branch-policy-a", branchMetadata),
        };
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.ForgejoLike());
        RepositoryBindingService service = Service(
            SeededRepository(),
            new RecordingRepositoryBindingReadinessValidator(ReadinessReady()),
            new RecordingProviderBindingReader(binding),
            resolver);

        FolderResult result = await service.BindAsync(Request(), TestContext.Current.CancellationToken).ConfigureAwait(true);
        result.Code.ShouldBe(FolderResultCode.Accepted);
        return resolver.LastBindingRequest.ShouldNotBeNull();
    }

    private static RepositoryBindingService Service(
        IFolderRepository repository,
        IRepositoryBindingReadinessValidator readiness,
        IProviderReadinessBindingReader bindingReader,
        IProviderCapabilityResolver providerResolver)
        => new(
            AuthorizationService(),
            readiness,
            bindingReader,
            providerResolver,
            repository,
            new FixedTimeProvider(Now));

    private static BindRepositoryRequest Request(
        string? authoritativeTenantId = "tenant-a",
        string principalId = "user-a",
        string idempotencyKey = "idempotency-bind-a",
        string? payloadTenantId = null,
        ProviderIdempotencyAdmission? idempotencyAdmission = null)
        => new(
            authoritativeTenantId,
            principalId,
            EventStoreClaimTransformEvidence.Allowed(
                authoritativeTenantId,
                principalId,
                [RepositoryBindingService.ActionToken, ProviderReadinessValidationService.ReadActionToken]),
            FolderId: "folder-a",
            RequestSchemaVersion: "v1",
            ProviderBindingRef: "provider-binding-a",
            ExternalRepositoryRef: "external-repository-a",
            BranchRefPolicyRef: "branch-ref-policy-a",
            CredentialScopeClass: "tenant-installation",
            CorrelationId: "correlation-a",
            TaskId: "task-a",
            IdempotencyKey: idempotencyKey,
            PayloadTenantId: payloadTenantId,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal),
            ClientControlledPrincipalValues: new Dictionary<string, string?>(StringComparer.Ordinal),
            IdempotencyAdmission: idempotencyAdmission ?? new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.Execute,
                BindingFingerprint()));

    private static string BindingFingerprint()
    {
        BindRepository command = FolderCommandFactory.BindRepository(
            repositoryBindingId: FolderCommandValidator.DeriveRepositoryBindingId(
                "tenant-a",
                "folder-a",
                "provider-binding-a",
                "external-repository-a",
                "branch-ref-policy-a"),
            credentialScopeClass: "tenant-installation",
            actorPrincipalId: "user-a");

        return FolderCommandValidator.Validate(command).IdempotencyFingerprint.ShouldNotBeNull();
    }

    private static RecordingFolderRepository SeededRepository()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderResult created = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        repository.Seed(streamName, created.Events);
        return repository;
    }

    private static RecordingFolderRepository RequestedRepository()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderResult created = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        FolderState active = FolderState.Empty.Apply(created.Events, streamName);
        FolderResult requested = FolderAggregate.Handle(
            active,
            FolderCommandFactory.BindRepository(
                repositoryBindingId: FolderCommandValidator.DeriveRepositoryBindingId(
                    "tenant-a",
                    "folder-a",
                    "provider-binding-a",
                    "external-repository-a",
                    "branch-ref-policy-a"),
                credentialScopeClass: "tenant-installation",
                actorPrincipalId: "user-a"),
            Now);
        repository.Seed(streamName, [.. created.Events, .. requested.Events]);
        return repository;
    }

    private static RecordingFolderRepository ArchivedRepository()
    {
        RecordingFolderRepository repository = SeededRepository();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderState active = repository.Load(streamName);
        repository = new RecordingFolderRepository();
        FolderResult created = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        FolderResult archived = FolderAggregate.Handle(active, FolderCommandFactory.Archive());
        repository.Seed(streamName, [.. created.Events, .. archived.Events]);
        return repository;
    }

    private static RecordingFolderRepository BoundRepository()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderResult created = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        string repositoryBindingId = FolderCommandValidator.DeriveRepositoryBindingId(
            "tenant-a",
            "folder-a",
            "provider-binding-a",
            "external-repository-a",
            "branch-ref-policy-a");
        FolderResult bindRequested = FolderAggregate.Handle(
            FolderState.Empty.Apply(created.Events, streamName),
            FolderCommandFactory.BindRepository(
                repositoryBindingId: repositoryBindingId,
                credentialScopeClass: "tenant-installation",
                actorPrincipalId: "user-a"),
            Now);
        RepositoryBound bound = new(
            "tenant-a",
            "tenant-a",
            "folder-a",
            repositoryBindingId,
            "provider-binding-a",
            "correlation-bound-a",
            "task-bound-a",
            "idempotency-bound-a",
            "fingerprint-bound-a",
            Now.AddMinutes(1));
        repository.Seed(streamName, [.. created.Events, .. bindRequested.Events, bound]);
        return repository;
    }

    private static LayeredFolderAuthorizationService AuthorizationService(
        RecordingFolderPermissionEvidenceProvider? permissions = null)
        => new(
            new TenantAccessAuthorizer(
                TenantStore(),
                new FixedUtcClock(Now),
                new TenantAccessOptions
                {
                    MutationFreshnessBudget = TimeSpan.FromMinutes(5),
                    DiagnosticStalenessBudget = TimeSpan.FromMinutes(5),
                }),
            permissions ?? new RecordingFolderPermissionEvidenceProvider(),
            new RecordingEventStoreAuthorizationValidator(),
            new RecordingDaprPolicyEvidenceProvider(),
            new FixedUtcClock(Now));

    private static IFolderTenantAccessProjectionStore TenantStore()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        store.SaveAsync(new FolderTenantAccessProjection
        {
            TenantId = "tenant-a",
            Enabled = true,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
            {
                ["user-a"] = new("user-a", "Member"),
            },
            Watermark = 7,
            ProjectionWatermark = "tenant-a:7",
            LastEventTimestamp = Now.AddMinutes(-1),
        }).GetAwaiter().GetResult();
        return store;
    }

    private static OrganizationProviderBinding Binding()
        => new(
            "tenant-a",
            "tenant-a",
            "provider-binding-a",
            "github",
            "credential-reference-a",
            new OrganizationProviderBindingPolicy("naming-policy-a", new Dictionary<string, string>(StringComparer.Ordinal)),
            new OrganizationProviderBindingPolicy("branch-policy-a", new Dictionary<string, string>(StringComparer.Ordinal)),
            "correlation-binding-a",
            "task-binding-a",
            "idempotency-provider-binding-a",
            "fingerprint-provider-binding-a",
            "configured",
            Now.AddMinutes(-1));

    private static ProviderReadinessValidationResult ReadinessReady()
        => Readiness("ready", ProviderFailureCategory.None);

    private static ProviderReadinessValidationResult ReadinessFailed()
        => Readiness("failed", ProviderFailureCategory.ProviderReadinessFailed);

    private static ProviderReadinessValidationResult Readiness(string status, ProviderFailureCategory category)
        => Readiness(ProviderReadinessResultCode.Allowed, status, category);

    private static ProviderReadinessValidationResult Readiness(
        ProviderReadinessResultCode code,
        string status,
        ProviderFailureCategory category)
        => new(
            code,
            status,
            category == ProviderFailureCategory.None ? "success" : category.ToCategoryCode(),
            category == ProviderFailureCategory.None ? "none" : $"{category.ToCategoryCode()}_remediation",
            Retryable: false,
            RetryAfter: null,
            RemediationCategory: category == ProviderFailureCategory.None ? "none" : "contact_operator",
            CorrelationId: "correlation-a",
            ProviderReference: "provider-binding-a",
            ProviderBindingRef: "provider-binding-a",
            CapabilityProfileRef: "profile-a",
            Evidence: null,
            new ProviderReadinessFreshness("snapshot_per_task", Now, "tenant-a:7", Stale: false),
            category,
            category.ToCategoryCode());

    private sealed class RecordingRepositoryBindingReadinessValidator(ProviderReadinessValidationResult result)
        : IRepositoryBindingReadinessValidator
    {
        public int Calls { get; private set; }

        public ProviderReadinessValidationRequest? LastRequest { get; private set; }

        public Task<ProviderReadinessValidationResult> ValidateAsync(
            ProviderReadinessValidationRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastRequest = request;
            return Task.FromResult(result);
        }
    }

    private sealed class RecordingProviderBindingReader(OrganizationProviderBinding? binding)
        : IProviderReadinessBindingReader
    {
        public int Calls { get; private set; }

        public ProviderReadinessBindingReadRequest? LastRequest { get; private set; }

        public Task<OrganizationProviderBinding?> GetAsync(
            ProviderReadinessBindingReadRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastRequest = request;
            return Task.FromResult(binding);
        }
    }

    private sealed class RecordingFolderPermissionEvidenceProvider : IFolderPermissionEvidenceProvider
    {
        public int Calls { get; private set; }

        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(FolderPermissionEvidenceResult.Allowed(
                "folder-a:7",
                organizationId: "tenant-a"));
        }
    }

    private sealed class RecordingEventStoreAuthorizationValidator : IEventStoreAuthorizationValidator
    {
        public Task<EventStoreAuthorizationValidationResult> ValidateAsync(
            EventStoreAuthorizationValidationRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(EventStoreAuthorizationValidationResult.Allowed("validator-a"));
    }

    private sealed class RecordingDaprPolicyEvidenceProvider : IDaprPolicyEvidenceProvider
    {
        public Task<DaprPolicyEvidenceResult> GetEvidenceAsync(
            DaprPolicyEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(DaprPolicyEvidenceResult.Allowed("folders", "service_invocation_v1"));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FailingBindingGitProvider(ProviderFailureCategory category, string reasonCode) : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ProviderRepositoryBindingResult.Failure(
                request,
                category,
                reasonCode));

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => throw new NotSupportedException();
    }

    private static OrganizationProviderBinding TargetConfiguredBinding()
        => Binding() with
        {
            NamingPolicy = new OrganizationProviderBindingPolicy(
                "naming-policy-a",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["external_repository_ref"] = "external-repository-a",
                    ["repository_owner"] = "owner-a",
                    ["repository_name"] = "repo-a",
                    ["repository_visibility"] = "private",
                }),
            BranchPolicy = new OrganizationProviderBindingPolicy(
                "branch-ref-policy-a",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["default_branch"] = "main",
                    ["selected_ref"] = "main",
                    ["require_protected_ref"] = "false",
                }),
        };

    private sealed class TargetResolvingBindingGitProvider(
        IProviderRepositoryTargetResolver targetResolver,
        int resolveCount) : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public ProviderRepositoryResolvedTarget? LastTarget { get; private set; }

        public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
        {
            for (int index = 0; index < resolveCount; index++)
            {
                ProviderRepositoryTargetResolutionResult resolved = await targetResolver.ResolveBindingAsync(
                    new ProviderRepositoryBindingTargetResolutionRequest(
                        request.ManagedTenantId,
                        request.OrganizationId,
                        request.ProviderBindingRef,
                        request.RepositoryBindingId,
                        request.ExternalRepositoryRef,
                        request.ExternalRepositoryRefFingerprint,
                        request.BranchRefPolicyRef,
                        request.AuthorizationEvidence.Fingerprint,
                        request.CorrelationId),
                    cancellationToken).ConfigureAwait(false);
                resolved.IsSuccess.ShouldBeTrue();
                LastTarget = resolved.Target;
            }

            return await FakeGitProvider.GitHubLike()
                .ValidateRepositoryBindingAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => throw new NotSupportedException();
    }

    private sealed class EndToEndTargetResolvingGitProvider(
        IProviderRepositoryTargetResolver targetResolver) : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public ProviderRepositoryResolvedTarget? LastTarget { get; private set; }

        public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => FakeGitProvider.GitHubLike().DiscoverCapabilitiesAsync(request, cancellationToken);

        public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
        {
            ProviderRepositoryTargetResolutionResult resolved = await targetResolver.ResolveBindingAsync(
                new ProviderRepositoryBindingTargetResolutionRequest(
                    request.ManagedTenantId,
                    request.OrganizationId,
                    request.ProviderBindingRef,
                    request.RepositoryBindingId,
                    request.ExternalRepositoryRef,
                    request.ExternalRepositoryRefFingerprint,
                    request.BranchRefPolicyRef,
                    request.AuthorizationEvidence.Fingerprint,
                    request.CorrelationId),
                cancellationToken).ConfigureAwait(false);
            resolved.IsSuccess.ShouldBeTrue();
            LastTarget = resolved.Target;
            return await FakeGitProvider.GitHubLike()
                .ValidateRepositoryBindingAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => throw new NotSupportedException();
    }

    private sealed class EquivalentExistingBindingGitProvider(
        string safeTargetFingerprint,
        string? priorSafeOutcomeFingerprint,
        string? priorOperationReference) : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ProviderRepositoryBindingResult.Success(
                request,
                equivalentExisting: true,
                safeTargetFingerprint,
                canonicalRepositoryId: "101",
                priorSafeOutcomeFingerprint: priorSafeOutcomeFingerprint,
                priorOperationReference: priorOperationReference));

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => throw new NotSupportedException();
    }

    private sealed class ThrowingBindingGitProvider : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Simulated provider validation failure.");

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => throw new NotSupportedException();
    }

    private sealed class AllowingProviderCapabilityAuthorizer(DateTimeOffset now) : IProviderCapabilityAuthorizer
    {
        public Task<ProviderCapabilityAuthorizationResult> AuthorizeAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ProviderCapabilityAuthorizationResult.Allowed(
                new ProviderAuthorizationEvidenceSnapshot("authz-cap-fresh", now, "fresh")));
    }

    private sealed class CountingNoCallTargetResolver : IProviderRepositoryTargetResolver
    {
        public int Calls { get; private set; }

        public ValueTask<ProviderRepositoryTargetResolutionResult> ResolveCreationAsync(
            ProviderRepositoryCreationTargetResolutionRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new InvalidOperationException("Target resolution must not be called on equivalent replay.");
        }

        public ValueTask<ProviderRepositoryTargetResolutionResult> ResolveBindingAsync(
            ProviderRepositoryBindingTargetResolutionRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new InvalidOperationException("Target resolution must not be called on equivalent replay.");
        }
    }

    private sealed class CountingNoCallGitHubCredentialResolver : IGitHubCredentialResolver
    {
        public int Calls { get; private set; }

        public ValueTask<GitHubCredentialResolutionResult> ResolveAsync(
            GitHubCredentialResolutionRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new InvalidOperationException("Credential resolution must not be called on equivalent replay.");
        }
    }

    private sealed class CountingNoCallGitHubApiClientFactory : IGitHubApiClientFactory
    {
        public int Calls { get; private set; }

        public ValueTask<IGitHubApiClient> CreateAsync(
            GitHubApiClientRequest request,
            GitHubCredentialLease credential,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new InvalidOperationException("GitHub API client creation must not be called on equivalent replay.");
        }
    }
}

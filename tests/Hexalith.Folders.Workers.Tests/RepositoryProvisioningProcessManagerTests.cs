using System.Text.Json;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Testing.Time;
using Hexalith.Folders.Workers.RepositoryProvisioning;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Workers.Tests;

public sealed class RepositoryProvisioningProcessManagerTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RequestedEventShouldCreateProviderRepositoryAndAppendBoundOutcome()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Success();
        var observations = new Observability.ReadinessObservations();
        RepositoryProvisioningProcessManager manager = new(repository, new RecordingProviderResolver(provider), new FixedTimeProvider(Now))
        {
            Observations = observations,
        };
        observations.Read(Now, TimeSpan.FromSeconds(30)).Provider.ShouldBeNull();

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        var evidence = observations.Read(Now, TimeSpan.FromSeconds(30));
        evidence.Provider.ShouldBe(Now);
        evidence.ProviderFailure.ShouldBeFalse();
        provider.CreateRepositoryCalls.ShouldBe(1);
        ProviderRepositoryCreationRequest sent = provider.LastRequest.ShouldNotBeNull();
        sent.ManagedTenantId.ShouldBe("tenant-a");
        sent.OrganizationId.ShouldBe("organization-a");
        sent.ProviderBindingRef.ShouldBe("provider-binding-a");
        sent.RepositoryBindingId.ShouldBe("binding-a");
        sent.TargetEvidence.Metadata["operation_scope"].ShouldBe(ProviderOperationCatalog.RepositoryCreation);
        sent.CredentialModeRequirements.ShouldBe([ProviderCredentialMode.AppInstallationReference]);
        sent.AuthorizationEvidence.Fingerprint.ShouldBe("authz-a");
        sent.CorrelationId.ShouldBe("correlation-a");
        sent.IdempotencyKey.ShouldBe("idempotency-a");
        sent.IdempotencyAdmission.Disposition.ShouldBe(ProviderIdempotencyDisposition.Execute);
        sent.IdempotencyAdmission.IntentFingerprint.ShouldBe("fingerprint-a");

        // The profile ref selects owner, name, and visibility at the resolver. It has a default of
        // "", so dropping the argument here would compile and leave the suite green.
        sent.RepositoryProfileRef.ShouldBe("profile-a");
        repository.EventsAppended.ShouldBe(1);
        RepositoryBound bound = repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<RepositoryBound>();
        bound.RepositoryBindingId.ShouldBe("binding-a");
        bound.ProviderBindingRef.ShouldBe("provider-binding-a");
        bound.IdempotencyKey.ShouldStartWith("provisioning-");
    }

    [Fact]
    public async Task KnownProviderFailureShouldAppendRepositoryBindingFailed()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Failing(ProviderFailureCategory.ProviderConflict, "provider_conflict");
        RepositoryProvisioningProcessManager manager = CreateManager(repository, provider);

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.Failed);
        RepositoryBindingFailed failed = repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<RepositoryBindingFailed>();
        failed.FailureCategory.ShouldBe("provider_conflict");
    }

    [Theory]
    [InlineData(nameof(ProviderFailureCategory.UnknownProviderOutcome), RepositoryProvisioningResultCode.UnknownProviderOutcome, false)]
    [InlineData(nameof(ProviderFailureCategory.ReconciliationRequired), RepositoryProvisioningResultCode.ReconciliationRequired, true)]
    public async Task AmbiguousProviderOutcomesShouldAppendUnknownOutcome(
        string categoryName,
        RepositoryProvisioningResultCode expectedCode,
        bool expectedReconciliation)
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        ProviderFailureCategory category = Enum.Parse<ProviderFailureCategory>(categoryName);
        RecordingGitProvider provider = RecordingGitProvider.Failing(category, category.ToCategoryCode());
        RepositoryProvisioningProcessManager manager = CreateManager(repository, provider);

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(expectedCode);
        provider.CreateRepositoryCalls.ShouldBe(1);
        ProviderOutcomeUnknown unknown = repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<ProviderOutcomeUnknown>();
        unknown.ReconciliationRequired.ShouldBe(expectedReconciliation);
        unknown.OutcomeCategory.ShouldBe(category.ToCategoryCode());
    }

    [Fact]
    public async Task ProviderExceptionDuringCreationShouldAppendUnknownOutcome()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Throwing(new TimeoutException("repository-secret-timeout"));
        RepositoryProvisioningProcessManager manager = CreateManager(repository, provider);

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.UnknownProviderOutcome);
        provider.CreateRepositoryCalls.ShouldBe(1);
        ProviderOutcomeUnknown unknown = repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<ProviderOutcomeUnknown>();
        unknown.ReconciliationRequired.ShouldBeFalse();
        unknown.OutcomeCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode());
        unknown.IdempotencyKey.ShouldStartWith("provisioning-");
    }

    [Fact]
    public async Task AlreadyProcessedRequestedEventShouldNotCallProviderAgain()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Success();
        RepositoryProvisioningProcessManager manager = CreateManager(repository, provider);

        await manager.HandleAsync(Requested(), Context(), TestContext.Current.CancellationToken);
        RepositoryProvisioningResult replay = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        replay.Code.ShouldBe(RepositoryProvisioningResultCode.AlreadyProcessed);
        provider.CreateRepositoryCalls.ShouldBe(1);
        repository.EventsAppended.ShouldBe(1);
    }

    [Fact]
    public async Task EquivalentExistingReplayAfterRestartShouldNotCallProviderAgain()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider firstProvider = RecordingGitProvider.EquivalentExisting();

        RepositoryProvisioningResult first = await CreateManager(repository, firstProvider).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        RecordingGitProvider restartedProvider = RecordingGitProvider.Success();
        RepositoryProvisioningResult replay = await CreateManager(repository, restartedProvider).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        first.Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        replay.Code.ShouldBe(RepositoryProvisioningResultCode.AlreadyProcessed);
        firstProvider.CreateRepositoryCalls.ShouldBe(1);
        restartedProvider.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(1);
        RepositoryBindingReplayed replayed = repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<RepositoryBindingReplayed>();
        replayed.RepositoryBindingId.ShouldBe("binding-a");
        replayed.ProviderBindingRef.ShouldBe("provider-binding-a");
        replayed.SafeTargetFingerprint.ShouldBe("safe-target-a");
    }

    [Fact]
    public async Task EquivalentExistingOutcomeShouldAppendRepositoryBindingReplayedWithBoundedPriorEvidenceAndSanitizeUnsafeValues()
    {
        const string priorOutcomeFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string priorOperationReference = "01JBQ8Z4R7WYVX2K5N9M3T6P0A";
        const string safeTargetFingerprint = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.EquivalentExisting(
            safeTargetFingerprint,
            priorOutcomeFingerprint,
            priorOperationReference);
        RepositoryProvisioningProcessManager manager = CreateManager(repository, provider);

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        RepositoryBindingReplayed replayed = repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<RepositoryBindingReplayed>();
        replayed.PriorSafeOutcomeFingerprint.ShouldBe(priorOutcomeFingerprint);
        replayed.PriorOperationReference.ShouldBe(priorOperationReference);
        replayed.SafeTargetFingerprint.ShouldBe(safeTargetFingerprint);
        replayed.IdempotencyKey.ShouldStartWith("provisioning-");

        FolderState state = repository.Load(FolderStreamName.Create("tenant-a", "folder-a"));
        state.RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.Bound);
        state.WorkspaceLifecycleState.ShouldBe(FolderWorkspaceLifecycleState.Preparing);
        state.WorkspaceLifecycleEvent.ShouldBe(FolderWorkspaceLifecycleEvent.RepositoryBound);

        RecordingFolderRepository sanitizedRepository = RepositoryWithRequestedBinding();
        RecordingGitProvider unsafeProvider = RecordingGitProvider.EquivalentExisting(
            safeTargetFingerprint: "https://provider.invalid/org/repo?secret=1",
            priorSafeOutcomeFingerprint: "not-hex",
            priorOperationReference: "ghp_123456789012345678901234567890123456");

        RepositoryProvisioningResult sanitizedResult = await CreateManager(sanitizedRepository, unsafeProvider).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        sanitizedResult.Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        RepositoryBindingReplayed sanitized = sanitizedRepository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<RepositoryBindingReplayed>();
        sanitized.PriorSafeOutcomeFingerprint.ShouldBeNull();
        sanitized.PriorOperationReference.ShouldBeNull();
        sanitized.SafeTargetFingerprint.ShouldBeNull();
    }

    [Fact]
    public async Task ConcurrentRepositoryBoundAndEquivalentExistingReplayShouldReturnAlreadyProcessedWithoutAppendConflict()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        TaskCompletionSource workerBEnteredProvider = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseWorkerB = new(TaskCreationOptions.RunContinuationsAsynchronously);

        RecordingGitProvider workerAProvider = RecordingGitProvider.Success();
        DelayedEquivalentExistingGitProvider workerBProvider = new(workerBEnteredProvider, releaseWorkerB);

        RepositoryProvisioningProcessManager workerA = CreateManager(repository, workerAProvider);
        RepositoryProvisioningProcessManager workerB = new(repository, new RecordingProviderResolver(workerBProvider), new FixedTimeProvider(Now));

        Task<RepositoryProvisioningResult> workerBTask = workerB.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        await workerBEnteredProvider.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        RepositoryProvisioningResult workerAResult = await workerA.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);
        workerAResult.Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        workerAResult.AppendOutcome.ShouldBe(FolderAppendOutcome.Appended);
        repository.EventsAppended.ShouldBe(1);
        repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<RepositoryBound>();

        releaseWorkerB.SetResult();
        RepositoryProvisioningResult workerBResult = await workerBTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        workerBResult.Code.ShouldBe(RepositoryProvisioningResultCode.AlreadyProcessed);
        workerBResult.AppendOutcome.ShouldBe(FolderAppendOutcome.FingerprintMatched);
        repository.EventsAppended.ShouldBe(1);
        repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<RepositoryBound>();
    }

    [Fact]
    public async Task AmbiguousOutcomeReplayAfterRestartShouldNotCallProviderAgain()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider firstProvider = RecordingGitProvider.Failing(
            ProviderFailureCategory.UnknownProviderOutcome,
            "github_mutation_evidence_ambiguous");

        RepositoryProvisioningResult first = await CreateManager(repository, firstProvider).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        RecordingGitProvider restartedProvider = RecordingGitProvider.Success();
        RepositoryProvisioningResult replay = await CreateManager(repository, restartedProvider).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        first.Code.ShouldBe(RepositoryProvisioningResultCode.UnknownProviderOutcome);
        replay.Code.ShouldBe(RepositoryProvisioningResultCode.AlreadyProcessed);
        firstProvider.CreateRepositoryCalls.ShouldBe(1);
        restartedProvider.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(1);
    }

    [Theory]
    [InlineData(nameof(ProviderFailureCategory.ProviderConflict), "github_repository_conflict")]
    [InlineData(nameof(ProviderFailureCategory.UnknownProviderOutcome), "github_mutation_evidence_ambiguous")]
    [InlineData(nameof(ProviderFailureCategory.ReconciliationRequired), "reconciliation_required")]
    public void ProviderNeutralResultShouldRoundTripWithoutProviderOrSecretEvidence(
        string categoryName,
        string reasonCode)
    {
        ProviderFailureCategory category = Enum.Parse<ProviderFailureCategory>(categoryName);
        ProviderRepositoryCreationResult original = ProviderRepositoryCreationResult.Failure(
            MinimalRequest(),
            category,
            reasonCode,
            TimeSpan.FromMinutes(5),
            category == ProviderFailureCategory.UnknownProviderOutcome
                ? "reconciliation_required_metadata_only"
                : null);

        string serialized = JsonSerializer.Serialize(original);
        ProviderRepositoryCreationResult restored = JsonSerializer.Deserialize<ProviderRepositoryCreationResult>(serialized)
            .ShouldNotBeNull();

        restored.ShouldBe(original);
        serialized.ShouldNotContain("token-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("owner-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("repository-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("branch-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("https://provider.invalid", Case.Sensitive);
        serialized.ShouldNotContain("provider-body-sentinel", Case.Sensitive);
    }

    [Fact]
    public async Task StateUnavailableShouldNotResolveProviderOrAppendOutcome()
    {
        RecordingFolderRepository repository = RepositoryWithUnboundFolder();
        RecordingProviderResolver resolver = new(RecordingGitProvider.Success());
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.StateUnavailable);
        resolver.ResolveCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task ContextMismatchShouldNotResolveProviderOrAppendOutcome()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderResolver resolver = new(RecordingGitProvider.Success());
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context() with { ManagedTenantId = "tenant-b" },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        resolver.ResolveCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task NullIdempotencyAdmissionShouldReturnContextMismatchWithoutProviderCalls()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Success();
        RecordingProviderResolver resolver = new(provider);
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context() with { IdempotencyAdmission = null },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        resolver.ResolveCalls.ShouldBe(0);
        provider.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task FingerprintMismatchShouldReturnContextMismatchWithoutProviderCalls()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Success();
        RecordingProviderResolver resolver = new(provider);
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Execute,
                    "fingerprint-b"),
            },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        resolver.ResolveCalls.ShouldBe(0);
        provider.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task FreshMatchingAdmissionShouldReturnContextMismatchWithoutProviderCalls()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Success();
        RecordingProviderResolver resolver = new(provider);
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Fresh,
                    "fingerprint-a"),
            },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        resolver.ResolveCalls.ShouldBe(0);
        provider.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Theory]
    [InlineData(ProviderIdempotencyDisposition.Expired)]
    [InlineData(ProviderIdempotencyDisposition.Conflict)]
    [InlineData(ProviderIdempotencyDisposition.EquivalentReplay)]
    public async Task NonExecuteDispositionsShouldReturnContextMismatchWithoutProviderCalls(
        ProviderIdempotencyDisposition disposition)
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Success();
        RecordingProviderResolver resolver = new(provider);
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    disposition,
                    "fingerprint-a"),
            },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        resolver.ResolveCalls.ShouldBe(0);
        provider.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task BlankFingerprintOrStrayPriorOutcomeFieldsShouldReturnContextMismatchWithoutProviderCalls()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Success();
        RecordingProviderResolver resolver = new(provider);
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult blankResult = await manager.HandleAsync(
            Requested() with { IdempotencyFingerprint = "   " },
            Context() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Execute,
                    "   "),
            },
            TestContext.Current.CancellationToken);

        blankResult.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);

        RepositoryProvisioningResult priorFieldsResult = await manager.HandleAsync(
            Requested(),
            Context() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Execute,
                    "fingerprint-a",
                    PriorOperationReference: "01JBQ8Z4R7WYVX2K5N9M3T6P0A"),
            },
            TestContext.Current.CancellationToken);

        priorFieldsResult.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        resolver.ResolveCalls.ShouldBe(0);
        provider.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    private static RepositoryProvisioningProcessManager CreateManager(
        RecordingFolderRepository repository,
        RecordingGitProvider provider)
        => new(repository, new RecordingProviderResolver(provider), new FixedTimeProvider(Now));

    private static RecordingFolderRepository RepositoryWithRequestedBinding()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        repository.Seed(streamName, [Created(), Requested()]);
        return repository;
    }

    private static RecordingFolderRepository RepositoryWithUnboundFolder()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        repository.Seed(streamName, [Created()]);
        return repository;
    }

    [Fact]
    public async Task RequestedEventShouldForwardTheCallerSuppliedIdempotencyAdmission()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingGitProvider provider = RecordingGitProvider.Success();
        RepositoryProvisioningProcessManager manager = CreateManager(repository, provider);
        ProviderIdempotencyAdmission admission = new(
            ProviderIdempotencyDisposition.Execute,
            "fingerprint-forward-a");

        await manager.HandleAsync(
            Requested() with { IdempotencyFingerprint = "fingerprint-forward-a" },
            Context() with { IdempotencyAdmission = admission },
            TestContext.Current.CancellationToken);

        provider.LastRequest.ShouldNotBeNull().IdempotencyAdmission.ShouldBe(admission);
    }

    private static RepositoryBindingRequested Requested()
        => new(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            FolderId: "folder-a",
            RepositoryBindingId: "binding-a",
            ProviderBindingRef: "provider-binding-a",
            RepositoryProfileRef: "profile-a",
            BranchRefPolicyRef: "policy-a",
            ActorPrincipalId: "user-a",
            CorrelationId: "correlation-a",
            TaskId: "task-a",
            IdempotencyKey: "idempotency-a",
            IdempotencyFingerprint: "fingerprint-a",
            OccurredAt: Now);

    private static FolderCreated Created()
        => new(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            FolderId: "folder-a",
            DisplayName: "Folder A",
            Description: null,
            PathLabel: null,
            Tags: [],
            LifecycleState: FolderLifecycleState.Active,
            RepositoryBindingState: FolderRepositoryBindingState.Unbound,
            ActorPrincipalId: "user-a",
            CorrelationId: "correlation-create",
            TaskId: "task-create",
            IdempotencyKey: "idempotency-create",
            IdempotencyFingerprint: "fingerprint-create",
            OccurredAt: Now.AddMinutes(-1));

    private static RepositoryProvisioningContext Context()
        => new(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            ProviderBindingRef: "provider-binding-a",
            CredentialReferenceId: "credential-ref-a",
            ProviderFamily: "github",
            ProviderKey: "github",
            TargetEvidence: new ProviderTargetEvidence(
                Product: "github",
                ProductVersion: "github-rest",
                ApiSurfaceVersion: "github-rest-2022-11-28",
                EvidenceVersion: "target-v1",
                IsStale: false,
                ObservedAt: Now,
                Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["safe_target_fingerprint"] = "safe-target-a",
                    ["operation_scope"] = ProviderOperationCatalog.RepositoryCreation,
                }),
            CredentialModeRequirements: [ProviderCredentialMode.AppInstallationReference],
            AuthorizationEvidence: new ProviderAuthorizationEvidenceSnapshot(
                "authz-a",
                Now,
                "fresh"),
            IdempotencyAdmission: new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.Execute,
                "fingerprint-a"));

    private sealed class RecordingGitProvider(ProviderRepositoryCreationResult? result, Exception? exception = null) : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public int CreateRepositoryCalls { get; private set; }

        public ProviderRepositoryCreationRequest? LastRequest { get; private set; }

        public static RecordingGitProvider Success()
            => new(null);

        public static RecordingGitProvider EquivalentExisting(
            string safeTargetFingerprint = "safe-target-a",
            string? priorSafeOutcomeFingerprint = null,
            string? priorOperationReference = null)
            => new(ProviderRepositoryCreationResult.Success(
                MinimalRequest(),
                equivalentExisting: true,
                safeTargetFingerprint,
                canonicalRepositoryId: "101",
                priorSafeOutcomeFingerprint: priorSafeOutcomeFingerprint,
                priorOperationReference: priorOperationReference));

        public static RecordingGitProvider Failing(ProviderFailureCategory category, string reasonCode)
            => new(ProviderRepositoryCreationResult.Failure(
                MinimalRequest(),
                category,
                reasonCode));

        public static RecordingGitProvider Throwing(Exception exception)
            => new(null, exception);

        public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ProviderCapabilityDiscoveryResult.Failure(
                ProviderFailureCategory.UnsupportedProviderCapability,
                "not_used",
                request.CorrelationId));

        public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreateRepositoryCalls++;
            LastRequest = request;
            if (exception is not null)
            {
                throw exception;
            }

            return Task.FromResult(result ?? ProviderRepositoryCreationResult.Success(request, equivalentExisting: false, "safe-target-a"));
        }

        public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ProviderRepositoryBindingResult.Success(request, equivalentExisting: false, "safe-target-a"));

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => ProviderCapabilityProfileFactory.Compare(current, candidate);
    }

    private sealed class RecordingProviderResolver(IGitProvider provider) : IProviderCapabilityResolver
    {
        public int ResolveCalls { get; private set; }

        public Task<IGitProvider?> ResolveAsync(
            string providerFamily,
            string providerKey,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ResolveCalls++;
            return Task.FromResult<IGitProvider?>(provider);
        }
    }

    private sealed class RecordingFolderRepository : IFolderRepository
    {
        private readonly Dictionary<string, FolderState> _states = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _fingerprints = new(StringComparer.Ordinal);

        public int EventsAppended { get; private set; }

        public IReadOnlyList<IFolderEvent> LastAppendedEvents { get; private set; } = [];

        public FolderStreamName CreateStreamName(string managedTenantId, string folderId)
            => FolderStreamName.Create(managedTenantId, folderId);

        public FolderState Load(FolderStreamName streamName)
            => _states.TryGetValue(streamName.Value, out FolderState? state) ? state : FolderState.Empty;

        public FolderAppendOutcome AppendIfFingerprintAbsent(
            FolderStreamName streamName,
            string idempotencyKey,
            string fingerprint,
            IReadOnlyList<IFolderEvent> events)
        {
            string ledgerKey = $"{streamName.Value}|{idempotencyKey}";
            if (_fingerprints.TryGetValue(ledgerKey, out string? existing))
            {
                return string.Equals(existing, fingerprint, StringComparison.Ordinal)
                    ? FolderAppendOutcome.FingerprintMatched
                    : FolderAppendOutcome.FingerprintConflict;
            }

            EventsAppended += events.Count;
            LastAppendedEvents = events;
            _states[streamName.Value] = Load(streamName).Apply(events, streamName);
            _fingerprints[ledgerKey] = fingerprint;
            return FolderAppendOutcome.Appended;
        }

        public FolderIdempotencyLookupResult TryGetIdempotencyFingerprint(
            FolderStreamName streamName,
            string idempotencyKey,
            out string? fingerprint)
        {
            string ledgerKey = $"{streamName.Value}|{idempotencyKey}";
            return _fingerprints.TryGetValue(ledgerKey, out fingerprint)
                ? FolderIdempotencyLookupResult.Found
                : FolderIdempotencyLookupResult.Missing;
        }

        public void Seed(FolderStreamName streamName, IReadOnlyList<IFolderEvent> events)
            => _states[streamName.Value] = FolderState.Empty.Apply(events, streamName);
    }

    private sealed class DelayedEquivalentExistingGitProvider(
        TaskCompletionSource enteredProvider,
        TaskCompletionSource releaseProvider) : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ProviderCapabilityDiscoveryResult.Failure(
                ProviderFailureCategory.UnsupportedProviderCapability,
                "not_used",
                request.CorrelationId));

        public async Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
        {
            enteredProvider.TrySetResult();
            await releaseProvider.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return ProviderRepositoryCreationResult.Success(
                request,
                equivalentExisting: true,
                safeTargetFingerprint: "safe-target-a",
                canonicalRepositoryId: "101",
                priorSafeOutcomeFingerprint: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                priorOperationReference: "01JBQ8Z4R7WYVX2K5N9M3T6P0A");
        }

        public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ProviderRepositoryBindingResult.Success(request, equivalentExisting: true, "safe-target-a"));

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => ProviderCapabilityProfileFactory.Compare(current, candidate);
    }

    [Fact]
    public async Task ReadinessObservationsShouldRecordProviderFailuresAndIgnoreReplayPreDispatchCancellationAndPreflightDenial()
    {
        TimeSpan lifetime = TimeSpan.FromSeconds(30);
        CancellationToken token = TestContext.Current.CancellationToken;

        // EquivalentExisting replay must not refresh readiness observations.
        var replayObservations = new Observability.ReadinessObservations();
        RepositoryProvisioningProcessManager replayManager = new(
            RepositoryWithRequestedBinding(),
            new RecordingProviderResolver(RecordingGitProvider.EquivalentExisting()),
            new FixedTimeProvider(Now))
        {
            Observations = replayObservations,
        };
        (await replayManager.HandleAsync(Requested(), Context(), token)).Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        replayObservations.Read(Now, lifetime).Provider.ShouldBeNull();

        // Preflight context mismatch must not refresh readiness observations.
        var preflightObservations = new Observability.ReadinessObservations();
        RepositoryProvisioningProcessManager preflightManager = new(
            RepositoryWithRequestedBinding(),
            new RecordingProviderResolver(RecordingGitProvider.Success()),
            new FixedTimeProvider(Now))
        {
            Observations = preflightObservations,
        };
        (await preflightManager.HandleAsync(Requested() with { IdempotencyFingerprint = "wrong" }, Context(), token))
            .Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        preflightObservations.Read(Now, lifetime).Provider.ShouldBeNull();

        // Caller cancellation before dispatch must not poison readiness observations.
        using CancellationTokenSource callerCancellation = new();
        var cancelledObservations = new Observability.ReadinessObservations();
        RepositoryProvisioningProcessManager cancelledManager = new(
            RepositoryWithRequestedBinding(),
            new RecordingProviderResolver(new CancellingGitProvider(callerCancellation)),
            new FixedTimeProvider(Now))
        {
            Observations = cancelledObservations,
        };
        _ = await cancelledManager.HandleAsync(Requested(), Context(), callerCancellation.Token);
        cancelledObservations.Read(Now, lifetime).Provider.ShouldBeNull();

        // UnknownProviderOutcome / provider exception must record ProviderFailure = true.
        var failureObservations = new Observability.ReadinessObservations();
        RepositoryProvisioningProcessManager failureManager = new(
            RepositoryWithRequestedBinding(),
            new RecordingProviderResolver(RecordingGitProvider.Throwing(new TimeoutException("synthetic-provider-failure"))),
            new FixedTimeProvider(Now))
        {
            Observations = failureObservations,
        };
        (await failureManager.HandleAsync(Requested(), Context(), token)).Code.ShouldBe(RepositoryProvisioningResultCode.UnknownProviderOutcome);
        var failedEvidence = failureObservations.Read(Now, lifetime);
        failedEvidence.Provider.ShouldBe(Now);
        failedEvidence.ProviderFailure.ShouldBeTrue();
    }

    private sealed class CancellingGitProvider(CancellationTokenSource source) : IGitProvider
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
        {
            source.Cancel();
            throw new OperationCanceledException(cancellationToken);
        }

        public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => ProviderCapabilityProfileFactory.Compare(current, candidate);
    }

    private static ProviderRepositoryCreationRequest MinimalRequest()
        => new(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            ProviderBindingRef: "provider-binding-a",
            CredentialReferenceId: "credential-ref-a",
            RepositoryBindingId: "binding-a",
            ProviderFamily: "github",
            ProviderKey: "github",
            TargetEvidence: new ProviderTargetEvidence(
                "github",
                "github-rest",
                "github-rest-2022-11-28",
                "target-v1",
                IsStale: false,
                ObservedAt: Now,
                Metadata: new Dictionary<string, string>(StringComparer.Ordinal)),
            CredentialModeRequirements: [ProviderCredentialMode.AppInstallationReference],
            AuthorizationEvidence: new ProviderAuthorizationEvidenceSnapshot("authz-a", Now, "fresh"),
            CorrelationId: "correlation-a",
            IdempotencyKey: "idempotency-a",
            IdempotencyAdmission: new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.Fresh,
                "intent-a"));
}

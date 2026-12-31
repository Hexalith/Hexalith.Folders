using System.Text.Json;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Testing.Providers;
using Hexalith.Folders.Testing.Repositories;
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
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
        var observations = new Observability.ReadinessObservations();
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now))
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
        resolver.CreateRepositoryCalls.ShouldBe(1);
        ProviderRepositoryCreationRequest sent = resolver.LastCreationRequest.ShouldNotBeNull();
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
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.CreationFailure(ProviderFailureCategory.ProviderConflict, "provider_conflict"));
        RepositoryProvisioningProcessManager manager = CreateManager(repository, resolver);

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
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.CreationFailure(category, category.ToCategoryCode()));
        RepositoryProvisioningProcessManager manager = CreateManager(repository, resolver);

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(expectedCode);
        resolver.CreateRepositoryCalls.ShouldBe(1);
        ProviderOutcomeUnknown unknown = repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<ProviderOutcomeUnknown>();
        unknown.ReconciliationRequired.ShouldBe(expectedReconciliation);
        unknown.OutcomeCategory.ShouldBe(category.ToCategoryCode());
    }

    [Fact]
    public async Task ProviderExceptionDuringCreationShouldAppendUnknownOutcome()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.ThrowingCreation(new TimeoutException("repository-secret-timeout")));
        RepositoryProvisioningProcessManager manager = CreateManager(repository, resolver);

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.UnknownProviderOutcome);
        resolver.CreateRepositoryCalls.ShouldBe(1);
        ProviderOutcomeUnknown unknown = repository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<ProviderOutcomeUnknown>();
        unknown.ReconciliationRequired.ShouldBeFalse();
        unknown.OutcomeCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome.ToCategoryCode());
        unknown.IdempotencyKey.ShouldStartWith("provisioning-");
        JsonSerializer.Serialize(unknown).Contains("repository-secret-timeout", StringComparison.Ordinal).ShouldBeFalse();
        JsonSerializer.Serialize(result).Contains("repository-secret-timeout", StringComparison.Ordinal).ShouldBeFalse();
    }

    /// <summary>Verifies that a competing append does not leave a phantom result or fingerprint.</summary>
    [Fact]
    public async Task AppendConflictShouldLeaveRequestedStateAndAllowAControlledRetry()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        FolderStreamName stream = FolderStreamName.Create("tenant-a", "folder-a");
        FolderState before = repository.Load(stream);
        repository.SimulateAppendConflict = true;
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
        RepositoryProvisioningProcessManager manager = CreateManager(repository, resolver);

        RepositoryProvisioningResult conflict = await manager.HandleAsync(Requested(), Context(), TestContext.Current.CancellationToken);

        conflict.Code.ShouldBe(RepositoryProvisioningResultCode.AppendConflict);
        conflict.AppendOutcome.ShouldBe(FolderAppendOutcome.AppendConflict);
        repository.Load(stream).ShouldBeSameAs(before);
        repository.LastDurableKey.ShouldBeNull();
        repository.EventsAppended.ShouldBe(0);
        repository.SimulateAppendConflict = false;

        RepositoryProvisioningResult retry = await manager.HandleAsync(Requested(), Context(), TestContext.Current.CancellationToken);
        retry.Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        repository.Load(stream).RepositoryBindingState.ShouldBe(FolderRepositoryBindingState.Bound);
        repository.EventsAppended.ShouldBe(1);
    }

    [Fact]
    public async Task AlreadyProcessedRequestedEventShouldNotCallProviderAgain()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
        RepositoryProvisioningProcessManager manager = CreateManager(repository, resolver);

        await manager.HandleAsync(Requested(), Context(), TestContext.Current.CancellationToken);
        RepositoryProvisioningResult replay = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        replay.Code.ShouldBe(RepositoryProvisioningResultCode.AlreadyProcessed);
        resolver.CreateRepositoryCalls.ShouldBe(1);
        repository.EventsAppended.ShouldBe(1);
    }

    [Fact]
    public async Task EquivalentExistingReplayAfterRestartShouldNotCallProviderAgain()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderCapabilityResolver firstResolver = new(FakeRepositoryProvider.EquivalentExisting());

        RepositoryProvisioningResult first = await CreateManager(repository, firstResolver).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        RecordingProviderCapabilityResolver restartedResolver = new(FakeRepositoryProvider.Created());
        RepositoryProvisioningResult replay = await CreateManager(repository, restartedResolver).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        first.Code.ShouldBe(RepositoryProvisioningResultCode.Bound);
        replay.Code.ShouldBe(RepositoryProvisioningResultCode.AlreadyProcessed);
        firstResolver.CreateRepositoryCalls.ShouldBe(1);
        restartedResolver.CreateRepositoryCalls.ShouldBe(0);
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
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.EquivalentExisting(
            safeTargetFingerprint,
            priorOutcomeFingerprint,
            priorOperationReference));
        RepositoryProvisioningProcessManager manager = CreateManager(repository, resolver);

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
        RecordingProviderCapabilityResolver unsafeResolver = new(FakeRepositoryProvider.EquivalentExisting(
            safeTargetFingerprint: "https://provider.invalid/org/repo?secret=1",
            priorSafeOutcomeFingerprint: "not-hex",
            priorOperationReference: "ghp_123456789012345678901234567890123456"));

        RepositoryProvisioningResult sanitizedResult = await CreateManager(sanitizedRepository, unsafeResolver).HandleAsync(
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

        RecordingProviderCapabilityResolver workerAResolver = new(FakeRepositoryProvider.Created());
        DelayedEquivalentExistingGitProvider workerBProvider = new(workerBEnteredProvider, releaseWorkerB);

        RepositoryProvisioningProcessManager workerA = CreateManager(repository, workerAResolver);
        RepositoryProvisioningProcessManager workerB = new(repository, new RecordingProviderCapabilityResolver(workerBProvider), new FixedTimeProvider(Now));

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
        RecordingProviderCapabilityResolver firstResolver = new(FakeRepositoryProvider.CreationFailure(
            ProviderFailureCategory.UnknownProviderOutcome,
            "github_mutation_evidence_ambiguous"));

        RepositoryProvisioningResult first = await CreateManager(repository, firstResolver).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        RecordingProviderCapabilityResolver restartedResolver = new(FakeRepositoryProvider.Created());
        RepositoryProvisioningResult replay = await CreateManager(repository, restartedResolver).HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        first.Code.ShouldBe(RepositoryProvisioningResultCode.UnknownProviderOutcome);
        replay.Code.ShouldBe(RepositoryProvisioningResultCode.AlreadyProcessed);
        firstResolver.CreateRepositoryCalls.ShouldBe(1);
        restartedResolver.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(1);
    }

    /// <summary>Checks replay identity against a second request, independent of the worker defaults.</summary>
    [Fact]
    public async Task EquivalentExistingShouldUseTheCurrentRequestIdentity()
    {
        FakeRepositoryProvider provider = FakeRepositoryProvider.EquivalentExisting();
        ProviderRepositoryCreationRequest request = MinimalRequest() with
        {
            RepositoryBindingId = "binding-b",
            ProviderBindingRef = "provider-binding-b",
            CorrelationId = "correlation-b",
        };

        ProviderRepositoryCreationResult replay = await provider.CreateRepositoryAsync(request, TestContext.Current.CancellationToken);

        replay.EquivalentExisting.ShouldBeTrue();
        replay.RepositoryBindingId.ShouldBe("binding-b");
        replay.ProviderBindingRef.ShouldBe("provider-binding-b");
        replay.CorrelationId.ShouldBe("correlation-b");
    }

    /// <summary>Checks cancellation before a configured provider exception and before any recorded resolution.</summary>
    [Fact]
    public async Task PreCancelledCreationShouldTakePrecedenceOverConfiguredTimeout()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        FakeRepositoryProvider provider = FakeRepositoryProvider.ThrowingCreation(new TimeoutException());
        RecordingProviderCapabilityResolver resolver = new(provider);
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();

        await Should.ThrowAsync<OperationCanceledException>(() => provider.CreateRepositoryAsync(MinimalRequest(), cancellation.Token));
        await Should.ThrowAsync<OperationCanceledException>(
            () => CreateManager(repository, resolver).HandleAsync(Requested(), Context(), cancellation.Token));

        resolver.Calls.ShouldBe(0);
        resolver.CreateRepositoryCalls.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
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
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context(),
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.StateUnavailable);
        resolver.Calls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task ContextMismatchShouldNotResolveProviderOrAppendOutcome()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context() with { ManagedTenantId = "tenant-b" },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        resolver.Calls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task NullIdempotencyAdmissionShouldReturnContextMismatchWithoutProviderCalls()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
        RepositoryProvisioningProcessManager manager = new(repository, resolver, new FixedTimeProvider(Now));

        RepositoryProvisioningResult result = await manager.HandleAsync(
            Requested(),
            Context() with { IdempotencyAdmission = null },
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(RepositoryProvisioningResultCode.ContextMismatch);
        resolver.Calls.ShouldBe(0);
        resolver.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task FingerprintMismatchShouldReturnContextMismatchWithoutProviderCalls()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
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
        resolver.Calls.ShouldBe(0);
        resolver.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task FreshMatchingAdmissionShouldReturnContextMismatchWithoutProviderCalls()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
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
        resolver.Calls.ShouldBe(0);
        resolver.CreateRepositoryCalls.ShouldBe(0);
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
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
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
        resolver.Calls.ShouldBe(0);
        resolver.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task BlankFingerprintOrStrayPriorOutcomeFieldsShouldReturnContextMismatchWithoutProviderCalls()
    {
        RecordingFolderRepository repository = RepositoryWithRequestedBinding();
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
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
        resolver.Calls.ShouldBe(0);
        resolver.CreateRepositoryCalls.ShouldBe(0);
        repository.EventsAppended.ShouldBe(0);
    }

    private static RepositoryProvisioningProcessManager CreateManager(
        RecordingFolderRepository repository,
        IProviderCapabilityResolver resolver)
        => new(repository, resolver, new FixedTimeProvider(Now));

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
        RecordingProviderCapabilityResolver resolver = new(FakeRepositoryProvider.Created());
        RepositoryProvisioningProcessManager manager = CreateManager(repository, resolver);
        ProviderIdempotencyAdmission admission = new(
            ProviderIdempotencyDisposition.Execute,
            "fingerprint-forward-a");

        await manager.HandleAsync(
            Requested() with { IdempotencyFingerprint = "fingerprint-forward-a" },
            Context() with { IdempotencyAdmission = admission },
            TestContext.Current.CancellationToken);

        resolver.LastCreationRequest.ShouldNotBeNull().IdempotencyAdmission.ShouldBe(admission);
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

    /// <summary>Test-only race probe that releases a replay after another worker appends.</summary>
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
            return await FakeRepositoryProvider.EquivalentExisting(
                priorSafeOutcomeFingerprint: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                priorOperationReference: "01JBQ8Z4R7WYVX2K5N9M3T6P0A")
                .CreateRepositoryAsync(request, cancellationToken).ConfigureAwait(false);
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
            new RecordingProviderCapabilityResolver(FakeRepositoryProvider.EquivalentExisting()),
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
            new RecordingProviderCapabilityResolver(FakeRepositoryProvider.Created()),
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
        RecordingFolderRepository cancelledRepository = RepositoryWithRequestedBinding();
        RepositoryProvisioningProcessManager cancelledManager = new(
            cancelledRepository,
            new RecordingProviderCapabilityResolver(new CancellingGitProvider(callerCancellation)),
            new FixedTimeProvider(Now))
        {
            Observations = cancelledObservations,
        };
        RepositoryProvisioningResult cancelled = await cancelledManager.HandleAsync(Requested(), Context(), callerCancellation.Token);
        callerCancellation.IsCancellationRequested.ShouldBeTrue();
        cancelled.Code.ShouldBe(RepositoryProvisioningResultCode.Failed);
        cancelledRepository.LastAppendedEvents.ShouldHaveSingleItem().ShouldBeOfType<RepositoryBindingFailed>()
            .FailureCategory.ShouldBe("provider_transient_failure");
        cancelledObservations.Read(Now, lifetime).Provider.ShouldBeNull();

        // UnknownProviderOutcome / provider exception must record ProviderFailure = true.
        var failureObservations = new Observability.ReadinessObservations();
        RepositoryProvisioningProcessManager failureManager = new(
            RepositoryWithRequestedBinding(),
            new RecordingProviderCapabilityResolver(FakeRepositoryProvider.ThrowingCreation(new TimeoutException("synthetic-provider-failure"))),
            new FixedTimeProvider(Now))
        {
            Observations = failureObservations,
        };
        (await failureManager.HandleAsync(Requested(), Context(), token)).Code.ShouldBe(RepositoryProvisioningResultCode.UnknownProviderOutcome);
        var failedEvidence = failureObservations.Read(Now, lifetime);
        failedEvidence.Provider.ShouldBe(Now);
        failedEvidence.ProviderFailure.ShouldBeTrue();
    }

    /// <summary>Test-only probe that cancels at the provider boundary before dispatch.</summary>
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

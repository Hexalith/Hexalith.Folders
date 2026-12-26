using Dapr.Client;

using Hexalith.EventStore.Client.Projections;
using Hexalith.Folders.NativeContent.Tests;
using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Readiness;
using Hexalith.Folders.Tests.OperationalStatus;

using Microsoft.Extensions.Diagnostics.HealthChecks;

using NSubstitute;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Workers.Tests;

/// <summary>Exercises the active probe source with a controlled clock and sidecar responses.</summary>
public sealed class LiveReadinessTests
{
    private readonly NativeContentClock _clock = new();
    private readonly ReadinessObservations _observations = new();

    /// <summary>A duplicate must not install a competing batch or report a journal entry as visible.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentRedeliveryWaitsForDurableCompletion(bool cancelDuplicate)
    {
        var source = OperationalStatusTestData.Envelope(OperationalStatusTestData.Created());
        _clock.Now = source.Timestamp;
        var token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        TaskCompletionSource prepared = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        store.BatchFaultHook = (phase, _, _) =>
        {
            if (phase != ReadModelBatchPhase.BeforeCommit) return Task.CompletedTask;
            Interlocked.Increment(ref attempts);
            prepared.TrySetResult();
            return release.Task;
        };
        FoldersOperationalStatusEventProcessor Receiver(ReadinessObservations observations)
            => new(new OperationalStatusProjectionWriter(new SharedProjectionEpochCoordinator(store, store, _clock),
                _clock, OperationalStatusTestData.Scanner, observations));

        Task owner = Receiver(new()).ProcessAsync(source, token);
        await prepared.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        using var duplicateToken = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task duplicate = Receiver(_observations).ProcessAsync(source, duplicateToken.Token);
        try
        {
            _observations.Read(_clock.Now, TimeSpan.FromSeconds(30)).Visible.ShouldBeNull();
            duplicate.IsCompleted.ShouldBeFalse();
            if (cancelDuplicate) await duplicateToken.CancelAsync();
        }
        finally
        {
            release.TrySetResult();
            await owner.ConfigureAwait(true);
        }

        if (cancelDuplicate)
        {
            await Should.ThrowAsync<OperationCanceledException>(() => duplicate);
            _observations.Read(_clock.Now, TimeSpan.FromSeconds(30)).Pending.ShouldBe(source.Timestamp);
            await Receiver(_observations).ProcessAsync(source, token);
        }
        else
        {
            await duplicate.ConfigureAwait(true);
        }
        attempts.ShouldBe(1);
        _observations.Read(_clock.Now, TimeSpan.FromSeconds(30)).Commit.ShouldBe(source.Timestamp);
        store.Snapshot<OperationalStatusCheckpoint>(OperationalStatusKeys.StoreName,
            OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"))!.Sequence.ShouldBe(1);
    }

    /// <summary>A pending batch for another folder may require recovery, never a wait for this folder.</summary>
    [Fact]
    public async Task CompletedDuplicateDoesNotWaitBehindAnotherFolder()
    {
        var source = OperationalStatusTestData.Envelope(OperationalStatusTestData.Created());
        var other = OperationalStatusTestData.Envelope(OperationalStatusTestData.Created(folder: "folder-b"));
        _clock.Now = source.Timestamp;
        var token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        var writer = new FoldersOperationalStatusEventProcessor(new OperationalStatusProjectionWriter(
            new SharedProjectionEpochCoordinator(store, store, _clock), _clock, OperationalStatusTestData.Scanner, _observations));
        await writer.ProcessAsync(source, token);
        store.BatchFaultHook = (phase, _, _) => phase is ReadModelBatchPhase.BeforeDispatch or ReadModelBatchPhase.Reconcile
            ? throw new IOException("Synthetic interruption") : Task.CompletedTask;
        await Should.ThrowAsync<InvalidOperationException>(() => writer.ProcessAsync(other, token));
        store.BatchFaultHook = null;
        // All dependencies in this fixture complete synchronously. An unnecessary
        // backoff would yield before the SDK could recover the interrupted batch.
        var duplicate = writer.ProcessAsync(source, token);
        bool immediate = duplicate.IsCompleted;
        await duplicate.ConfigureAwait(true);
        immediate.ShouldBeTrue();
        store.Snapshot<OperationalStatusCheckpoint>(OperationalStatusKeys.StoreName,
            OperationalStatusKeys.Checkpoint("tenant-a", "folder-b"))!.Sequence.ShouldBe(1);
    }

    /// <summary>Checking duplicate views must preserve an earlier verified observation of the exact selected value.</summary>
    [Fact]
    public async Task VisibilityPrecedesDuplicateViewValidation()
    {
        var source = OperationalStatusTestData.Envelope(OperationalStatusTestData.Created());
        _clock.Now = source.Timestamp;
        var token = TestContext.Current.CancellationToken;
        OperationalStatusTestStore store = new();
        var owner = new FoldersOperationalStatusEventProcessor(new OperationalStatusProjectionWriter(
            new SharedProjectionEpochCoordinator(store, store, _clock), _clock, OperationalStatusTestData.Scanner));
        await owner.ProcessAsync(source, token);
        string lifecycle = store.PhysicalKey(OperationalStatusKeys.Lifecycle("tenant-a", "folder-a"));
        var observer = new OperationalStatusReadObserver(store, beforeRead: key =>
        {
            if (key == lifecycle) _clock.Advance(TimeSpan.FromMilliseconds(1001));
            return Task.CompletedTask;
        });
        var receiver = new FoldersOperationalStatusEventProcessor(new OperationalStatusProjectionWriter(
            new SharedProjectionEpochCoordinator(observer, store, _clock), _clock, OperationalStatusTestData.Scanner, _observations));
        await receiver.ProcessAsync(source, token);
        _clock.Now.ShouldBeGreaterThan(source.Timestamp.AddMilliseconds(1000));
        _observations.Read(_clock.Now, TimeSpan.FromSeconds(30)).Visible.ShouldBe(source.Timestamp);
    }

    /// <summary>A duplicate completing validation cannot roll back a newer stream that completed meanwhile.</summary>
    [Fact]
    public void EarlierVisibilityCannotReplaceNewerCommit()
    {
        var first = _clock.Now;
        _observations.Deliver("a", "one", 1, first);
        _clock.Advance(TimeSpan.FromMilliseconds(10));
        _observations.Deliver("b", "two", 1, _clock.Now);
        _observations.Confirm("b", "two", 1, _clock.Now);
        _observations.Confirm("a", "one", 1, _clock.Now, alreadyVisible: true, firstVisible: first);
        var evidence = _observations.Read(_clock.Now, TimeSpan.FromSeconds(30));
        evidence.Commit.ShouldBe(_clock.Now);
        evidence.Visible.ShouldBe(_clock.Now);
        evidence.Pending.ShouldBeNull();
    }

    [Fact]
    public async Task WriterMustObserveDurabilityAndIgnoreDuplicateCompletionTime()
    {
        var source = OperationalStatusTestData.Envelope(OperationalStatusTestData.Created());
        _clock.Now = source.Timestamp;
        OperationalStatusTestStore store = new();
        var processor = new FoldersOperationalStatusEventProcessor(new OperationalStatusProjectionWriter(
            new SharedProjectionEpochCoordinator(store, store, _clock), _clock, OperationalStatusTestData.Scanner, _observations));
        store.BatchFaultHook = (phase, _, _) => phase is ReadModelBatchPhase.AfterCommit or ReadModelBatchPhase.Reconcile
            ? throw new IOException("Synthetic fault") : Task.CompletedTask;
        await Should.ThrowAsync<InvalidOperationException>(() => processor.ProcessAsync(source, TestContext.Current.CancellationToken));
        _clock.Advance(TimeSpan.FromMilliseconds(1001));
        var pending = _observations.Read(_clock.Now, TimeSpan.FromSeconds(30));
        pending.Pending.ShouldBe(source.Timestamp);
        pending.Visible.ShouldBeNull();
        store.BatchFaultHook = null;
        await processor.ProcessAsync(source, TestContext.Current.CancellationToken);
        var recovered = _observations.Read(_clock.Now, TimeSpan.FromSeconds(30));
        recovered.Pending.ShouldBeNull();
        recovered.Commit.ShouldBe(source.Timestamp);
        recovered.Visible.ShouldBe(_clock.Now);
        store.Snapshot<OperationalStatusCheckpoint>(OperationalStatusKeys.StoreName,
            OperationalStatusKeys.Checkpoint("tenant-a", "folder-a"))!.Sequence.ShouldBe(1);
        _clock.Advance(TimeSpan.FromSeconds(31));
        await processor.ProcessAsync(source, TestContext.Current.CancellationToken);
        _observations.Read(_clock.Now, TimeSpan.FromSeconds(30)).ShouldBe(recovered);
    }

    [Fact]
    public async Task NamedDispatchNeedsAVisibleCheckpointAndCannotRenewTheRetainedTimestamp()
    {
        var source = OperationalStatusTestData.Envelope(OperationalStatusTestData.Created());
        _clock.Now = source.Timestamp;
        OperationalStatusTestStore store = new();
        var coordinator = new SharedProjectionEpochCoordinator(store, store, _clock);
        var observer = new OperationalStatusProjectionWriter(coordinator, _clock, OperationalStatusTestData.Scanner, _observations);
        var writer = new FoldersOperationalStatusEventProcessor(new OperationalStatusProjectionWriter(
            coordinator, _clock, OperationalStatusTestData.Scanner));
        var token = TestContext.Current.CancellationToken;
        TimeSpan lifetime = TimeSpan.FromSeconds(30);
        await observer.ObserveSelectedCheckpointAsync("tenant-a", "folder-a", token);
        _observations.Read(_clock.Now, lifetime).Commit.ShouldBeNull();

        await writer.ProcessAsync(source, token);
        _clock.Advance(TimeSpan.FromMilliseconds(1001));
        await observer.ObserveSelectedCheckpointAsync("tenant-a", "folder-b", token);
        await observer.ObserveSelectedCheckpointAsync("tenant-b", "folder-a", token);
        await observer.ObserveSelectedCheckpointAsync("tenant-a", "folder-a", new CancellationToken(canceled: true));
        _observations.Read(_clock.Now, lifetime).Commit.ShouldBeNull();

        await observer.ObserveSelectedCheckpointAsync("tenant-a", "folder-a", token);
        var confirmed = _observations.Read(_clock.Now, lifetime);
        confirmed.Commit.ShouldBe(source.Timestamp);
        confirmed.CompletionLag.ShouldBe(TimeSpan.FromMilliseconds(1001));
        _clock.Advance(lifetime);
        await observer.ObserveSelectedCheckpointAsync("tenant-a", "folder-a", token);
        _observations.Read(_clock.Now, lifetime).ShouldBe(confirmed);
    }

    [Fact]
    public async Task IdleExpiryAndDuplicateDeliveryShouldNotFabricateFreshEvidence()
    {
        using var handler = new ReadinessProbeHandler();
        using var source = Create(handler);
        DateTimeOffset commit = _clock.Now;
        var initial = await source.CaptureAsync(TestContext.Current.CancellationToken);
        initial.Projection.ShouldBe(ObservationState.Missing);
        initial.Provider.ShouldBe(ObservationState.Missing);
        _observations.Deliver("a", "one", 1, commit);
        _clock.Advance(TimeSpan.FromMilliseconds(1000));
        _observations.Confirm("a", "one", 1, _clock.Now);
        _observations.ObserveProvider(_clock.Now, true);
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Healthy);

        _clock.Advance(TimeSpan.FromSeconds(31));
        _observations.Deliver("a", "one", 1, commit);
        _observations.Confirm("a", "one", 1, _clock.Now, alreadyVisible: true);
        var expired = await source.CaptureAsync(TestContext.Current.CancellationToken);
        expired.Projection.ShouldBe(ObservationState.Stale);
        expired.Provider.ShouldBe(ObservationState.Stale);
        expired.ExcessLag.ShouldBeFalse();
        _observations.Deliver("a", "one", 2, _clock.Now.AddSeconds(1));
        _observations.Confirm("a", "one", 2, _clock.Now);
        (await source.CaptureAsync(TestContext.Current.CancellationToken)).Projection.ShouldBe(ObservationState.Future);
        _observations.Deliver("a", "one", 3, _clock.Now);
        _observations.Confirm("a", "one", 3, _clock.Now);
        _observations.ObserveProvider(_clock.Now, true);
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Healthy);
        handler.SearchRequests.ShouldBe(0);
    }

    [Fact]
    public async Task OutstandingStreamCannotBeMaskedByConcurrentWritesOrDependencyFailure()
    {
        using var handler = new ReadinessProbeHandler { TenantsFault = "private-payload" };
        using var source = Create(handler);
        _observations.Deliver("a", "one", 1, _clock.Now);
        _clock.Advance(TimeSpan.FromMilliseconds(1001));
        _observations.Deliver("b", "one", 1, _clock.Now);
        _observations.Confirm("b", "one", 1, _clock.Now);
        _observations.ObserveProvider(_clock.Now, false);
        _observations.ObserveProvider(_clock.Now, true);
        var result = await source.CaptureAsync(TestContext.Current.CancellationToken);
        result.ExcessLag.ShouldBeTrue();
        result.Tenants.ShouldBe(ObservationState.Invalid);
        result.Provider.ShouldBe(ObservationState.Degraded);
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Degraded);
        handler.EventStoreUnavailable = true;
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Unhealthy);
        _observations.Confirm("a", "one", 1, _clock.Now);
        handler.EventStoreUnavailable = false;
        handler.TenantsFault = null;
        _clock.Advance(TimeSpan.FromSeconds(31));
        _observations.Deliver("a", "one", 2, _clock.Now);
        _observations.Confirm("a", "one", 2, _clock.Now);
        _observations.ObserveProvider(_clock.Now, true);
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Healthy);
    }

    /// <summary>A future timestamp and a faster stream cannot mask a delayed delivery.</summary>
    [Fact]
    public async Task ConcurrentDeliveryReportsFutureEvidenceAndPreservesLateCompletionLag()
    {
        using var handler = new ReadinessProbeHandler();
        using var source = Create(handler);
        var token = TestContext.Current.CancellationToken;
        DateTimeOffset first = _clock.Now;
        _observations.Deliver("a", "one", 1, first);
        _clock.Advance(TimeSpan.FromMilliseconds(1001));
        _observations.Deliver("b", "two", 1, _clock.Now.AddMilliseconds(1));
        var pending = await source.CaptureAsync(token);
        pending.Projection.ShouldBe(ObservationState.Future);
        pending.ExcessLag.ShouldBeTrue();

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        _observations.Confirm("b", "two", 1, _clock.Now);
        _observations.Confirm("a", "one", 1, _clock.Now);
        _observations.ObserveProvider(_clock.Now, true);
        var late = await source.CaptureAsync(token);
        late.Projection.ShouldBe(ObservationState.Current);
        late.ExcessLag.ShouldBeTrue();
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Degraded);

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        _observations.Deliver("a", "one", 2, _clock.Now);
        _observations.Confirm("a", "one", 2, _clock.Now);
        _observations.Deliver("a", "one", 1, first);
        _observations.Confirm("a", "one", 1, _clock.Now, alreadyVisible: true);
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Healthy);
    }

    /// <summary>Both SDK timeout behaviors must report the same safe category to the host.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DependencyTimeoutDoesNotExposeSdkDiagnostics(bool throws)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var sdk = Substitute.For<IHealthCheck>();
        sdk.CheckHealthAsync(Arg.Any<HealthCheckContext>(), deadline.Token).Returns(async _ =>
        {
            await deadline.CancelAsync().ConfigureAwait(true);
            if (throws)
            {
                throw new OperationCanceledException("private-payload", deadline.Token);
            }

            return HealthCheckResult.Unhealthy("private-payload", new IOException("private-payload"));
        });

        var result = await new DependencyReadinessCheck(sdk).CheckHealthAsync(new HealthCheckContext(), deadline.Token);
        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Description.ShouldBe("dependency_timeout");
        result.Exception.ShouldBeNull();
        result.Data.ShouldBeEmpty();
    }

    [Fact]
    public async Task UpstreamTimeoutAndEmptyChecksCannotBecomeHealthyAndCancellationPropagates()
    {
        using var handler = new ReadinessProbeHandler { TenantsFault = "timeout" };
        using var source = Create(handler, true);
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var request = source.CaptureAsync(cancelled.Token);
        await cancelled.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(request);
        var result = await source.CaptureAsync(TestContext.Current.CancellationToken);
        result.Tenants.ShouldBe(ObservationState.Timeout);
        result.Memories.ShouldBe(ObservationState.Invalid);
        handler.TenantsFault = "cached";
        (await source.CaptureAsync(TestContext.Current.CancellationToken)).Tenants.ShouldBe(ObservationState.Stale);
    }

    /// <summary>Both supported check collections must independently give unambiguous evidence.</summary>
    [Theory]
    [InlineData("""{"status":"Healthy","entries":{}}""")]
    [InlineData("""{"status":"Healthy","results":{"":{"status":"Healthy"}}}""")]
    [InlineData("""{"status":"Degraded","entries":{"store":{"status":"Healthy"}}}""")]
    [InlineData("""{"status":"Healthy","entries":{"a":{"status":"Healthy"}},"results":{"b":{"status":"Unhealthy"}}}""")]
    public async Task AuthorityRejectsMalformedJsonAndRecoversOnCurrentChecks(string malformed)
    {
        using var handler = new ReadinessProbeHandler { TenantsFault = malformed };
        using var source = Create(handler);
        CancellationToken token = TestContext.Current.CancellationToken;
        (await source.CaptureAsync(token)).Tenants.ShouldBe(ObservationState.Invalid);
        handler.TenantsFault = """{"status":"Degraded","results":{"store":{"status":"Degraded"}}}""";
        (await source.CaptureAsync(token)).Tenants.ShouldBe(ObservationState.Degraded);
        handler.TenantsFault = """{"status":"Healthy","entries":{"store":{"status":"Healthy"}}}""";
        (await source.CaptureAsync(token)).Tenants.ShouldBe(ObservationState.Current);
    }

    /// <summary>Only the Memories v1 envelope with consistent, nonempty health checks can qualify search.</summary>
    [Fact]
    public async Task SearchRequiresVersionedEvidenceAndRecoversOnCurrentEntries()
    {
        using var handler = new ReadinessProbeHandler { SearchBody = "Healthy", SearchMediaType = "text/plain" };
        using var source = Create(handler, search: true);
        CancellationToken token = TestContext.Current.CancellationToken;
        _observations.Deliver("a", "one", 1, _clock.Now);
        _observations.Confirm("a", "one", 1, _clock.Now);
        _observations.ObserveProvider(_clock.Now, true);
        ReadinessSnapshotState snapshot = await source.CaptureAsync(token);
        snapshot.Tenants.ShouldBe(ObservationState.Current);
        snapshot.EventStore.ShouldBe(ObservationState.Current);
        snapshot.Memories.ShouldBe(ObservationState.Invalid);
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Degraded);

        handler.SearchMediaType = "application/json";
        foreach (string malformed in new[]
        {
            """{"status":"Healthy","entries":{"index":{"status":"Healthy"}}}""",
            """{"schemaVersion":2,"status":"Healthy","entries":{"index":{"status":"Healthy"}}}""",
            """{"schemaVersion":1,"status":"Healthy","results":{"index":{"status":"Healthy"}}}""",
            """{"schemaVersion":1,"status":"Healthy","entries":{}}""",
            """{"schemaVersion":1,"status":"Healthy","entries":{"index":{}}}""",
            """{"schemaVersion":1,"status":"Healthy","entries":{"index":{"status":"Degraded"}}}""",
            """{"schemaVersion":1,"status":"Healthy","entries":{"index":{"status":"Healthy","status":"Healthy"}}}""",
        })
        {
            handler.SearchBody = malformed;
            (await source.CaptureAsync(token)).Memories.ShouldBe(ObservationState.Invalid);
        }

        handler.SearchBody = """
            {"schemaVersion":1,"status":"Degraded","totalDurationMs":2,"entries":{
              "index":{"status":"Degraded","description":"private-payload","durationMs":1,"affectedCapabilities":["search"]},
              "store":{"status":"Healthy","description":"","durationMs":1,"affectedCapabilities":[]}}}
            """;
        (await source.CaptureAsync(token)).Memories.ShouldBe(ObservationState.Degraded);
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Degraded);
        handler.SearchBody = """
            {"schemaVersion":1,"status":"Healthy","totalDurationMs":1,"entries":{
              "index":{"status":"Healthy","description":"","durationMs":1,"affectedCapabilities":[]}}}
            """;
        (await source.CaptureAsync(token)).Memories.ShouldBe(ObservationState.Current);
        (await EvaluateAsync(source)).Status.ShouldBe(HealthStatus.Healthy);
    }

    private LiveReadinessSnapshotSource Create(ReadinessProbeHandler handler, bool search = false)
    {
        DaprClient dapr = Substitute.For<DaprClient>();
        dapr.CheckHealthAsync(Arg.Any<CancellationToken>()).Returns(true);
        var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("http://localhost/v1.0/invoke/") };
        return new(dapr, client, _observations, _clock, TimeSpan.FromSeconds(30), "tenants", "eventstore", search ? "memories" : null);
    }

    private static Task<HealthCheckResult> EvaluateAsync(IReadinessSnapshotSource source)
        => new MonitoredSnapshotReadinessCheck(source).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);
}

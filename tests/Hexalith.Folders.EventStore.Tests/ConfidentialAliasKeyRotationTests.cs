using System.Collections.Concurrent;
using System.Reflection;

using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

public sealed class ConfidentialAliasKeyRotationTests
{
    private const string TenantA = "tenant-a";
    private const string TenantB = "tenant-b";
    private const string RepoField = "repository.name";
    private const string BranchField = "branch.name";

    private static readonly DateTimeOffset _t0 = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ActiveKeyMintAndNfcEquivalentRepeatReturnUnchangedCanonicalToken()
    {
        byte[] key1 = CreateKey(1);
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", key1, _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationResult minted = service.CorrelateOrMint(TenantA, RepoField, "Cafe\u0301 🔒", _t0);
        minted.IsSuccess.ShouldBeTrue();
        minted.Status.ShouldBe(ConfidentialCorrelationStatus.MintedNew);
        minted.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        minted.AliasPromoted.ShouldBeFalse();
        minted.MatchedKeyAliasId.ShouldBe("k1");
        minted.ActiveKeyAliasId.ShouldBe("k1");
        minted.CanonicalToken.ShouldNotBeNull();
        minted.CanonicalToken.Value.ShouldStartWith("pd8_v1_");
        minted.CanonicalToken.Value.Length.ShouldBe(71);
        minted.CanonicalToken.ShouldBe(ConfidentialValueTokenizer.Tokenize(TenantA, RepoField, "Cafe\u0301 🔒", key1));

        ConfidentialCorrelationResult repeated = service.CorrelateOrMint(TenantA, RepoField, "Caf\u00e9 🔒", _t0.AddMinutes(1));
        repeated.IsSuccess.ShouldBeTrue();
        repeated.Status.ShouldBe(ConfidentialCorrelationStatus.MatchedActiveAlias);
        repeated.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        repeated.AliasPromoted.ShouldBeFalse();
        repeated.CanonicalToken.ShouldBe(minted.CanonicalToken);

        ConfidentialCorrelationResult missing = service.CorrelateExisting(TenantA, RepoField, "never-minted", _t0.AddMinutes(2));
        missing.IsSuccess.ShouldBeFalse();
        missing.Status.ShouldBe(ConfidentialCorrelationStatus.NotFound);
        missing.DisclosureState.ShouldBe(ConfidentialDisclosureState.Absent);
        missing.CanonicalToken.ShouldBeNull();
    }

    [Fact]
    public void InvalidInputsAndMissingActiveKeyFailClosedWithoutEchoingInput()
    {
        const string sentinel = "pd8-rotation-sentinel-secret-941";
        using ConfidentialTenantKeyRing keyRing = new();
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        Should.Throw<ArgumentNullException>(() => service.CorrelateOrMint(null!, RepoField, sentinel, _t0))
            .ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => service.CorrelateOrMint(" ", RepoField, sentinel, _t0))
            .ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => service.CorrelateOrMint(TenantA, " ", sentinel, _t0))
            .ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
        Should.Throw<ArgumentNullException>(() => service.CorrelateOrMint(TenantA, RepoField, null!, _t0))
            .ParamName.ShouldBe("value");

        ConfidentialCorrelationResult noKey = service.CorrelateOrMint(TenantA, RepoField, sentinel, _t0);
        noKey.IsSuccess.ShouldBeFalse();
        noKey.Status.ShouldBe(ConfidentialCorrelationStatus.NoActiveKey);
        noKey.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        noKey.CanonicalToken.ShouldBeNull();
        noKey.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();

        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(1), _t0);
        string malformed = sentinel + (char)0xd800;
        ArgumentException badInput = Should.Throw<ArgumentException>(() => service.CorrelateOrMint(TenantA, RepoField, malformed, _t0));
        badInput.ParamName.ShouldBe("value");
        badInput.InnerException.ShouldBeNull();
        badInput.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
    }

    [Fact]
    public void PreviousKeyOverlapPromotesActiveAliasWithoutRewritingCanonicalToken()
    {
        byte[] key1 = CreateKey(1);
        byte[] key2 = CreateKey(2);
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", key1, _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationResult minted = service.CorrelateOrMint(TenantA, RepoField, "Cafe\u0301 🔒", _t0);
        ConfidentialCorrelationToken canonicalToken = minted.CanonicalToken!;

        service.RotateActiveKey(TenantA, "k2", key2, _t0.AddMinutes(5));
        keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(5)).ShouldBe(ConfidentialKeyAliasState.Overlap);
        keyRing.GetKeyState(TenantA, "k2", _t0.AddMinutes(5)).ShouldBe(ConfidentialKeyAliasState.Active);

        // Brand-new values during a healthy overlap window still mint cleanly under k2.
        ConfidentialCorrelationResult newUnderK2 = service.CorrelateOrMint(TenantA, RepoField, "other-repo", _t0.AddMinutes(6));
        newUnderK2.Status.ShouldBe(ConfidentialCorrelationStatus.MintedNew);
        newUnderK2.CanonicalToken.ShouldBe(ConfidentialValueTokenizer.Tokenize(TenantA, RepoField, "other-repo", key2));

        // Presenting the previously minted value under overlap promotes (k2, T_k2) -> C1 with unchanged C1.
        ConfidentialCorrelationResult promoted = service.CorrelateExisting(TenantA, RepoField, "Caf\u00e9 🔒", _t0.AddMinutes(7));
        promoted.IsSuccess.ShouldBeTrue();
        promoted.Status.ShouldBe(ConfidentialCorrelationStatus.MatchedPreviousKeyPromoted);
        promoted.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        promoted.AliasPromoted.ShouldBeTrue();
        promoted.MatchedKeyAliasId.ShouldBe("k1");
        promoted.ActiveKeyAliasId.ShouldBe("k2");
        promoted.CanonicalToken.ShouldBe(canonicalToken);

        IReadOnlyList<ConfidentialAliasLookupMatch> aliases = store.GetAliasesForCanonicalToken(
            TenantA,
            RepoField,
            canonicalToken,
            _t0.AddMinutes(7),
            out ConfidentialBindingLifecycleState? bindingState);
        bindingState.ShouldBe(ConfidentialBindingLifecycleState.Live);
        aliases.Count.ShouldBe(2);
        aliases.ShouldContain(a => a.KeyAliasId == "k1" && a.LookupToken == canonicalToken && a.CanonicalToken == canonicalToken);
        ConfidentialCorrelationToken expectedK2Lookup = ConfidentialValueTokenizer.Tokenize(TenantA, RepoField, "Caf\u00e9 🔒", key2);
        aliases.ShouldContain(a => a.KeyAliasId == "k2" && a.LookupToken == expectedK2Lookup && a.CanonicalToken == canonicalToken);

        // Subsequent correlation hits the active k2 alias directly without re-promoting.
        ConfidentialCorrelationResult afterPromotion = service.CorrelateOrMint(TenantA, RepoField, "Cafe\u0301 🔒", _t0.AddMinutes(8));
        afterPromotion.Status.ShouldBe(ConfidentialCorrelationStatus.MatchedActiveAlias);
        afterPromotion.AliasPromoted.ShouldBeFalse();
        afterPromotion.MatchedKeyAliasId.ShouldBe("k2");
        afterPromotion.CanonicalToken.ShouldBe(canonicalToken);
    }

    [Fact]
    public async Task ConcurrentOverlapPromotionIsIdempotentAndReturnsUnchangedCanonicalToken()
    {
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(10), _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationToken canonicalToken = service.CorrelateOrMint(TenantA, RepoField, "shared-repo", _t0).CanonicalToken!;
        service.RotateActiveKey(TenantA, "k2", CreateKey(11), _t0.AddMinutes(1));

        const int workers = 16;
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using ManualResetEventSlim gate = new(false);
        Task<ConfidentialCorrelationResult>[] tasks = [.. Enumerable.Range(0, workers).Select(_ => Task.Run(
            () =>
            {
                gate.Wait(cancellationToken);
                return service.CorrelateOrMint(TenantA, RepoField, "shared-repo", _t0.AddMinutes(2));
            },
            cancellationToken))];

        gate.Set();
        ConfidentialCorrelationResult[] results = await Task.WhenAll(tasks).ConfigureAwait(true);

        foreach (ConfidentialCorrelationResult result in results)
        {
            result.IsSuccess.ShouldBeTrue();
            result.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
            result.CanonicalToken.ShouldBe(canonicalToken);
            result.Status.ShouldBeOneOf(
                ConfidentialCorrelationStatus.MatchedPreviousKeyPromoted,
                ConfidentialCorrelationStatus.MatchedActiveAlias);
        }

        results.ShouldContain(r => r.Status == ConfidentialCorrelationStatus.MatchedPreviousKeyPromoted);
        store.GetAliasesForCanonicalToken(TenantA, RepoField, canonicalToken, _t0.AddMinutes(2), out _).Count.ShouldBe(2);
    }

    [Fact]
    public async Task AtomicActiveKeyRotationNeverExposesZeroOrTwoActiveKeysUnderConcurrency()
    {
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k0", CreateKey(20), _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationToken canonicalToken = service.CorrelateOrMint(TenantA, RepoField, "concurrent-value", _t0).CanonicalToken!;

        const int rotationCount = 24;
        CancellationToken testCancellationToken = TestContext.Current.CancellationToken;
        ConcurrentBag<int> observedActiveCounts = [];
        ConcurrentBag<ConfidentialCorrelationResult> observedCorrelations = [];
        TaskCompletionSource firstObservation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(testCancellationToken);

        Task[] readers = [.. Enumerable.Range(0, 6).Select(worker => Task.Run(
            () =>
            {
                int iteration = 0;
                while (!cts.IsCancellationRequested)
                {
                    DateTimeOffset now = _t0.AddSeconds(10 + iteration);
                    (_, _, _, int activeCount) = keyRing.GetEvaluationSnapshot(TenantA, now);
                    observedActiveCounts.Add(activeCount);

                    ConfidentialCorrelationResult correlated = (worker % 2 == 0)
                        ? service.CorrelateOrMint(TenantA, RepoField, "concurrent-value", now)
                        : service.CorrelateExisting(TenantA, RepoField, "concurrent-value", now);
                    observedCorrelations.Add(correlated);
                    firstObservation.TrySetResult();
                    iteration++;
                }
            },
            testCancellationToken))];

        try
        {
            // Let a reader observe the ring before rotation can complete.
            await Task.WhenAny(firstObservation.Task, Task.WhenAny(readers))
                .WaitAsync(testCancellationToken).ConfigureAwait(true);

            for (int i = 1; i <= rotationCount; i++)
            {
                service.RotateActiveKey(TenantA, $"k{i}", CreateKey((byte)(20 + i)), _t0.AddSeconds(i));
            }
        }
        finally
        {
            await cts.CancelAsync().ConfigureAwait(true);
            await Task.WhenAll(readers).ConfigureAwait(true);
        }

        observedActiveCounts.ShouldNotBeEmpty();
        observedActiveCounts.ShouldAllBe(count => count == 1);
        observedCorrelations.ShouldNotBeEmpty();
        observedCorrelations.ShouldAllBe(r => r.IsSuccess
            && r.DisclosureState == ConfidentialDisclosureState.Withheld
            && r.CanonicalToken == canonicalToken);
        keyRing.GetActiveKeyAliasId(TenantA, _t0.AddMinutes(5)).ShouldBe($"k{rotationCount}");
    }

    [Fact]
    public void KeyRingRejectsDuplicatePreviouslyClosedOrWrongSizeKeysWithoutMutatingRing()
    {
        byte[] key1 = CreateKey(31);
        byte[] key2 = CreateKey(32);
        byte[] key3 = CreateKey(33);
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", key1, _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        // Non-256-bit key rejected without mutating ring.
        Should.Throw<ArgumentException>(() => service.RotateActiveKey(TenantA, "k-short", new byte[31], _t0.AddMinutes(1)));
        Should.Throw<ArgumentException>(() => service.RotateActiveKey(TenantA, "k-long", new byte[33], _t0.AddMinutes(1)));
        Should.Throw<ArgumentException>(() => service.RotateActiveKey(TenantA, "k-empty", [], _t0.AddMinutes(1)));
        keyRing.GetActiveKeyAliasId(TenantA, _t0.AddMinutes(1)).ShouldBe("k1");

        // Duplicate active alias ID and duplicate active key bytes rejected without mutating ring.
        Should.Throw<InvalidOperationException>(() => service.RotateActiveKey(TenantA, "k1", key2, _t0.AddMinutes(1)));
        Should.Throw<InvalidOperationException>(() => service.RotateActiveKey(TenantA, "k2", key1, _t0.AddMinutes(1)));
        keyRing.GetActiveKeyAliasId(TenantA, _t0.AddMinutes(1)).ShouldBe("k1");
        keyRing.GetKeyState(TenantA, "k2", _t0.AddMinutes(1)).ShouldBeNull();

        // Rotate k1 -> k2, retire k1 cleanly (zeroizing k1 bytes), then verify k1 alias AND k1 bytes are still rejected.
        service.RotateActiveKey(TenantA, "k2", key2, _t0.AddMinutes(2));
        service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(3)).Status.ShouldBe(ConfidentialKeyRetirementStatus.Retired);
        keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue();

        Should.Throw<InvalidOperationException>(() => service.RotateActiveKey(TenantA, "k1", key3, _t0.AddMinutes(4)));
        Should.Throw<InvalidOperationException>(() => service.RotateActiveKey(TenantA, "k3", key1, _t0.AddMinutes(4)));
        keyRing.GetActiveKeyAliasId(TenantA, _t0.AddMinutes(4)).ShouldBe("k2");

        // Explicitly remove k2, rotate in k3, and verify removed k2 alias and bytes are rejected too.
        keyRing.RemoveKeyAlias(TenantA, "k2", _t0.AddMinutes(5)).ShouldBeTrue();
        keyRing.IsKeyMaterialZeroed(TenantA, "k2").ShouldBeTrue();
        service.RotateActiveKey(TenantA, "k3", key3, _t0.AddMinutes(6));
        Should.Throw<InvalidOperationException>(() => service.RotateActiveKey(TenantA, "k2", CreateKey(34), _t0.AddMinutes(7)));
        Should.Throw<InvalidOperationException>(() => service.RotateActiveKey(TenantA, "k4", key2, _t0.AddMinutes(7)));
        keyRing.GetActiveKeyAliasId(TenantA, _t0.AddMinutes(7)).ShouldBe("k3");
    }

    [Fact]
    public void GovernedRetirementBlocksUntilActiveAliasCoverageAndAllLeasesAndRetriesClose()
    {
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(40), _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationToken c1 = service.CorrelateOrMint(TenantA, RepoField, "live-one", _t0).CanonicalToken!;
        ConfidentialCorrelationToken c2 = service.CorrelateOrMint(TenantA, RepoField, "will-delete", _t0).CanonicalToken!;
        ConfidentialCorrelationToken c3 = service.CorrelateOrMint(
            TenantA,
            BranchField,
            "will-expire",
            _t0,
            bindingExpiresAt: _t0.AddMinutes(5)).CanonicalToken!;

        store.RegisterOpenWindow(TenantA, "k1", "lease-1", ConfidentialKeyWindowKind.Lease, _t0);
        store.RegisterOpenWindow(TenantA, "k1", "retry-1", ConfidentialKeyWindowKind.Retry, _t0, expiresAt: _t0.AddMinutes(20));

        service.RotateActiveKey(TenantA, "k2", CreateKey(41), _t0.AddMinutes(1));

        // Active key cannot retire.
        ConfidentialKeyRetirementResult activeRetire = service.TryRetireKeyAlias(TenantA, "k2", _t0.AddMinutes(2));
        activeRetire.Status.ShouldBe(ConfidentialKeyRetirementStatus.CannotRetireActiveKey);
        activeRetire.IsRetired.ShouldBeFalse();
        keyRing.IsKeyMaterialZeroed(TenantA, "k2").ShouldBeFalse();

        // Blocked by 3 uncovered live bindings; k1 stays Overlap and not zeroed.
        ConfidentialKeyRetirementResult blockedCoverage = service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(2));
        blockedCoverage.Status.ShouldBe(ConfidentialKeyRetirementStatus.IncompleteActiveAliasCoverage);
        blockedCoverage.UncoveredLiveBindingCount.ShouldBe(3);
        blockedCoverage.OpenLeaseCount.ShouldBe(1);
        blockedCoverage.OpenRetryCount.ShouldBe(1);
        keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(2)).ShouldBe(ConfidentialKeyAliasState.Overlap);
        keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeFalse();

        // Promote c1 to k2, delete c2, and advance past c3's binding expiration so all live bindings are covered.
        service.CorrelateExisting(TenantA, RepoField, "live-one", _t0.AddMinutes(3)).CanonicalToken.ShouldBe(c1);
        store.TrySetBindingState(TenantA, RepoField, c2, ConfidentialBindingLifecycleState.Deleted, _t0.AddMinutes(4)).ShouldBeTrue();
        c3.ShouldNotBeNull();

        // At t0+6m: c3 expired, c2 deleted, c1 covered -> blocked only by open lease + open retry.
        ConfidentialKeyRetirementResult blockedWindows = service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(6));
        blockedWindows.Status.ShouldBe(ConfidentialKeyRetirementStatus.OpenLeasesOrRetries);
        blockedWindows.UncoveredLiveBindingCount.ShouldBe(0);
        blockedWindows.OpenLeaseCount.ShouldBe(1);
        blockedWindows.OpenRetryCount.ShouldBe(1);
        keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(6)).ShouldBe(ConfidentialKeyAliasState.Overlap);
        keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeFalse();

        // Close lease; retry is still open until t0+20m.
        store.TryCloseWindow(TenantA, "k1", "lease-1", ConfidentialKeyWindowKind.Lease, _t0.AddMinutes(7)).ShouldBeTrue();
        ConfidentialKeyRetirementResult blockedRetry = service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(8));
        blockedRetry.Status.ShouldBe(ConfidentialKeyRetirementStatus.OpenLeasesOrRetries);
        blockedRetry.OpenLeaseCount.ShouldBe(0);
        blockedRetry.OpenRetryCount.ShouldBe(1);
        keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeFalse();

        // At t0+20m retry window closes by TTL -> retirement succeeds and zeroes k1 bytes.
        ConfidentialKeyRetirementResult retired = service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(20));
        retired.IsRetired.ShouldBeTrue();
        retired.Status.ShouldBe(ConfidentialKeyRetirementStatus.Retired);
        retired.UncoveredLiveBindingCount.ShouldBe(0);
        retired.OpenLeaseCount.ShouldBe(0);
        retired.OpenRetryCount.ShouldBe(0);
        keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(20)).ShouldBe(ConfidentialKeyAliasState.Retired);
        keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue();

        // Subsequent k2 correlation still returns immutable c1.
        ConfidentialCorrelationResult postRetire = service.CorrelateExisting(TenantA, RepoField, "live-one", _t0.AddMinutes(21));
        postRetire.Status.ShouldBe(ConfidentialCorrelationStatus.MatchedActiveAlias);
        postRetire.CanonicalToken.ShouldBe(c1);

        // Retiring already-retired key returns AlreadyClosed.
        service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(22)).Status.ShouldBe(ConfidentialKeyRetirementStatus.AlreadyClosed);
    }

    [Fact]
    public void ExpiredOrRemovedKeyAliasFailsSafelyWithWithheldAndBlocksDuplicateMinting()
    {
        const string sentinel = "pd8-expired-key-sentinel";
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(50), _t0, expiresAt: _t0.AddMinutes(10));
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationToken c1 = service.CorrelateOrMint(TenantA, RepoField, sentinel, _t0).CanonicalToken!;
        service.RotateActiveKey(TenantA, "k2", CreateKey(51), _t0.AddMinutes(5));

        // Before TTL expires, evaluating C1 without k2 promotion reports IncompleteCoverage + Withheld.
        ConfidentialCorrelationResult beforeExpiryEval = service.EvaluateCanonicalToken(TenantA, RepoField, c1, _t0.AddMinutes(6));
        beforeExpiryEval.Status.ShouldBe(ConfidentialCorrelationStatus.IncompleteCoverage);
        beforeExpiryEval.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        beforeExpiryEval.CanonicalToken.ShouldBe(c1);

        // At t0+10m, k1 expires by TTL while c1 still lacks k2 coverage.
        ConfidentialCorrelationResult correlateAfterExpiry = service.CorrelateOrMint(TenantA, RepoField, sentinel, _t0.AddMinutes(10));
        correlateAfterExpiry.IsSuccess.ShouldBeFalse();
        correlateAfterExpiry.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        correlateAfterExpiry.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        correlateAfterExpiry.CanonicalToken.ShouldBeNull();
        correlateAfterExpiry.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
        keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(10)).ShouldBe(ConfidentialKeyAliasState.Expired);
        keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue();

        // CorrelateExisting also fails safely with Withheld (never Absent!).
        ConfidentialCorrelationResult existingAfterExpiry = service.CorrelateExisting(TenantA, RepoField, sentinel, _t0.AddMinutes(11));
        existingAfterExpiry.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        existingAfterExpiry.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);

        // Canonical token evaluation fails safely with Withheld (never Absent!).
        ConfidentialCorrelationResult evalAfterExpiry = service.EvaluateCanonicalToken(TenantA, RepoField, c1, _t0.AddMinutes(11));
        evalAfterExpiry.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        evalAfterExpiry.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        evalAfterExpiry.CanonicalToken.ShouldBe(c1);

        // Verify no duplicate binding was minted under k2.
        ConfidentialRetirementCoverageSnapshot snapshot = store.GetRetirementCoverageSnapshot(TenantA, "k1", "k2", _t0.AddMinutes(11));
        snapshot.LiveBindingCount.ShouldBe(1);
        snapshot.UncoveredLiveBindingCount.ShouldBe(1);
    }

    [Fact]
    public void ExplicitlyRemovedKeyOrLookupAliasFailsSafelyWithWithheldAndZeroesKeyBytes()
    {
        const string sentinel = "pd8-removed-alias-sentinel";
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(55), _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationToken c1 = service.CorrelateOrMint(
            TenantA,
            RepoField,
            sentinel,
            _t0,
            aliasExpiresAt: _t0.AddMinutes(15)).CanonicalToken!;

        // Explicit lookup alias removal fails closed with Withheld and blocks duplicate minting.
        store.TryRemoveLookupAlias(TenantA, RepoField, "k1", c1, _t0.AddMinutes(1)).ShouldBeTrue();

        ConfidentialCorrelationResult mintAfterAliasRemoved = service.CorrelateOrMint(TenantA, RepoField, sentinel, _t0.AddMinutes(2));
        mintAfterAliasRemoved.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        mintAfterAliasRemoved.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        mintAfterAliasRemoved.CanonicalToken.ShouldBeNull();
        mintAfterAliasRemoved.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();

        ConfidentialCorrelationResult evalAfterAliasRemoved = service.EvaluateCanonicalToken(TenantA, RepoField, c1, _t0.AddMinutes(2));
        evalAfterAliasRemoved.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        evalAfterAliasRemoved.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        evalAfterAliasRemoved.CanonicalToken.ShouldBe(c1);

        // Explicit key removal zeroes key material immediately and fails closed with Withheld.
        keyRing.RemoveKeyAlias(TenantA, "k1", _t0.AddMinutes(3)).ShouldBeTrue();
        keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue();

        ConfidentialCorrelationResult afterKeyRemoved = service.CorrelateExisting(TenantA, RepoField, sentinel, _t0.AddMinutes(4));
        afterKeyRemoved.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        afterKeyRemoved.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        afterKeyRemoved.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
    }

    [Fact]
    public void AmbiguousMultiKeyMatchAndActiveAliasCollisionFailClosedAndRollBackWithoutPartialWrites()
    {
        byte[] key1 = CreateKey(60);
        byte[] key2 = CreateKey(61);
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", key1, _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        // Case 1: Ambiguity — presented value maps to two distinct live canonical tokens across k1 and k2.
        ConfidentialCorrelationToken c1 = service.CorrelateOrMint(TenantA, RepoField, "ambiguous-value", _t0).CanonicalToken!;
        service.RotateActiveKey(TenantA, "k2", key2, _t0.AddMinutes(1));

        ConfidentialCorrelationToken k2LookupForAmbiguous = ConfidentialValueTokenizer.Tokenize(TenantA, RepoField, "ambiguous-value", key2);
        store.TryMintBindingAndAlias(
            TenantA,
            RepoField,
            "k2",
            k2LookupForAmbiguous,
            new HashSet<string>(StringComparer.Ordinal) { "k1", "k2" },
            _t0.AddMinutes(2)).ShouldBe(ConfidentialAliasStoreCommitOutcome.Committed);

        ConfidentialCorrelationResult ambiguous = service.CorrelateOrMint(TenantA, RepoField, "ambiguous-value", _t0.AddMinutes(3));
        ambiguous.IsSuccess.ShouldBeFalse();
        ambiguous.Status.ShouldBe(ConfidentialCorrelationStatus.AmbiguousMatch);
        ambiguous.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        ambiguous.CanonicalToken.ShouldBeNull();
        // Verify c1 was not mutated with a k2 alias.
        store.GetAliasesForCanonicalToken(TenantA, RepoField, c1, _t0.AddMinutes(3), out _).Count.ShouldBe(1);

        // Case 2: Collision — value matches live binding C_other under k1, while (k2, T_k2) is already bound to a different token.
        ConfidentialCorrelationToken cBranch = service.CorrelateOrMint(TenantA, BranchField, "collision-value", _t0.AddMinutes(3)).CanonicalToken!;
        // Mint cBranch under k1 directly so k2 is active and (k2, T_k2) can be pre-occupied by a deleted binding cOther.
        using ConfidentialTenantKeyRing collisionRing = new();
        collisionRing.RegisterInitialActiveKey(TenantA, "k1", key1, _t0);
        InMemoryConfidentialAliasStore collisionStore = new();
        ConfidentialAliasCorrelationService collisionService = new(collisionRing, collisionStore);

        ConfidentialCorrelationToken cOriginal = collisionService.CorrelateOrMint(TenantA, BranchField, "collision-value", _t0).CanonicalToken!;
        collisionService.RotateActiveKey(TenantA, "k2", key2, _t0.AddMinutes(1));

        ConfidentialCorrelationToken k2LookupForCollision = ConfidentialValueTokenizer.Tokenize(TenantA, BranchField, "collision-value", key2);
        ConfidentialCorrelationToken cOther = ConfidentialValueTokenizer.Tokenize(TenantA, BranchField, "different-value", key1);
        collisionStore.TryMintBindingAndAlias(
            TenantA,
            BranchField,
            "k1",
            cOther,
            new HashSet<string>(StringComparer.Ordinal) { "k1", "k2" },
            _t0.AddMinutes(1)).ShouldBe(ConfidentialAliasStoreCommitOutcome.Committed);
        collisionStore.TryPromoteActiveAlias(
            TenantA,
            BranchField,
            "k2",
            k2LookupForCollision,
            cOther,
            _t0.AddMinutes(2)).ShouldBe(ConfidentialAliasStoreCommitOutcome.Committed);
        collisionStore.TrySetBindingState(
            TenantA,
            BranchField,
            cOther,
            ConfidentialBindingLifecycleState.Deleted,
            _t0.AddMinutes(2)).ShouldBeTrue();

        // Store-level direct collision also rolls back with zero partial writes.
        collisionStore.TryPromoteActiveAlias(
            TenantA,
            BranchField,
            "k2",
            k2LookupForCollision,
            cOriginal,
            _t0.AddMinutes(3)).ShouldBe(ConfidentialAliasStoreCommitOutcome.AliasCollision);

        ConfidentialCorrelationResult collision = collisionService.CorrelateOrMint(TenantA, BranchField, "collision-value", _t0.AddMinutes(3));
        collision.IsSuccess.ShouldBeFalse();
        collision.Status.ShouldBe(ConfidentialCorrelationStatus.AliasCollision);
        collision.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        collision.CanonicalToken.ShouldBeNull();

        // Confirm zero partial writes: cOriginal still only has its k1 alias, and (k2, T_k2) still belongs exclusively to cOther.
        collisionStore.GetAliasesForCanonicalToken(TenantA, BranchField, cOriginal, _t0.AddMinutes(3), out _).Count.ShouldBe(1);
        IReadOnlyList<ConfidentialAliasLookupMatch> k2Matches = collisionStore.FindLookupMatches(
            TenantA,
            BranchField,
            [("k2", k2LookupForCollision)],
            _t0.AddMinutes(3));
        k2Matches.Count.ShouldBe(1);
        k2Matches[0].CanonicalToken.ShouldBe(cOther);
        cBranch.ShouldNotBeNull();
    }

    [Fact]
    public void TenantAndFieldIsolationStoreSeamAndNonDisclosingDiagnosticsHold()
    {
        const string sentinel = "pd8-isolation-sentinel-secret";
        byte[] keyA = CreateKey(70);
        byte[] keyB = CreateKey(71);
        string keyAHex = Convert.ToHexStringLower(keyA);

        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", keyA, _t0);
        keyRing.RegisterInitialActiveKey(TenantB, "k1", keyB, _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationResult aRepo = service.CorrelateOrMint(TenantA, RepoField, sentinel, _t0);
        ConfidentialCorrelationResult aBranch = service.CorrelateOrMint(TenantA, BranchField, sentinel, _t0);
        ConfidentialCorrelationResult bRepo = service.CorrelateOrMint(TenantB, RepoField, sentinel, _t0);

        aRepo.CanonicalToken.ShouldNotBe(aBranch.CanonicalToken);
        aRepo.CanonicalToken.ShouldNotBe(bRepo.CanonicalToken);
        aBranch.CanonicalToken.ShouldNotBe(bRepo.CanonicalToken);

        // Ordinal case-sensitivity: Tenant-a is distinct from tenant-a.
        service.CorrelateExisting("Tenant-a", RepoField, sentinel, _t0).Status.ShouldBe(ConfidentialCorrelationStatus.NoActiveKey);

        // Rotating and retiring TenantA's key has zero effect on TenantB.
        service.RotateActiveKey(TenantA, "k2", CreateKey(72), _t0.AddMinutes(1));
        service.CorrelateExisting(TenantA, RepoField, sentinel, _t0.AddMinutes(2)).CanonicalToken.ShouldBe(aRepo.CanonicalToken);
        service.CorrelateExisting(TenantA, BranchField, sentinel, _t0.AddMinutes(2)).CanonicalToken.ShouldBe(aBranch.CanonicalToken);
        service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(3)).IsRetired.ShouldBeTrue();

        keyRing.GetKeyState(TenantB, "k1", _t0.AddMinutes(3)).ShouldBe(ConfidentialKeyAliasState.Active);
        keyRing.IsKeyMaterialZeroed(TenantB, "k1").ShouldBeFalse();
        service.CorrelateExisting(TenantB, RepoField, sentinel, _t0.AddMinutes(3)).CanonicalToken.ShouldBe(bRepo.CanonicalToken);

        // Verify IConfidentialAliasStore interface accepts zero raw key byte buffers or cleartext value parameters.
        foreach (MethodInfo method in typeof(IConfidentialAliasStore).GetMethods())
        {
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                parameter.ParameterType.ShouldNotBe(typeof(byte[]));
                parameter.ParameterType.ShouldNotBe(typeof(ReadOnlySpan<byte>));
                parameter.ParameterType.ShouldNotBe(typeof(ReadOnlyMemory<byte>));
                parameter.Name!.Contains("value", StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
                parameter.Name.Contains("cleartext", StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
                parameter.Name.Contains("secret", StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
            }
        }

        // Verify disclosure enum distinctness and fail-closed default.
        default(ConfidentialDisclosureState).ShouldBe(ConfidentialDisclosureState.Withheld);
        new[]
        {
            ConfidentialDisclosureState.Withheld,
            ConfidentialDisclosureState.Redacted,
            ConfidentialDisclosureState.Unavailable,
            ConfidentialDisclosureState.Absent,
        }.Distinct().Count().ShouldBe(4);

        // Verify non-disclosing ToString() across all types.
        ConfidentialRetirementCoverageSnapshot snapshot = store.GetRetirementCoverageSnapshot(TenantA, "k1", "k2", _t0.AddMinutes(3));
        ConfidentialKeyRetirementResult retirement = service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(4));
        ConfidentialAliasLookupMatch match = store.GetAliasesForCanonicalToken(TenantA, RepoField, aRepo.CanonicalToken!, _t0.AddMinutes(4), out _)[0];

        foreach (string diagnostic in new[]
        {
            aRepo.ToString(),
            aRepo.CanonicalToken!.ToString(),
            retirement.ToString(),
            snapshot.ToString(),
            match.ToString(),
            keyRing.ToString(),
            store.ToString(),
            service.ToString(),
        })
        {
            diagnostic.Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
            diagnostic.Contains(keyAHex, StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
            diagnostic.Contains(aRepo.CanonicalToken!.Value, StringComparison.Ordinal).ShouldBeFalse();
        }

        // Disposing the key ring zeroes all remaining active/overlap key buffers across tenants.
        keyRing.Dispose();
        keyRing.IsKeyMaterialZeroed(TenantA, "k2").ShouldBeTrue();
        keyRing.IsKeyMaterialZeroed(TenantB, "k1").ShouldBeTrue();
    }

    [Fact]
    public void LookupAliasTtlExpirationFailsSafelyWithWithheldAndBlocksDuplicateMinting()
    {
        const string sentinel = "pd8-lookup-ttl-sentinel";
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(80), _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationToken c1 = service.CorrelateOrMint(
            TenantA,
            RepoField,
            sentinel,
            _t0,
            aliasExpiresAt: _t0.AddMinutes(5)).CanonicalToken!;

        // Before TTL expires, correlation and evaluation succeed.
        service.CorrelateExisting(TenantA, RepoField, sentinel, _t0.AddMinutes(4)).Status.ShouldBe(ConfidentialCorrelationStatus.MatchedActiveAlias);
        service.EvaluateCanonicalToken(TenantA, RepoField, c1, _t0.AddMinutes(4)).Status.ShouldBe(ConfidentialCorrelationStatus.MatchedActiveAlias);

        // At TTL expiration, both correlation and canonical-token evaluation fail closed with Withheld and block duplicate minting.
        ConfidentialCorrelationResult mintAfterTtl = service.CorrelateOrMint(TenantA, RepoField, sentinel, _t0.AddMinutes(5));
        mintAfterTtl.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        mintAfterTtl.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        mintAfterTtl.CanonicalToken.ShouldBeNull();
        mintAfterTtl.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();

        ConfidentialCorrelationResult evalAfterTtl = service.EvaluateCanonicalToken(TenantA, RepoField, c1, _t0.AddMinutes(5));
        evalAfterTtl.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        evalAfterTtl.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        evalAfterTtl.CanonicalToken.ShouldBe(c1);
    }

    [Fact]
    public async Task ConcurrentMintAndRotationOfNewValueNeverSplitsCanonicalIdentity()
    {
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(90), _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using ManualResetEventSlim gate = new(false);

        Task<ConfidentialCorrelationResult>[] minters = [.. Enumerable.Range(0, 12).Select(index => Task.Run(
            () =>
            {
                gate.Wait(cancellationToken);
                return service.CorrelateOrMint(TenantA, RepoField, "race-new-value", _t0.AddSeconds(1 + index));
            },
            cancellationToken))];

        Task rotator = Task.Run(
            () =>
            {
                gate.Wait(cancellationToken);
                service.RotateActiveKey(TenantA, "k2", CreateKey(91), _t0.AddSeconds(2));
            },
            cancellationToken);

        gate.Set();
        await rotator.ConfigureAwait(true);
        ConfidentialCorrelationResult[] results = await Task.WhenAll(minters).ConfigureAwait(true);

        results.ShouldAllBe(r => r.IsSuccess && r.DisclosureState == ConfidentialDisclosureState.Withheld && r.CanonicalToken != null);
        results.Select(r => r.CanonicalToken!.Value).Distinct(StringComparer.Ordinal).Count().ShouldBe(1);

        // Subsequent correlation under k2 resolves cleanly with zero ambiguity.
        ConfidentialCorrelationResult afterRace = service.CorrelateExisting(TenantA, RepoField, "race-new-value", _t0.AddMinutes(1));
        afterRace.IsSuccess.ShouldBeTrue();
        afterRace.CanonicalToken.ShouldBe(results[0].CanonicalToken);
    }

    [Fact]
    public void ExpiredAndDeletedBindingsFailClosedAsAliasExpiredOrRemovedWithAndWithoutPromotion()
    {
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(100), _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        // 1. Unpromoted active-key binding deleted -> AliasExpiredOrRemoved + Withheld.
        ConfidentialCorrelationToken activeDeleted = service.CorrelateOrMint(TenantA, RepoField, "active-deleted", _t0).CanonicalToken!;
        store.TrySetBindingState(TenantA, RepoField, activeDeleted, ConfidentialBindingLifecycleState.Deleted, _t0.AddMinutes(1)).ShouldBeTrue();

        ConfidentialCorrelationResult activeDeletedResult = service.CorrelateOrMint(TenantA, RepoField, "active-deleted", _t0.AddMinutes(2));
        activeDeletedResult.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
        activeDeletedResult.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        activeDeletedResult.CanonicalToken.ShouldBeNull();

        // 2. Mint two bindings under k1 (one promoted after rotation, one unpromoted overlap), then rotate k1 -> k2.
        ConfidentialCorrelationToken promotedDeleted = service.CorrelateOrMint(TenantA, BranchField, "promoted-deleted", _t0).CanonicalToken!;
        ConfidentialCorrelationToken promotedExpired = service.CorrelateOrMint(
            TenantA,
            BranchField,
            "promoted-expired",
            _t0,
            bindingExpiresAt: _t0.AddMinutes(10)).CanonicalToken!;
        ConfidentialCorrelationToken unpromotedDeleted = service.CorrelateOrMint(TenantA, BranchField, "unpromoted-deleted", _t0).CanonicalToken!;
        ConfidentialCorrelationToken unpromotedExpired = service.CorrelateOrMint(
            TenantA,
            BranchField,
            "unpromoted-expired",
            _t0,
            bindingExpiresAt: _t0.AddMinutes(10)).CanonicalToken!;

        service.RotateActiveKey(TenantA, "k2", CreateKey(101), _t0.AddMinutes(3));

        // Promote two of them to k2 so their active-key lookup token T_k2 differs from canonical token C1.
        service.CorrelateExisting(TenantA, BranchField, "promoted-deleted", _t0.AddMinutes(4)).CanonicalToken.ShouldBe(promotedDeleted);
        service.CorrelateExisting(TenantA, BranchField, "promoted-expired", _t0.AddMinutes(4)).CanonicalToken.ShouldBe(promotedExpired);

        store.TrySetBindingState(TenantA, BranchField, promotedDeleted, ConfidentialBindingLifecycleState.Deleted, _t0.AddMinutes(5)).ShouldBeTrue();
        store.TrySetBindingState(TenantA, BranchField, unpromotedDeleted, ConfidentialBindingLifecycleState.Deleted, _t0.AddMinutes(5)).ShouldBeTrue();
        unpromotedExpired.ShouldNotBeNull();

        // Both promoted and unpromoted deleted bindings must fail closed as AliasExpiredOrRemoved (never AliasCollision or NotFound).
        foreach (string deletedValue in new[] { "promoted-deleted", "unpromoted-deleted" })
        {
            ConfidentialCorrelationResult mintRes = service.CorrelateOrMint(TenantA, BranchField, deletedValue, _t0.AddMinutes(6));
            mintRes.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
            mintRes.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);

            ConfidentialCorrelationResult existingRes = service.CorrelateExisting(TenantA, BranchField, deletedValue, _t0.AddMinutes(6));
            existingRes.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
            existingRes.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        }

        // At t0+10m both promoted and unpromoted TTL-expired bindings must fail closed as AliasExpiredOrRemoved.
        foreach (string expiredValue in new[] { "promoted-expired", "unpromoted-expired" })
        {
            ConfidentialCorrelationResult mintRes = service.CorrelateOrMint(TenantA, BranchField, expiredValue, _t0.AddMinutes(10));
            mintRes.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
            mintRes.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);

            ConfidentialCorrelationResult existingRes = service.CorrelateExisting(TenantA, BranchField, expiredValue, _t0.AddMinutes(10));
            existingRes.Status.ShouldBe(ConfidentialCorrelationStatus.AliasExpiredOrRemoved);
            existingRes.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        }
    }

    [Fact]
    public async Task DirectKeyRingMutationsStaySynchronizedWithCorrelationAndRetirementGating()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // 1. Direct keyRing.RotateActiveKey racing with service.CorrelateOrMint cannot split canonical identity.
        for (int trial = 0; trial < 8; trial++)
        {
            using ConfidentialTenantKeyRing keyRing = new();
            keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey((byte)(110 + trial)), _t0);
            InMemoryConfidentialAliasStore store = new();
            ConfidentialAliasCorrelationService service = new(keyRing, store);

            using ManualResetEventSlim gate = new(false);
            Task<ConfidentialCorrelationResult>[] minters = [.. Enumerable.Range(0, 8).Select(index => Task.Run(
                () =>
                {
                    gate.Wait(cancellationToken);
                    return service.CorrelateOrMint(TenantA, RepoField, "direct-rotate-race", _t0.AddSeconds(1 + index));
                },
                cancellationToken))];

            Task directRotator = Task.Run(
                () =>
                {
                    gate.Wait(cancellationToken);
                    keyRing.RotateActiveKey(TenantA, "k2", CreateKey((byte)(120 + trial)), _t0.AddSeconds(2));
                },
                cancellationToken);

            gate.Set();
            await directRotator.ConfigureAwait(true);
            ConfidentialCorrelationResult[] results = await Task.WhenAll(minters).ConfigureAwait(true);

            results.ShouldAllBe(r => r.IsSuccess && r.DisclosureState == ConfidentialDisclosureState.Withheld && r.CanonicalToken != null);
            results.Select(r => r.CanonicalToken!.Value).Distinct(StringComparer.Ordinal).Count().ShouldBe(1);
        }

        // 2. Direct keyRing.RemoveKeyAlias racing with service.TryRetireKeyAlias never overwrites Removed with Retired.
        for (int trial = 0; trial < 8; trial++)
        {
            using ConfidentialTenantKeyRing keyRing = new();
            keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey((byte)(130 + trial)), _t0);
            keyRing.RotateActiveKey(TenantA, "k2", CreateKey((byte)(140 + trial)), _t0.AddMinutes(1));
            InMemoryConfidentialAliasStore store = new();
            ConfidentialAliasCorrelationService service = new(keyRing, store);

            using ManualResetEventSlim gate = new(false);
            Task<ConfidentialKeyRetirementResult> retireTask = Task.Run(
                () =>
                {
                    gate.Wait(cancellationToken);
                    return service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(2));
                },
                cancellationToken);

            Task<bool> removeTask = Task.Run(
                () =>
                {
                    gate.Wait(cancellationToken);
                    return keyRing.RemoveKeyAlias(TenantA, "k1", _t0.AddMinutes(2));
                },
                cancellationToken);

            gate.Set();
            ConfidentialKeyRetirementResult retireResult = await retireTask.ConfigureAwait(true);
            bool removed = await removeTask.ConfigureAwait(true);

            ConfidentialKeyAliasState? finalState = keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(2));
            if (retireResult.Status == ConfidentialKeyRetirementStatus.Retired)
            {
                removed.ShouldBeFalse();
                finalState.ShouldBe(ConfidentialKeyAliasState.Retired);
            }
            else
            {
                removed.ShouldBeTrue();
                retireResult.Status.ShouldBe(ConfidentialKeyRetirementStatus.AlreadyClosed);
                finalState.ShouldBe(ConfidentialKeyAliasState.Removed);
            }

            keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue();
        }
    }

    [Fact]
    public void KeyStateTransitionsGuardMarkRetiredAndReturnTransitionStatusOnExpireAndRemove()
    {
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(150), _t0, expiresAt: _t0.AddMinutes(10));
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        // Active key cannot be marked retired directly.
        keyRing.TryMarkKeyRetired(TenantA, "k1", _t0.AddMinutes(1)).ShouldBeFalse();
        keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(1)).ShouldBe(ConfidentialKeyAliasState.Active);

        // Rotate k1 -> k2 -> k3 -> k4 so we have multiple overlap keys to test each closed state.
        service.RotateActiveKey(TenantA, "k2", CreateKey(151), _t0.AddMinutes(2));
        service.RotateActiveKey(TenantA, "k3", CreateKey(152), _t0.AddMinutes(3));
        service.RotateActiveKey(TenantA, "k4", CreateKey(153), _t0.AddMinutes(4));

        // 1. Retire k2 cleanly -> ExpireKeyAlias and RemoveKeyAlias return false and preserve Retired state.
        service.TryRetireKeyAlias(TenantA, "k2", _t0.AddMinutes(5)).Status.ShouldBe(ConfidentialKeyRetirementStatus.Retired);
        service.ExpireKeyAlias(TenantA, "k2", _t0.AddMinutes(6)).ShouldBeFalse();
        service.RemoveKeyAlias(TenantA, "k2", _t0.AddMinutes(6)).ShouldBeFalse();
        keyRing.TryMarkKeyRetired(TenantA, "k2", _t0.AddMinutes(6)).ShouldBeFalse();
        keyRing.GetKeyState(TenantA, "k2", _t0.AddMinutes(6)).ShouldBe(ConfidentialKeyAliasState.Retired);

        // 2. Remove k3 explicitly -> RemoveKeyAlias returns true once, false thereafter; TryMarkKeyRetired refuses to overwrite Removed.
        service.RemoveKeyAlias(TenantA, "k3", _t0.AddMinutes(5)).ShouldBeTrue();
        service.RemoveKeyAlias(TenantA, "k3", _t0.AddMinutes(6)).ShouldBeFalse();
        service.ExpireKeyAlias(TenantA, "k3", _t0.AddMinutes(6)).ShouldBeFalse();
        keyRing.TryMarkKeyRetired(TenantA, "k3", _t0.AddMinutes(6)).ShouldBeFalse();
        service.TryRetireKeyAlias(TenantA, "k3", _t0.AddMinutes(6)).Status.ShouldBe(ConfidentialKeyRetirementStatus.AlreadyClosed);
        keyRing.GetKeyState(TenantA, "k3", _t0.AddMinutes(6)).ShouldBe(ConfidentialKeyAliasState.Removed);

        // 3. Expire k1 via ExpireKeysAsOf -> TryMarkKeyRetired refuses to overwrite Expired; TryRetireKeyAlias returns AlreadyClosed and preserves Expired.
        service.ExpireKeysAsOf(TenantA, _t0.AddMinutes(10)).ShouldBe(1);
        service.ExpireKeyAlias(TenantA, "k1", _t0.AddMinutes(11)).ShouldBeFalse();
        keyRing.TryMarkKeyRetired(TenantA, "k1", _t0.AddMinutes(11)).ShouldBeFalse();
        service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(11)).Status.ShouldBe(ConfidentialKeyRetirementStatus.AlreadyClosed);
        keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(11)).ShouldBe(ConfidentialKeyAliasState.Expired);
    }

    [Fact]
    public void MalformedUtf16TenantIdFailsWithoutEchoingTenantOrMutatingRing()
    {
        const string sentinel = "pd8-malformed-tenant-sentinel";
        string malformedTenant = sentinel + (char)0xd800;

        using ConfidentialTenantKeyRing keyRing = new();
        ArgumentException ringError = Should.Throw<ArgumentException>(
            () => keyRing.RegisterInitialActiveKey(malformedTenant, "k1", CreateKey(160), _t0));
        ringError.ParamName.ShouldBe("tenantId");
        ringError.InnerException.ShouldBeNull();
        ringError.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
        keyRing.GetActiveKeyAliasId(malformedTenant, _t0).ShouldBeNull();

        ArgumentException materialError = Should.Throw<ArgumentException>(
            () => new ConfidentialTenantKeyMaterial(malformedTenant, "k1", CreateKey(160), _t0));
        materialError.ParamName.ShouldBe("tenantId");
        materialError.InnerException.ShouldBeNull();
        materialError.ToString().Contains(sentinel, StringComparison.Ordinal).ShouldBeFalse();
    }

    [Fact]
    public void RegisterInitialActiveKeyRefreshesExpiredActiveKeyWithoutPriorReadSweep()
    {
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(170), _t0, expiresAt: _t0.AddMinutes(10));

        // Before TTL expiration, registering another initial active key is rejected.
        Should.Throw<InvalidOperationException>(
            () => keyRing.RegisterInitialActiveKey(TenantA, "k2", CreateKey(171), _t0.AddMinutes(9)));

        // At TTL expiration with NO prior read or sweep, RegisterInitialActiveKey refreshes k1 to Expired and installs k2.
        keyRing.RegisterInitialActiveKey(TenantA, "k2", CreateKey(171), _t0.AddMinutes(10));
        keyRing.GetKeyState(TenantA, "k1", _t0.AddMinutes(10)).ShouldBe(ConfidentialKeyAliasState.Expired);
        keyRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue();
        keyRing.GetActiveKeyAliasId(TenantA, _t0.AddMinutes(10)).ShouldBe("k2");
    }

    [Fact]
    public void TrySetBindingStateRejectsUndefinedEnumValueAndPreservesLiveBinding()
    {
        using ConfidentialTenantKeyRing keyRing = new();
        keyRing.RegisterInitialActiveKey(TenantA, "k1", CreateKey(180), _t0);
        InMemoryConfidentialAliasStore store = new();
        ConfidentialAliasCorrelationService service = new(keyRing, store);

        ConfidentialCorrelationToken c1 = service.CorrelateOrMint(TenantA, RepoField, "live-binding", _t0).CanonicalToken!;

        ArgumentOutOfRangeException error = Should.Throw<ArgumentOutOfRangeException>(
            () => store.TrySetBindingState(TenantA, RepoField, c1, (ConfidentialBindingLifecycleState)999, _t0.AddMinutes(1)));
        error.ParamName.ShouldBe("newState");

        // Binding must remain Live and continue blocking retirement until covered.
        service.RotateActiveKey(TenantA, "k2", CreateKey(181), _t0.AddMinutes(2));
        ConfidentialKeyRetirementResult retirement = service.TryRetireKeyAlias(TenantA, "k1", _t0.AddMinutes(3));
        retirement.Status.ShouldBe(ConfidentialKeyRetirementStatus.IncompleteActiveAliasCoverage);
        retirement.UncoveredLiveBindingCount.ShouldBe(1);
    }

    private static byte[] CreateKey(byte seed)
        => [.. Enumerable.Range(0, 32).Select(index => (byte)((seed * 31) + index))];
}

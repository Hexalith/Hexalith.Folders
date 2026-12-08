using System.Globalization;
using System.Text.Json;

using Hexalith.EventStore.Client.Projections;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;

using Microsoft.Extensions.Configuration;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

/// <summary>
/// Story 12.7-D — proves <see cref="EventStoreConfidentialAliasStore"/> persists token-only alias state
/// under tenant-prefixed keys (<c>{tenantId}:folders:confidential:aliases</c>), survives simulated
/// process restarts with key rotation overlap promotion and operational windows intact, never persists
/// cleartext or raw key bytes, and proves <see cref="ConfigurationConfidentialTenantKeyLoader"/> fails
/// closed on missing/invalid/system-tenant key configuration.
/// </summary>
public sealed class EventStoreConfidentialAliasStoreTests
{
    private const string TenantA = "tenant-a";
    private const string TenantB = "tenant-b";
    private const string RepoSentinel = "synthetic-repository-name";
    private const string BranchSentinel = "synthetic/task-branch";
    private const string PathSentinel = "synthetic/workspace/path-metadata-only.txt";

    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DurableAliasStoreSurvivesSimulatedProcessRestartWithZeroCleartextAndZeroKeyBytes()
    {
        byte[] key1 = CreateKey(11);
        byte[] key2 = CreateKey(22);
        string key1Base64 = Convert.ToBase64String(key1);
        string key2Hex = Convert.ToHexStringLower(key2);

        InMemoryReadModelStoreStub backingStore = new();

        // Process 1: mint under key1, rotate to key2 with overlap, record operational window and binding state.
        ConfidentialCorrelationToken canonicalRepoToken;
        ConfidentialCorrelationToken canonicalBranchToken;
        {
            IConfiguration config1 = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1",
                    ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = key1Base64,
                })
                .Build();

            using ConfidentialTenantKeyRing keyRing1 = new();
            ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(config1, keyRing1, TenantA, T0).ShouldBeTrue();

            EventStoreConfidentialAliasStore store1 = new(backingStore);
            ConfidentialAliasCorrelationService service1 = new(keyRing1, store1);

            ConfidentialCorrelationResult repoMinted = service1.CorrelateOrMint(
                TenantA,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                RepoSentinel,
                T0);
            repoMinted.IsSuccess.ShouldBeTrue();
            canonicalRepoToken = repoMinted.CanonicalToken!;

            ConfidentialCorrelationResult branchMinted = service1.CorrelateOrMint(
                TenantA,
                ConfidentialOperationalFieldCatalog.BranchRef,
                BranchSentinel,
                T0);
            branchMinted.IsSuccess.ShouldBeTrue();
            canonicalBranchToken = branchMinted.CanonicalToken!;

            store1.RegisterOpenWindow(
                TenantA,
                "k1",
                "ws-lease-1",
                ConfidentialKeyWindowKind.Lease,
                T0,
                T0.AddMinutes(30));

            // Verify tenant-prefixed durable storage key (never system or unprefixed).
            backingStore.Keys.ShouldHaveSingleItem()
                .ShouldBe($"{EventStoreConfidentialAliasStore.DefaultStateStoreName}:{TenantA}:folders:confidential:aliases");
        }

        // Inspect raw persisted JSON in backing store: zero cleartext sentinels and zero raw key encodings.
        string rawPersistedJson = backingStore.ReadRawJson(
            EventStoreConfidentialAliasStore.DefaultStateStoreName,
            EventStoreConfidentialAliasStore.BuildReadModelKey(TenantA));
        rawPersistedJson.ShouldContain(canonicalRepoToken.Value);
        rawPersistedJson.ShouldContain(canonicalBranchToken.Value);
        rawPersistedJson.ShouldNotContain(RepoSentinel);
        rawPersistedJson.ShouldNotContain(BranchSentinel);
        rawPersistedJson.ShouldNotContain(key1Base64);
        rawPersistedJson.ShouldNotContain(Convert.ToHexStringLower(key1));

        // Process 2 (simulated restart): fresh key ring (with key2 active + key1 overlap) and fresh EventStoreConfidentialAliasStore over same backing store.
        {
            IConfiguration config2 = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"] = "k1",
                    ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = key1Base64,
                    ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = "false",
                    ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:ExpiresAt"] = T0.AddHours(2).ToString("O", CultureInfo.InvariantCulture),
                    ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyAliasId"] = "k2",
                    ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyHex"] = key2Hex,
                    ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:IsActive"] = "true",
                })
                .Build();

            using ConfidentialTenantKeyRing keyRing2 = new();
            ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(config2, keyRing2, TenantA, T0.AddMinutes(5)).ShouldBeTrue();

            EventStoreConfidentialAliasStore store2 = new(backingStore);
            ConfidentialAliasCorrelationService service2 = new(keyRing2, store2);

            // Correlate via key1 overlap -> promotes active alias under k2 while preserving exact canonical token!
            ConfidentialCorrelationResult promoted = service2.CorrelateOrMint(
                TenantA,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                RepoSentinel,
                T0.AddMinutes(10));
            promoted.IsSuccess.ShouldBeTrue();
            promoted.Status.ShouldBe(ConfidentialCorrelationStatus.MatchedPreviousKeyPromoted);
            promoted.AliasPromoted.ShouldBeTrue();
            promoted.CanonicalToken.ShouldBe(canonicalRepoToken);
            promoted.ActiveKeyAliasId.ShouldBe("k2");

            // EvaluateCanonicalToken preserves immutable canonical token for active-covered repo token without double-tokenization.
            ConfidentialCorrelationResult verified = service2.EvaluateCanonicalToken(
                TenantA,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                canonicalRepoToken,
                T0.AddMinutes(10));
            verified.IsSuccess.ShouldBeTrue();
            verified.CanonicalToken.ShouldBe(canonicalRepoToken);

            // Unpromoted branch token (still only covered by overlap key k1) fails closed as IncompleteCoverage / Withheld.
            ConfidentialCorrelationResult unpromotedBranch = service2.EvaluateCanonicalToken(
                TenantA,
                ConfidentialOperationalFieldCatalog.BranchRef,
                canonicalBranchToken,
                T0.AddMinutes(10));
            unpromotedBranch.IsSuccess.ShouldBeFalse();
            unpromotedBranch.Status.ShouldBe(ConfidentialCorrelationStatus.IncompleteCoverage);
            unpromotedBranch.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);

            // Active operational window survived restart and blocks premature key retirement!
            store2.GetRetirementCoverageSnapshot(TenantA, "k1", "k2", T0.AddMinutes(15)).OpenLeaseCount.ShouldBe(1);
            store2.GetRetirementCoverageSnapshot(TenantA, "k1", "k2", T0.AddMinutes(35)).OpenLeaseCount.ShouldBe(0);
        }

        // Process 3 (after overlap expiry): promoted k2 alias still resolves without k1!
        {
            IConfiguration config3 = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k2",
                    ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyHex"] = key2Hex,
                })
                .Build();

            using ConfidentialTenantKeyRing keyRing3 = new();
            ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(config3, keyRing3, TenantA, T0.AddHours(3)).ShouldBeTrue();

            EventStoreConfidentialAliasStore store3 = new(backingStore);
            ConfidentialAliasCorrelationService service3 = new(keyRing3, store3);

            ConfidentialCorrelationResult postOverlap = service3.CorrelateOrMint(
                TenantA,
                ConfidentialOperationalFieldCatalog.RepositoryName,
                RepoSentinel,
                T0.AddHours(3));
            postOverlap.IsSuccess.ShouldBeTrue();
            postOverlap.Status.ShouldBe(ConfidentialCorrelationStatus.MatchedActiveAlias);
            postOverlap.CanonicalToken.ShouldBe(canonicalRepoToken);

            // Unpromoted branch token fails closed as Withheld after k1 is removed (never Absent).
            ConfidentialCorrelationResult expiredBranch = service3.EvaluateCanonicalToken(
                TenantA,
                ConfidentialOperationalFieldCatalog.BranchRef,
                canonicalBranchToken,
                T0.AddHours(3));
            expiredBranch.IsSuccess.ShouldBeFalse();
            expiredBranch.DisclosureState.ShouldBe(ConfidentialDisclosureState.Withheld);
        }
    }

    [Fact]
    public void ConfigurationKeyLoaderFailsClosedOnSystemTenantMissingOrMalformedKeys()
    {
        using ConfidentialTenantKeyRing keyRing = new();

        IConfiguration emptyConfig = new ConfigurationBuilder().Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(emptyConfig, keyRing, TenantA, T0).ShouldBeFalse();

        // System tenant is rejected even if configured with a valid 256-bit key.
        string validBase64 = Convert.ToBase64String(CreateKey(5));
        IConfiguration systemConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:system:ActiveKeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:system:ActiveKeyBase64"] = validBase64,
            })
            .Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(systemConfig, keyRing, "system", T0).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => EventStoreConfidentialAliasStore.BuildReadModelKey("system"));

        // Non-256-bit key fails closed.
        IConfiguration shortKeyConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-b:ActiveKeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:tenant-b:ActiveKeyBase64"] = Convert.ToBase64String(new byte[16]),
            })
            .Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(shortKeyConfig, keyRing, TenantB, T0).ShouldBeFalse();

        // Malformed base64 fails closed without throwing.
        IConfiguration badBase64Config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-b:ActiveKeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:tenant-b:ActiveKeyBase64"] = "%%%not-valid-base64%%%",
            })
            .Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(badBase64Config, keyRing, TenantB, T0).ShouldBeFalse();

        // Multiple active keys for same tenant fail closed.
        IConfiguration twoActiveConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-b:Keys:0:KeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:tenant-b:Keys:0:KeyBase64"] = validBase64,
                ["Folders:Confidentiality:Tenants:tenant-b:Keys:0:IsActive"] = "true",
                ["Folders:Confidentiality:Tenants:tenant-b:Keys:1:KeyAliasId"] = "k2",
                ["Folders:Confidentiality:Tenants:tenant-b:Keys:1:KeyBase64"] = Convert.ToBase64String(CreateKey(6)),
                ["Folders:Confidentiality:Tenants:tenant-b:Keys:1:IsActive"] = "true",
            })
            .Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(twoActiveConfig, keyRing, TenantB, T0).ShouldBeFalse();

        // Raw path sentinel never passes snapshot token validation.
        ConfidentialAliasStoreSnapshot corruptSnapshot = new(
            SchemaVersion: ConfidentialAliasStoreSnapshot.CurrentSchemaVersion,
            TenantId: TenantA,
            Bindings: [],
            Aliases:
            [
                new ConfidentialAliasEntryRecord(
                    ConfidentialOperationalFieldCatalog.FilePath,
                    "k1",
                    PathSentinel,
                    PathSentinel,
                    T0,
                    null,
                    false,
                    null),
            ],
            Windows: []);
        Should.Throw<InvalidOperationException>(() => corruptSnapshot.ValidateTokenOnly(TenantA));
    }

    [Fact]
    public async Task TryEnsureTenantLoadedIsThreadSafeUnderConcurrentColdStart()
    {
        byte[] keyBytes = CreateKey(9);
        string keyBase64 = Convert.ToBase64String(keyBytes);
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = keyBase64,
            })
            .Build();

        using ConfidentialTenantKeyRing keyRing = new();
        using ManualResetEventSlim gate = new(false);

        Task<bool>[] tasks = Enumerable.Range(0, 16)
            .Select(_ => Task.Run(() =>
            {
                gate.Wait();
                return ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(configuration, keyRing, TenantA, T0);
            }))
            .ToArray();

        gate.Set();
        bool[] results = await Task.WhenAll(tasks).ConfigureAwait(true);

        results.ShouldAllBe(static loaded => loaded);
        keyRing.GetActiveKeyAliasId(TenantA, T0).ShouldBe("k1");
    }

    [Fact]
    public void ConfigurationKeyLoaderSyncsLiveRotationAndSkipsExpiredOverlapOnRestartWithoutPoisoningActiveKey()
    {
        byte[] key1 = CreateKey(31);
        byte[] key2 = CreateKey(32);
        string key1Base64 = Convert.ToBase64String(key1);
        string key2Base64 = Convert.ToBase64String(key2);

        InMemoryReadModelStoreStub backingStore = new();
        EventStoreConfidentialAliasStore aliasStore = new(backingStore);

        // Live rotation in-place on an already-loaded tenant key ring.
        using ConfidentialTenantKeyRing liveRing = new();
        Dictionary<string, string?> configMap = new(StringComparer.Ordinal)
        {
            ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"] = "k1",
            ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = key1Base64,
            ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = "true",
        };
        IConfiguration configBefore = new ConfigurationBuilder().AddInMemoryCollection(configMap).Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(configBefore, liveRing, TenantA, T0).ShouldBeTrue();
        liveRing.GetActiveKeyAliasId(TenantA, T0).ShouldBe("k1");

        ConfidentialAliasCorrelationService liveService = new(liveRing, aliasStore);
        ConfidentialCorrelationResult minted = liveService.CorrelateOrMint(
            TenantA,
            ConfidentialOperationalFieldCatalog.RepositoryName,
            RepoSentinel,
            T0);
        minted.IsSuccess.ShouldBeTrue();

        // Update config to rotate k1 -> overlap and k2 -> active on the SAME key ring.
        IConfiguration configRotated = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = key1Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = "false",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:ExpiresAt"] = T0.AddHours(1).ToString("O", CultureInfo.InvariantCulture),
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyAliasId"] = "k2",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyBase64"] = key2Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:IsActive"] = "true",
            })
            .Build();

        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(configRotated, liveRing, TenantA, T0.AddMinutes(5)).ShouldBeTrue();
        liveRing.GetActiveKeyAliasId(TenantA, T0.AddMinutes(5)).ShouldBe("k2");
        liveRing.GetKeyState(TenantA, "k1", T0.AddMinutes(5)).ShouldBe(ConfidentialKeyAliasState.Overlap);

        ConfidentialCorrelationResult promoted = liveService.CorrelateOrMint(
            TenantA,
            ConfidentialOperationalFieldCatalog.RepositoryName,
            RepoSentinel,
            T0.AddMinutes(6));
        promoted.IsSuccess.ShouldBeTrue();
        promoted.Status.ShouldBe(ConfidentialCorrelationStatus.MatchedPreviousKeyPromoted);
        promoted.CanonicalToken.ShouldBe(minted.CanonicalToken);

        // Live reload updating ExpiresAt on an already-loaded overlap key, then expiring it in place,
        // and finally removing an overlap key that disappears from reloaded config — all without host restart.
        DateTimeOffset tightenedExpiry = T0.AddMinutes(30);
        IConfiguration configTightenedExpiry = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = key1Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = "false",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:ExpiresAt"] = tightenedExpiry.ToString("O", CultureInfo.InvariantCulture),
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyAliasId"] = "k2",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyBase64"] = key2Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:IsActive"] = "true",
            })
            .Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(configTightenedExpiry, liveRing, TenantA, T0.AddMinutes(10)).ShouldBeTrue();
        liveRing.GetKeyExpiresAt(TenantA, "k1").ShouldBe(tightenedExpiry);
        liveRing.GetKeyState(TenantA, "k1", T0.AddMinutes(10)).ShouldBe(ConfidentialKeyAliasState.Overlap);

        // Reload with k1 already expired on the SAME live ring -> k1 transitions to Expired and zeroizes while k2 stays Active.
        IConfiguration configExpiredOverlapLive = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"] = "k1",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = key1Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = "false",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:ExpiresAt"] = T0.AddMinutes(11).ToString("O", CultureInfo.InvariantCulture),
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyAliasId"] = "k2",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyBase64"] = key2Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:IsActive"] = "true",
            })
            .Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(configExpiredOverlapLive, liveRing, TenantA, T0.AddMinutes(12)).ShouldBeTrue();
        liveRing.GetActiveKeyAliasId(TenantA, T0.AddMinutes(12)).ShouldBe("k2");
        liveRing.GetKeyState(TenantA, "k1", T0.AddMinutes(12)).ShouldBe(ConfidentialKeyAliasState.Expired);
        liveRing.IsKeyMaterialZeroed(TenantA, "k1").ShouldBeTrue();

        // Reload removing a live overlap key from config -> disappeared overlap transitions to Removed and zeroizes without restart.
        byte[] key3 = CreateKey(33);
        string key3Base64 = Convert.ToBase64String(key3);
        IConfiguration configRotatedToK3 = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"] = "k2",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = key2Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = "false",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:ExpiresAt"] = T0.AddHours(3).ToString("O", CultureInfo.InvariantCulture),
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyAliasId"] = "k3",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:KeyBase64"] = key3Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:1:IsActive"] = "true",
            })
            .Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(configRotatedToK3, liveRing, TenantA, T0.AddMinutes(13)).ShouldBeTrue();
        liveRing.GetActiveKeyAliasId(TenantA, T0.AddMinutes(13)).ShouldBe("k3");
        liveRing.GetKeyState(TenantA, "k2", T0.AddMinutes(13)).ShouldBe(ConfidentialKeyAliasState.Overlap);

        IConfiguration configRemovedK2 = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyAliasId"] = "k3",
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:KeyBase64"] = key3Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:Keys:0:IsActive"] = "true",
            })
            .Build();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(configRemovedK2, liveRing, TenantA, T0.AddMinutes(14)).ShouldBeTrue();
        liveRing.GetActiveKeyAliasId(TenantA, T0.AddMinutes(14)).ShouldBe("k3");
        liveRing.GetKeyState(TenantA, "k2", T0.AddMinutes(14)).ShouldBe(ConfidentialKeyAliasState.Removed);
        liveRing.IsKeyMaterialZeroed(TenantA, "k2").ShouldBeTrue();

        // Simulated restart AFTER k1 overlap expired: stale expired overlap entry must be skipped without poisoning k2.
        using ConfidentialTenantKeyRing restartedRing = new();
        DateTimeOffset afterOverlapExpiry = T0.AddHours(2);
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(configRotated, restartedRing, TenantA, afterOverlapExpiry).ShouldBeTrue();
        restartedRing.GetActiveKeyAliasId(TenantA, afterOverlapExpiry).ShouldBe("k2");
        restartedRing.GetKeyState(TenantA, "k1", afterOverlapExpiry).ShouldBeNull();

        ConfidentialAliasCorrelationService restartedService = new(restartedRing, aliasStore);
        ConfidentialCorrelationResult afterRestart = restartedService.CorrelateOrMint(
            TenantA,
            ConfidentialOperationalFieldCatalog.RepositoryName,
            RepoSentinel,
            afterOverlapExpiry);
        afterRestart.IsSuccess.ShouldBeTrue();
        afterRestart.Status.ShouldBe(ConfidentialCorrelationStatus.MatchedActiveAlias);
        afterRestart.CanonicalToken.ShouldBe(minted.CanonicalToken);

        // An expired active key must still fail closed.
        IConfiguration expiredActiveConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyAliasId"] = "k3",
                ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyBase64"] = key2Base64,
                ["Folders:Confidentiality:Tenants:tenant-a:ActiveKeyExpiresAt"] = T0.AddHours(1).ToString("O", CultureInfo.InvariantCulture),
            })
            .Build();
        using ConfidentialTenantKeyRing failedRing = new();
        ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(expiredActiveConfig, failedRing, TenantA, afterOverlapExpiry).ShouldBeFalse();
    }

    [Fact]
    public void CloseWindowAcrossTrackedAliasesClosesExpiredKeyWindowsCleanly()
    {
        InMemoryReadModelStoreStub backingStore = new();
        EventStoreConfidentialAliasStore durableStore = new(backingStore);
        InMemoryConfidentialAliasStore memoryStore = new();

        foreach (IConfidentialAliasStore store in new IConfidentialAliasStore[] { durableStore, memoryStore })
        {
            store.RegisterOpenWindow(TenantA, "k1-expired", "lock-expired-1", ConfidentialKeyWindowKind.Lease, T0, T0.AddHours(2));
            store.RegisterOpenWindow(TenantA, "k1-expired", "retry-expired-1", ConfidentialKeyWindowKind.Retry, T0, expiresAt: null);

            ConfidentialRetirementCoverageSnapshot open = store.GetRetirementCoverageSnapshot(TenantA, "k1-expired", "k2-active", T0.AddMinutes(5));
            open.OpenLeaseCount.ShouldBe(1);
            open.OpenRetryCount.ShouldBe(1);

            store.CloseWindowAcrossTrackedAliases(TenantA, "lock-expired-1", ConfidentialKeyWindowKind.Lease, T0.AddMinutes(10)).ShouldBe(1);
            store.CloseWindowAcrossTrackedAliases(TenantA, "retry-expired-1", ConfidentialKeyWindowKind.Retry, T0.AddMinutes(10)).ShouldBe(1);
            store.CloseWindowAcrossTrackedAliases(TenantA, "lock-expired-1", ConfidentialKeyWindowKind.Lease, T0.AddMinutes(11)).ShouldBe(0);

            ConfidentialRetirementCoverageSnapshot closed = store.GetRetirementCoverageSnapshot(TenantA, "k1-expired", "k2-active", T0.AddMinutes(12));
            closed.OpenLeaseCount.ShouldBe(0);
            closed.OpenRetryCount.ShouldBe(0);
        }
    }

    private static byte[] CreateKey(byte seed)
    {
        byte[] key = new byte[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(seed + i);
        }

        return key;
    }

    private sealed class InMemoryReadModelStoreStub : IReadModelStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly Dictionary<string, (string Json, string ETag)> _entries = new(StringComparer.Ordinal);
        private long _etagSequence;

        public IReadOnlyCollection<string> Keys => _entries.Keys.Order(StringComparer.Ordinal).ToArray();

        public string ReadRawJson(string storeName, string key) => _entries[$"{storeName}:{key}"].Json;

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(
            string storeName,
            string key,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_entries.TryGetValue($"{storeName}:{key}", out (string Json, string ETag) entry))
            {
                return Task.FromResult(new ReadModelEntry<TValue>(null, null));
            }

            TValue? value = JsonSerializer.Deserialize<TValue>(entry.Json, JsonOptions);
            return Task.FromResult(new ReadModelEntry<TValue>(value, entry.ETag));
        }

        public Task SaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            _entries[$"{storeName}:{key}"] = (JsonSerializer.Serialize(value, JsonOptions), NextETag());
            return Task.CompletedTask;
        }

        public Task<bool> TrySaveAsync<TValue>(
            string storeName,
            string key,
            TValue value,
            string etag,
            CancellationToken cancellationToken = default)
            where TValue : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            string composite = $"{storeName}:{key}";
            bool exists = _entries.TryGetValue(composite, out (string Json, string ETag) current);
            bool matches = exists ? string.Equals(current.ETag, etag, StringComparison.Ordinal) : etag.Length == 0;
            if (!matches)
            {
                return Task.FromResult(false);
            }

            _entries[composite] = (JsonSerializer.Serialize(value, JsonOptions), NextETag());
            return Task.FromResult(true);
        }

        private string NextETag() => Interlocked.Increment(ref _etagSequence).ToString(CultureInfo.InvariantCulture);
    }
}

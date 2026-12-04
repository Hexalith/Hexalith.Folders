using System.Text.Json;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Queries.ProviderReadiness;
using Hexalith.Folders.Testing.Providers;
using Hexalith.Folders.Testing.Time;
using Hexalith.Folders.Tests.OperationalStatus;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Queries.ProviderReadiness;

/// <summary>Verifies current source ordering, rejection positions, process replacement and safe corruption handling.</summary>
public sealed class DurableProviderBindingTests
{
    [Fact]
    public async Task PrivateProfileContextIsNotPersistedAndChangingTheTargetCannotRetargetAnExistingBinding()
    {
        const string profileRef = "opaque-profile";
        ProviderBindingProfile profile = new()
        {
            ManagedTenantId = "tenant-a",
            ProviderKind = "forgejo",
            NamingPolicy = new("opaque-target-policy", new Dictionary<string, string>
            {
                ["repository_owner"] = "private-owner-sentinel",
                ["repository_name"] = "private-repository-sentinel",
                ["authorized_base_url"] = "https://private-provider.invalid",
            }),
            BranchPolicy = new("opaque-ref-policy", new Dictionary<string, string>
            {
                ["selected_ref"] = "private-ref-sentinel",
            }),
        };
        OrganizationProviderBindingPolicy retainedNaming = new(profile.NamingPolicy.PolicyRef, new Dictionary<string, string>
        {
            [ProviderBindingProfileFingerprint.ProfileRefKey] = profileRef,
            [ProviderBindingProfileFingerprint.FingerprintKey] = ProviderBindingProfileFingerprint.Compute(profileRef, profile),
        });
        ProviderBindingConfigured configured = WithFingerprint(Configured() with
        {
            NamingPolicy = retainedNaming,
            BranchPolicy = new(profile.BranchPolicy.PolicyRef, new Dictionary<string, string>()),
        });
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 1 };
        string actor = ProviderBindingActorId.Create("binding-a");
        EventStoreProviderReadinessBindingReadModel source = new(store, head);
        await source.ApplyAsync("tenant-a", actor, "configured-1", 1, "digest", configured, TestContext.Current.CancellationToken);
        ConfiguredProviderReadinessBindingReader reader = new(source, Options.Create(new FoldersProviderBindingOptions
        { Profiles = new Dictionary<string, ProviderBindingProfile> { [profileRef] = profile } }));
        var request = new ProviderReadinessBindingReadRequest("tenant-a", "binding-a", "corr-a");
        OrganizationProviderBinding context = (await reader.GetAsync(request, TestContext.Current.CancellationToken))!;
        context.NamingPolicy.Metadata["repository_owner"].ShouldBe("private-owner-sentinel");
        context.BranchPolicy.Metadata["selected_ref"].ShouldBe("private-ref-sentinel");
        string retained = JsonSerializer.Serialize(store.Snapshot<ProviderBindingProjection>("statestore",
            EventStoreProviderReadinessBindingReadModel.Key("tenant-a", actor)));
        foreach (string sentinel in new[] { "private-owner-sentinel", "private-repository-sentinel", "private-ref-sentinel", "https://" })
            retained.ShouldNotContain(sentinel, Case.Sensitive);
        profile.BranchPolicy = profile.BranchPolicy with
        { Metadata = new Dictionary<string, string> { ["selected_ref"] = "changed-private-target" } };
        await Should.ThrowAsync<InvalidOperationException>(() => reader.GetAsync(request, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("credential")]
    [InlineData("naming-policy")]
    [InlineData("branch-policy")]
    public async Task CorruptProjectedProviderSemanticsFailBeforePrivateContextUse(string concern)
    {
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 1 };
        string actor = ProviderBindingActorId.Create("binding-a");
        string key = EventStoreProviderReadinessBindingReadModel.Key("tenant-a", actor);
        EventStoreProviderReadinessBindingReadModel reader = new(store, head);
        await reader.ApplyAsync("tenant-a", actor, "configured", 1, "digest", Configured(), TestContext.Current.CancellationToken);
        ProviderBindingProjection original = store.Snapshot<ProviderBindingProjection>("statestore", key)!;
        var binding = original.Binding!;
        binding = concern switch
        {
            "credential" => binding with { CredentialReferenceId = "different-reference" },
            "naming-policy" => binding with { NamingPolicy = new("altered-policy", new Dictionary<string, string>()) },
            _ => binding with { BranchPolicy = new("altered-policy", new Dictionary<string, string>()) },
        };
        store.SeedRaw("statestore", key, original with { Binding = binding });
        await Should.ThrowAsync<InvalidOperationException>(() => reader.GetAsync(new("tenant-a", "binding-a", "corr-a"),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RejectedPositionsAndExactDuplicatesPreserveCurrentBindingAcrossReaderReplacement()
    {
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 0 };
        string actor = ProviderBindingActorId.Create("binding-a");
        head.Head = 3;
        EventStoreProviderReadinessBindingReadModel writer = new(store, head);
        await writer.ApplyAsync("tenant-a", actor, "rejection-1", 1, "rejected", null, TestContext.Current.CancellationToken);
        await writer.ApplyAsync("tenant-a", actor, "accepted-2", 2, "accepted", Configured(), TestContext.Current.CancellationToken);
        await writer.ApplyAsync("tenant-a", actor, "rejection-3", 3, "rejected-again", null, TestContext.Current.CancellationToken);
        await writer.ApplyAsync("tenant-a", actor, "accepted-2", 2, "accepted", Configured(), TestContext.Current.CancellationToken);
        EventStoreProviderReadinessBindingReadModel restarted = new(store, head);
        OrganizationProviderBinding? binding = await restarted.GetAsync(new("tenant-a", "binding-a", "corr-a"), TestContext.Current.CancellationToken);
        binding.ShouldNotBeNull().CredentialReferenceId.ShouldBe("reference-a");
        await Should.ThrowAsync<InvalidOperationException>(() => restarted.ApplyAsync("tenant-a", actor,
            "accepted-2", 2, "different-bytes", Configured(), TestContext.Current.CancellationToken));
        await Should.ThrowAsync<PermissionProjectionConcurrencyException>(() => restarted.ApplyAsync("tenant-a", actor,
            "gap-5", 5, "gap", null, TestContext.Current.CancellationToken));
        head.Head = 4;
        await Should.ThrowAsync<InvalidOperationException>(() => restarted.GetAsync(new("tenant-a", "binding-a", "corr-a"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ForeignOrganizationConfigurationLeavesTheCurrentBindingAndETagUnchanged()
    {
        const string tenant = "tenant-a";
        const string bindingRef = "binding-a";
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 1 };
        string actor = ProviderBindingActorId.Create(bindingRef);
        string key = EventStoreProviderReadinessBindingReadModel.Key(tenant, actor);
        string storeName = EventStoreProviderReadinessBindingReadModel.StoreName;
        EventStoreProviderReadinessBindingReadModel reader = new(store, head);
        ProviderBindingConfigured current = Configured();
        await reader.ApplyAsync(tenant, actor, "configured-1", 1, "digest-1", current, cancellationToken);
        ReadModelEntry<ProviderBindingProjection> before = await store.GetAsync<ProviderBindingProjection>(storeName, key, cancellationToken);
        before.ETag.ShouldNotBeNullOrWhiteSpace();
        string beforeSnapshot = JsonSerializer.Serialize(before.Value.ShouldNotBeNull());

        ProviderBindingConfigured foreign = WithFingerprint(current with { OrganizationId = "organization-b" });
        InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() =>
            reader.ApplyAsync(tenant, actor, "configured-2", 2, "digest-2", foreign, cancellationToken));

        error.Message.ShouldBe("Provider configuration source identity is invalid.");
        ReadModelEntry<ProviderBindingProjection> after = await store.GetAsync<ProviderBindingProjection>(storeName, key, cancellationToken);
        after.ETag.ShouldBe(before.ETag);
        JsonSerializer.Serialize(after.Value.ShouldNotBeNull()).ShouldBe(beforeSnapshot);
        OrganizationProviderBinding binding = (await reader.GetAsync(new(tenant, bindingRef, "corr-a"), cancellationToken)).ShouldNotBeNull();
        binding.ManagedTenantId.ShouldBe(tenant);
        binding.OrganizationId.ShouldBe(tenant);
        binding.ProviderBindingRef.ShouldBe(bindingRef);
    }

    [Fact]
    public async Task MissingViewWithRetainedSourceIsUnavailableWhileEmptySourceIsAbsent()
    {
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 0 };
        string actor = ProviderBindingActorId.Create("binding-a");
        EventStoreProviderReadinessBindingReadModel reader = new(store, head);
        (await reader.GetAsync(new("tenant-a", "binding-a", "corr-a"), TestContext.Current.CancellationToken)).ShouldBeNull();
        head.Head = 1;
        await Should.ThrowAsync<InvalidOperationException>(() => reader.GetAsync(new("tenant-a", "binding-a", "corr-a"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CompletePrefixRebuildIncludesRejectionsAndRestoresOnlyCurrentConfiguration()
    {
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 3 };
        string actor = ProviderBindingActorId.Create("binding-a");
        EventStoreProviderReadinessBindingReadModel reader = new(store, head);
        FolderProjectionMessage[] messages = [new(1, "rejected-1", "digest-1"),
            new(2, "configured-2", "digest-2"), new(3, "rejected-3", "digest-3")];
        await reader.RebuildAsync("tenant-a", actor, OrganizationState.Empty.Apply([Configured()]),
            messages, [ProviderBindingConfigurationEvidence.Create(2, "digest-2", Configured())], TestContext.Current.CancellationToken);
        (await new EventStoreProviderReadinessBindingReadModel(store, head).GetAsync(
            new("tenant-a", "binding-a", "corr-a"), TestContext.Current.CancellationToken)).ShouldNotBeNull();
        await Should.ThrowAsync<PermissionProjectionConcurrencyException>(() => reader.RebuildAsync("tenant-a", actor,
            OrganizationState.Empty.Apply([Configured()]), [messages[0], messages[1], messages[2] with { PayloadDigest = "different" }],
            [ProviderBindingConfigurationEvidence.Create(2, "digest-2", Configured())],
            TestContext.Current.CancellationToken));
        head.Head = 4;
        await Should.ThrowAsync<PermissionProjectionConcurrencyException>(() => reader.RebuildAsync("tenant-a", actor,
            OrganizationState.Empty.Apply([Configured()]), messages, [ProviderBindingConfigurationEvidence.Create(2, "digest-2", Configured())], TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("valid", true)]
    [InlineData("foreign-tenant", false)]
    [InlineData("missing-authority", false)]
    [InlineData("wrong-repository", false)]
    [InlineData("wrong-policy", false)]
    public async Task ConfiguredTargetResolverUsesExactCurrentBindingAndRejectsMismatchedAuthorityAsync(string scenario, bool success)
    {
        var configured = WithFingerprint(Configured() with
        {
            NamingPolicy = new("target-policy", new Dictionary<string, string>
            {
                ["external_repository_ref"] = "opaque-repository",
                ["repository_owner"] = "owner",
                ["repository_name"] = "repository",
                ["repository_visibility"] = "private",
            }),
            BranchPolicy = new("branch-policy", new Dictionary<string, string>
            {
                ["default_branch"] = "main",
                ["selected_ref"] = "main",
                ["require_protected_ref"] = "false",
            }),
        });
        var source = new EventStoreProviderReadinessBindingReadModel(new InMemoryReadModelStore(), new OperationalStatusSequenceReader { Head = 1 });
        await source.ApplyAsync("tenant-a", ProviderBindingActorId.Create("binding-a"), "source", 1, "digest", configured, TestContext.Current.CancellationToken);
        ConfiguredProviderRepositoryTargetResolver resolver = new(source);
        var request = new ProviderRepositoryBindingTargetResolutionRequest(scenario == "foreign-tenant" ? "tenant-b" : "tenant-a", "tenant-a",
            "binding-a", "repository-binding", scenario == "wrong-repository" ? "different" : "opaque-repository", "fingerprint",
            scenario == "wrong-policy" ? "different-policy" : "branch-policy", scenario == "missing-authority" ? "" : "authz", "corr");
        var result = await resolver.ResolveBindingAsync(request, TestContext.Current.CancellationToken);
        (result.Target is not null).ShouldBe(success);
        if (success)
        {
            result.Target!.Owner.ShouldBe("owner");
            result.Target.RepositoryName.ShouldBe("repository");
            result.Target.SelectedRef.ShouldBe("main");
            result.Target.RequireContentsPermission.ShouldBeTrue();
        }
    }

    private static ProviderBindingConfigured WithFingerprint(ProviderBindingConfigured value)
        => value with
        {
            IdempotencyFingerprint = OrganizationProviderBindingCommandValidator.Validate(new(
            value.ManagedTenantId, value.OrganizationId, OrganizationAclPrincipalKind.User, "principal-a", value.ProviderBindingRef,
            value.ProviderKind, value.CredentialReferenceId, value.NamingPolicy, value.BranchPolicy, value.CorrelationId,
            value.TaskId, value.IdempotencyKey, value.OccurredAt, null)).IdempotencyFingerprint!
        };

    [Fact]
    public async Task DeliveryBetweenRebuildReadAndCompareAndSwapPreservesTheNewerValidConfiguration()
    {
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 1 };
        string actor = ProviderBindingActorId.Create("binding-a");
        string key = EventStoreProviderReadinessBindingReadModel.Key("tenant-a", actor);
        EventStoreProviderReadinessBindingReadModel reader = new(store, head);
        ProviderBindingConfigured original = Configured();
        ProviderBindingConfigured newer = WithFingerprint(original with
        { CredentialReferenceId = "reference-newer", IdempotencyKey = "key-newer" });
        await reader.ApplyAsync("tenant-a", actor, "configured-1", 1, "digest-1", original, TestContext.Current.CancellationToken);
        bool delivered = false;
        store.ConcurrentWriteBeforeTrySave = () =>
        {
            store.ConcurrentWriteBeforeTrySave = null;
            head.Head = 2;
            reader.ApplyAsync("tenant-a", actor, "configured-2", 2, "digest-2", newer,
                TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            delivered = true;
        };

        await Should.ThrowAsync<PermissionProjectionConcurrencyException>(() => reader.RebuildAsync("tenant-a", actor,
            OrganizationState.Empty.Apply([original]), [new FolderProjectionMessage(1, "configured-1", "digest-1")],
            [ProviderBindingConfigurationEvidence.Create(1, "digest-1", original)],
            TestContext.Current.CancellationToken));

        delivered.ShouldBeTrue();
        ProviderBindingProjection retained = store.Snapshot<ProviderBindingProjection>("statestore", key)!;
        retained.LastSequence.ShouldBe(2);
        retained.Messages.ShouldBe([new(1, "configured-1", "digest-1"), new(2, "configured-2", "digest-2")]);
        (await reader.GetAsync(new("tenant-a", "binding-a", "corr-a"), TestContext.Current.CancellationToken))!
            .CredentialReferenceId.ShouldBe("reference-newer");
    }

    private static ProviderBindingConfigured Configured()
        => WithFingerprint(new("tenant-a", "tenant-a", "binding-a", "forgejo", "reference-a",
            OrganizationProviderBindingPolicy.Empty, OrganizationProviderBindingPolicy.Empty,
            "corr-a", "task-a", "key-a", "fingerprint-a", "configured", DateTimeOffset.UnixEpoch));

    [Fact]
    public async Task OlderCoherentConfigurationFailsAndCompleteSourceRepairsDamagedLatestBinding()
    {
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 2 };
        string actor = ProviderBindingActorId.Create("binding-a");
        string key = EventStoreProviderReadinessBindingReadModel.Key("tenant-a", actor);
        EventStoreProviderReadinessBindingReadModel reader = new(store, head);
        var original = Configured();
        var newer = WithFingerprint(original with { CredentialReferenceId = "new-reference", IdempotencyKey = "new-key" });
        await reader.ApplyAsync("tenant-a", actor, "configuration-1", 1, "source-1", original, TestContext.Current.CancellationToken);
        var old = store.Snapshot<ProviderBindingProjection>("statestore", key)!;
        await reader.ApplyAsync("tenant-a", actor, "configuration-2", 2, "source-2", newer, TestContext.Current.CancellationToken);
        var current = store.Snapshot<ProviderBindingProjection>("statestore", key)!;
        foreach (var damaged in new[] { old.Binding!, current.Binding! with { CredentialReferenceId = "damaged" } })
        {
            store.SeedRaw("statestore", key, current with { Binding = damaged });
            await Should.ThrowAsync<InvalidOperationException>(() => reader.GetAsync(new("tenant-a", "binding-a", "corr"), TestContext.Current.CancellationToken));
            await reader.RebuildAsync("tenant-a", actor, OrganizationState.Empty.Apply([original, newer]), current.Messages,
                current.Configurations, TestContext.Current.CancellationToken);
            (await reader.GetAsync(new("tenant-a", "binding-a", "corr"), TestContext.Current.CancellationToken))!
                .CredentialReferenceId.ShouldBe("new-reference");
        }
    }

    [Fact]
    public async Task SourceAdvancingDuringConditionalRebuildSaveRequiresRetry()
    {
        InMemoryReadModelStore store = new();
        OperationalStatusSequenceReader head = new() { Head = 1 };
        string actor = ProviderBindingActorId.Create("binding-a");
        EventStoreProviderReadinessBindingReadModel reader = new(store, head);
        store.ConcurrentWriteBeforeTrySave = () => { store.ConcurrentWriteBeforeTrySave = null; head.Head = 2; };
        var error = await Should.ThrowAsync<PermissionProjectionConcurrencyException>(() => reader.RebuildAsync("tenant-a", actor,
            OrganizationState.Empty.Apply([Configured()]), [new FolderProjectionMessage(1, "configured", "source")],
            [ProviderBindingConfigurationEvidence.Create(1, "source", Configured())], TestContext.Current.CancellationToken));
        error.Message.ShouldContain("advanced");
        await Should.ThrowAsync<InvalidOperationException>(() => reader.GetAsync(new("tenant-a", "binding-a", "corr"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task VerifiedProviderBindingScopeConsumesOnceRejectsMismatchesAndFallsBackAfterDisposeAsync()
    {
        OrganizationProviderBinding binding = TargetConfiguredBinding();
        CountingBindingReader reader = new(binding);
        CountingBindingReader foreignReader = new(binding);
        ConfiguredProviderRepositoryTargetResolver resolver = new(reader);
        ProviderRepositoryBindingTargetResolutionRequest matching = new(
            "tenant-a", "tenant-a", "binding-a", "repository-binding", "opaque-repository",
            "fingerprint", "branch-policy", "authz", "corr-1");

        using (VerifiedProviderBindingScope.Enter(reader, binding, "corr-1"))
        {
            // Mismatched tenant, organization, bindingRef, or correlationId never consumes the scope and falls back to reader.GetAsync.
            _ = await resolver.ResolveBindingAsync(matching with { ManagedTenantId = "tenant-b" }, TestContext.Current.CancellationToken);
            reader.Calls.ShouldBe(1);
            _ = await resolver.ResolveBindingAsync(matching with { OrganizationId = "org-other" }, TestContext.Current.CancellationToken);
            reader.Calls.ShouldBe(2);
            _ = await resolver.ResolveBindingAsync(matching with { ProviderBindingRef = "binding-other" }, TestContext.Current.CancellationToken);
            reader.Calls.ShouldBe(3);
            _ = await resolver.ResolveBindingAsync(matching with { CorrelationId = "corr-other" }, TestContext.Current.CancellationToken);
            reader.Calls.ShouldBe(4);

            // Exact matching request consumes the single-use scope with zero reader calls.
            ProviderRepositoryTargetResolutionResult reused = await resolver.ResolveBindingAsync(matching, TestContext.Current.CancellationToken);
            reused.Target.ShouldNotBeNull().Owner.ShouldBe("owner");
            reused.Target.RepositoryName.ShouldBe("repository");
            reader.Calls.ShouldBe(4);

            // Second consumption in the same scope falls back to reader.GetAsync.
            ProviderRepositoryTargetResolutionResult second = await resolver.ResolveBindingAsync(matching, TestContext.Current.CancellationToken);
            second.Target.ShouldNotBeNull().Owner.ShouldBe("owner");
            reader.Calls.ShouldBe(5);
        }

        // Mismatched issuing reader provenance never consumes the scope and falls back to the resolver's own reader.
        using (VerifiedProviderBindingScope.Enter(foreignReader, binding, "corr-foreign-reader"))
        {
            ProviderRepositoryTargetResolutionResult resolved = await resolver.ResolveBindingAsync(
                matching with { CorrelationId = "corr-foreign-reader" }, TestContext.Current.CancellationToken);
            resolved.Target.ShouldNotBeNull().Owner.ShouldBe("owner");
            reader.Calls.ShouldBe(6);
            foreignReader.Calls.ShouldBe(0);
            VerifiedProviderBindingScope.TryConsume(
                foreignReader, "tenant-a", "tenant-a", "binding-a", "corr-foreign-reader", out OrganizationProviderBinding? stillPresent)
                .ShouldBeTrue();
            stillPresent.ShouldBeSameAs(binding);
        }

        // Post-dispose reuse is invalidated and falls back to reader.GetAsync.
        IDisposable disposedScope = VerifiedProviderBindingScope.Enter(reader, binding, "corr-2");
        disposedScope.Dispose();
        ProviderRepositoryTargetResolutionResult afterDispose = await resolver.ResolveBindingAsync(
            matching with { CorrelationId = "corr-2" }, TestContext.Current.CancellationToken);
        afterDispose.Target.ShouldNotBeNull();
        reader.Calls.ShouldBe(7);

        // Pre-cancelled token throws OperationCanceledException (even with blank fingerprint) without consuming the active scope.
        using (CancellationTokenSource cancelled = new())
        {
            await cancelled.CancelAsync();
            using (VerifiedProviderBindingScope.Enter(reader, binding, "corr-cancel"))
            {
                await Should.ThrowAsync<OperationCanceledException>(() =>
                    resolver.ResolveBindingAsync(
                        matching with { CorrelationId = "corr-cancel", AuthorizationEvidenceFingerprint = "" },
                        cancelled.Token).AsTask());
                await Should.ThrowAsync<OperationCanceledException>(() =>
                    resolver.ResolveBindingAsync(
                        matching with { CorrelationId = "corr-cancel" },
                        cancelled.Token).AsTask());
                reader.Calls.ShouldBe(7);

                // The unconsumed scope still serves a non-cancelled matching request with 0 reader calls.
                ProviderRepositoryTargetResolutionResult afterCancel = await resolver.ResolveBindingAsync(
                    matching with { CorrelationId = "corr-cancel" }, TestContext.Current.CancellationToken);
                afterCancel.Target.ShouldNotBeNull();
                reader.Calls.ShouldBe(7);
            }
        }

        // Policy/ref validation still runs on a consumed binding (non-configured status still fails closed with 0 reader calls).
        OrganizationProviderBinding unconfigured = binding with { ConfiguredStatus = "disabled" };
        using (VerifiedProviderBindingScope.Enter(reader, unconfigured, "corr-3"))
        {
            ProviderRepositoryTargetResolutionResult rejected = await resolver.ResolveBindingAsync(
                matching with { CorrelationId = "corr-3" }, TestContext.Current.CancellationToken);
            rejected.Target.ShouldBeNull();
            reader.Calls.ShouldBe(7);
        }

        // LIFO nested consumption preserves the unconsumed outer scope after the inner scope disposes.
        OrganizationProviderBinding outerBinding = binding with { ProviderBindingRef = "binding-outer" };
        OrganizationProviderBinding innerBinding = binding with { ProviderBindingRef = "binding-inner" };
        using (VerifiedProviderBindingScope.Enter(reader, outerBinding, "corr-lifo-outer"))
        {
            using (VerifiedProviderBindingScope.Enter(reader, innerBinding, "corr-lifo-inner"))
            {
                VerifiedProviderBindingScope.TryConsume(
                    reader, "tenant-a", "tenant-a", "binding-inner", "corr-lifo-inner", out OrganizationProviderBinding? innerHit)
                    .ShouldBeTrue();
                innerHit.ShouldBeSameAs(innerBinding);
                // Second inner attempt must fail and must not fall through to outer while inner is active.
                VerifiedProviderBindingScope.TryConsume(
                    reader, "tenant-a", "tenant-a", "binding-inner", "corr-lifo-inner", out _)
                    .ShouldBeFalse();
                VerifiedProviderBindingScope.TryConsume(
                    reader, "tenant-a", "tenant-a", "binding-outer", "corr-lifo-outer", out _)
                    .ShouldBeFalse();
            }

            // Outer scope is restored and still consumable once after inner disposal.
            VerifiedProviderBindingScope.TryConsume(
                reader, "tenant-a", "tenant-a", "binding-outer", "corr-lifo-outer", out OrganizationProviderBinding? outerHit)
                .ShouldBeTrue();
            outerHit.ShouldBeSameAs(outerBinding);
        }

        // Out-of-order disposal skips already-disposed outer links without clobbering active inner or grandparent scopes.
        IDisposable grand = VerifiedProviderBindingScope.Enter(reader, outerBinding, "corr-grand");
        IDisposable middle = VerifiedProviderBindingScope.Enter(reader, binding, "corr-middle");
        IDisposable leaf = VerifiedProviderBindingScope.Enter(reader, innerBinding, "corr-leaf");
        middle.Dispose();
        VerifiedProviderBindingScope.TryConsume(
            reader, "tenant-a", "tenant-a", "binding-inner", "corr-leaf", out OrganizationProviderBinding? leafConsumed)
            .ShouldBeTrue();
        leafConsumed.ShouldBeSameAs(innerBinding);
        leaf.Dispose();
        // Skipping disposed middle restores grand cleanly.
        VerifiedProviderBindingScope.TryConsume(
            reader, "tenant-a", "tenant-a", "binding-outer", "corr-grand", out OrganizationProviderBinding? grandConsumed)
            .ShouldBeTrue();
        grandConsumed.ShouldBeSameAs(outerBinding);
        grand.Dispose();

        // Concurrent TryConsume contention admits at most one winner.
        using (VerifiedProviderBindingScope.Enter(reader, binding, "corr-concurrent"))
        {
            const int contenders = 16;
            using CountdownEvent ready = new(contenders);
            using ManualResetEventSlim go = new(false);
            Task<bool>[] attempts = Enumerable.Range(0, contenders).Select(index => Task.Run(() =>
            {
                _ = index;
                ready.Signal();
                go.Wait(TestContext.Current.CancellationToken);
                return VerifiedProviderBindingScope.TryConsume(
                    reader, "tenant-a", "tenant-a", "binding-a", "corr-concurrent", out OrganizationProviderBinding? _);
            }, TestContext.Current.CancellationToken)).ToArray();
            ready.Wait(TestContext.Current.CancellationToken);
            go.Set();
            bool[] outcomes = await Task.WhenAll(attempts);
            outcomes.Count(static won => won).ShouldBe(1);
        }
    }

    [Fact]
    public async Task ProviderReadinessServiceDoesNotExposeScopeWhenRepositoryTargetIsNullAndInvalidatesOnExceptionAsync()
    {
        DateTimeOffset now = new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);
        OrganizationProviderBinding binding = TargetConfiguredBinding();
        CountingBindingReader reader = new(binding);
        bool scopeVisibleWithoutTarget = false;
        ScopeProbingDiscoveryProvider noTargetProvider = new(
            onDiscover: req =>
            {
                req.RepositoryTarget.ShouldBeNull();
                scopeVisibleWithoutTarget = VerifiedProviderBindingScope.TryConsume(
                    reader, binding.ManagedTenantId, binding.OrganizationId, binding.ProviderBindingRef, req.CorrelationId, out _);
            },
            throwOnDiscover: false);
        ProviderReadinessValidationService noTargetService = CreateReadinessService(reader, noTargetProvider, now);

        ProviderReadinessValidationRequest noTargetRequest = new(
            "tenant-a",
            "principal-a",
            "binding-a",
            ProviderReadinessRequestedCapability.ExistingRepositoryBinding,
            "corr-no-target",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [ProviderReadinessValidationService.ReadActionToken]),
            new Dictionary<string, string?>(StringComparer.Ordinal));

        ProviderReadinessValidationResult noTargetResult = await noTargetService.ValidateAsync(noTargetRequest, TestContext.Current.CancellationToken);
        noTargetResult.Status.ShouldBe("ready");
        scopeVisibleWithoutTarget.ShouldBeFalse();
        reader.Calls.ShouldBe(1);

        // When discovery throws while RepositoryTarget is non-null, unwinding invalidates the scope cleanly.
        CountingBindingReader throwingReader = new(binding);
        ScopeProbingDiscoveryProvider throwingProvider = new(onDiscover: null, throwOnDiscover: true);
        ProviderReadinessValidationService throwingService = CreateReadinessService(throwingReader, throwingProvider, now);
        string fingerprint = FolderCommandValidator.ExternalRepositoryRefFingerprint("tenant-a", "binding-a", "opaque-repository");
        ProviderReadinessValidationRequest targetRequest = new(
            "tenant-a",
            "principal-a",
            "binding-a",
            ProviderReadinessRequestedCapability.WorkspacePreparation,
            "corr-throw-prep",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [ProviderReadinessValidationService.ReadActionToken]),
            new Dictionary<string, string?>(StringComparer.Ordinal))
        {
            BoundFolderId = "folder-a",
            BoundRepositoryBindingId = "repo-binding-a",
            BoundBranchRefPolicyRef = "branch-policy",
            BoundExternalRepositoryRefFingerprint = fingerprint,
        };

        await Should.ThrowAsync<InvalidOperationException>(() =>
            throwingService.ValidateAsync(targetRequest, TestContext.Current.CancellationToken));
        VerifiedProviderBindingScope.TryConsume(
            throwingReader, binding.ManagedTenantId, binding.OrganizationId, binding.ProviderBindingRef, "corr-throw-prep", out _)
            .ShouldBeFalse();
        ConfiguredProviderRepositoryTargetResolver fallbackResolver = new(throwingReader);
        _ = await fallbackResolver.ResolveBindingAsync(
            new("tenant-a", "tenant-a", "binding-a", "repo-binding-a", "opaque-repository", fingerprint, "branch-policy", "authz", "corr-throw-prep"),
            TestContext.Current.CancellationToken);
        throwingReader.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task PrepareWorkspaceReadinessReusesVerifiedBindingAndCallsBindingReaderOnceAsync()
    {
        DateTimeOffset now = new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);
        OrganizationProviderBinding binding = TargetConfiguredBinding();
        CountingBindingReader reader = new(binding);
        ConfiguredProviderRepositoryTargetResolver targetResolver = new(reader);
        TargetResolvingDiscoveryProvider provider = new(targetResolver, resolveCount: 1);
        ProviderReadinessValidationService service = CreateReadinessService(reader, provider, now);

        string fingerprint = FolderCommandValidator.ExternalRepositoryRefFingerprint("tenant-a", "binding-a", "opaque-repository");
        ProviderReadinessValidationRequest request = new(
            "tenant-a",
            "principal-a",
            "binding-a",
            ProviderReadinessRequestedCapability.WorkspacePreparation,
            "corr-prep-1",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [ProviderReadinessValidationService.ReadActionToken]),
            new Dictionary<string, string?>(StringComparer.Ordinal))
        {
            BoundFolderId = "folder-a",
            BoundRepositoryBindingId = "repo-binding-a",
            BoundBranchRefPolicyRef = "branch-policy",
            BoundExternalRepositoryRefFingerprint = fingerprint,
        };

        ProviderReadinessValidationResult result = await service.ValidateAsync(request, TestContext.Current.CancellationToken);
        result.Code.ShouldBe(ProviderReadinessResultCode.Allowed);
        result.Status.ShouldBe("ready");
        provider.LastTarget.ShouldNotBeNull().Owner.ShouldBe("owner");
        reader.Calls.ShouldBe(1);

        // A second resolution inside the same discovery call proves single-use fallback to reader.GetAsync.
        CountingBindingReader secondReader = new(binding);
        ConfiguredProviderRepositoryTargetResolver secondTargetResolver = new(secondReader);
        TargetResolvingDiscoveryProvider doubleResolveProvider = new(secondTargetResolver, resolveCount: 2);
        ProviderReadinessValidationService secondService = CreateReadinessService(secondReader, doubleResolveProvider, now);

        ProviderReadinessValidationResult secondResult = await secondService.ValidateAsync(
            request with { CorrelationId = "corr-prep-2" }, TestContext.Current.CancellationToken);
        secondResult.Code.ShouldBe(ProviderReadinessResultCode.Allowed);
        secondResult.Status.ShouldBe("ready");
        secondReader.Calls.ShouldBe(2);
    }

    private static OrganizationProviderBinding TargetConfiguredBinding()
    {
        ProviderBindingConfigured configured = WithFingerprint(Configured() with
        {
            ProviderKind = "github",
            NamingPolicy = new("target-policy", new Dictionary<string, string>
            {
                ["external_repository_ref"] = "opaque-repository",
                ["repository_owner"] = "owner",
                ["repository_name"] = "repository",
                ["repository_visibility"] = "private",
            }),
            BranchPolicy = new("branch-policy", new Dictionary<string, string>
            {
                ["default_branch"] = "main",
                ["selected_ref"] = "main",
                ["require_protected_ref"] = "false",
            }),
        });
        return new(
            configured.ManagedTenantId,
            configured.OrganizationId,
            configured.ProviderBindingRef,
            configured.ProviderKind,
            configured.CredentialReferenceId,
            configured.NamingPolicy,
            configured.BranchPolicy,
            configured.CorrelationId,
            configured.TaskId,
            configured.IdempotencyKey,
            configured.IdempotencyFingerprint,
            configured.ConfiguredStatus,
            configured.OccurredAt);
    }

    private static ProviderReadinessValidationService CreateReadinessService(
        IProviderReadinessBindingReader bindingReader,
        IGitProvider provider,
        DateTimeOffset now)
    {
        InMemoryFolderTenantAccessProjectionStore tenants = new();
        tenants.SaveAsync(new FolderTenantAccessProjection
        {
            TenantId = "tenant-a",
            Enabled = true,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
            {
                ["principal-a"] = new("principal-a", "Member"),
            },
            Watermark = 7,
            ProjectionWatermark = "tenant-a:7",
            LastEventTimestamp = now.AddSeconds(-30),
        }).GetAwaiter().GetResult();
        FixedTimeProvider clock = new(now);
        TenantAccessAuthorizer authorizer = new(
            tenants,
            clock,
            new TenantAccessOptions
            {
                MutationFreshnessBudget = TimeSpan.FromMinutes(5),
                DiagnosticStalenessBudget = TimeSpan.FromMinutes(5),
            });
        ProviderCapabilityDiscoveryService discovery = new(
            new AllowingCapabilityAuthorizer(now),
            new FixedCapabilityResolver(provider),
            new InMemoryProviderCapabilityEvidenceStore());
        return new(authorizer, bindingReader, discovery, new InMemoryProviderReadinessEvidenceStore(), clock);
    }

    private sealed class CountingBindingReader(OrganizationProviderBinding binding) : IProviderReadinessBindingReader
    {
        public int Calls { get; private set; }

        public Task<OrganizationProviderBinding?> GetAsync(
            ProviderReadinessBindingReadRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<OrganizationProviderBinding?>(binding);
        }
    }

    private sealed class TargetResolvingDiscoveryProvider(
        IProviderRepositoryTargetResolver targetResolver,
        int resolveCount) : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public ProviderRepositoryResolvedTarget? LastTarget { get; private set; }

        public async Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
        {
            request.RepositoryTarget.ShouldNotBeNull();
            for (int index = 0; index < resolveCount; index++)
            {
                ProviderRepositoryTargetResolutionResult resolved = await targetResolver
                    .ResolveBindingAsync(request.RepositoryTarget, cancellationToken)
                    .ConfigureAwait(false);
                resolved.IsSuccess.ShouldBeTrue();
                LastTarget = resolved.Target;
            }

            return await FakeGitProvider.WithOperationRows(
                ProviderCapabilityOperationRow.Supported(ProviderOperationCatalog.ReadinessValidation),
                ProviderCapabilityOperationRow.Supported(ProviderOperationCatalog.ProviderSupportEvidence),
                ProviderCapabilityOperationRow.Supported(ProviderOperationCatalog.WorkspacePreparation))
                .DiscoverCapabilitiesAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }

        public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => throw new NotSupportedException();
    }

    private sealed class AllowingCapabilityAuthorizer(DateTimeOffset now) : IProviderCapabilityAuthorizer
    {
        public Task<ProviderCapabilityAuthorizationResult> AuthorizeAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(ProviderCapabilityAuthorizationResult.Allowed(
                new ProviderAuthorizationEvidenceSnapshot("authz-cap-fresh", now, "fresh")));
    }

    private sealed class FixedCapabilityResolver(IGitProvider provider) : IProviderCapabilityResolver
    {
        public Task<IGitProvider?> ResolveAsync(
            string providerFamily,
            string providerKey,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IGitProvider?>(provider);
    }

    private sealed class ScopeProbingDiscoveryProvider(
        Action<ProviderCapabilityDiscoveryRequest>? onDiscover,
        bool throwOnDiscover) : IGitProvider
    {
        public string ProviderFamily => "github";

        public string ProviderKey => "github";

        public Task<ProviderCapabilityDiscoveryResult> DiscoverCapabilitiesAsync(
            ProviderCapabilityDiscoveryRequest request,
            CancellationToken cancellationToken = default)
        {
            onDiscover?.Invoke(request);
            if (throwOnDiscover)
            {
                throw new InvalidOperationException("Simulated discovery failure.");
            }

            return FakeGitProvider.WithOperationRows(
                ProviderCapabilityOperationRow.Supported(ProviderOperationCatalog.ReadinessValidation),
                ProviderCapabilityOperationRow.Supported(ProviderOperationCatalog.ProviderSupportEvidence),
                ProviderCapabilityOperationRow.Supported(ProviderOperationCatalog.RepositoryBinding),
                ProviderCapabilityOperationRow.Supported(ProviderOperationCatalog.WorkspacePreparation))
                .DiscoverCapabilitiesAsync(request, cancellationToken);
        }

        public Task<ProviderRepositoryCreationResult> CreateRepositoryAsync(
            ProviderRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProviderRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ProviderRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ProviderCapabilityComparisonResult CompareCapabilityProfiles(
            ProviderCapabilityProfile current,
            ProviderCapabilityProfile candidate)
            => throw new NotSupportedException();
    }
}

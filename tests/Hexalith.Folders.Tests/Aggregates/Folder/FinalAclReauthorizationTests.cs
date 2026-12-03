using System.Net;
using System.Net.Sockets;

using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.Shared;
using Hexalith.Folders.Queries.ProviderReadiness;
using Hexalith.Folders.Testing.Providers;
using Hexalith.Folders.Testing.Time;
using Hexalith.Folders.Tests.Aggregates.Organization;
using Hexalith.Folders.Tests.OperationalStatus;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Aggregates.Folder;

public sealed class FinalAclReauthorizationTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 26, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PlainFolderCreationRejectsAclRevocationBeforeAppend()
    {
        RecordingFolderRepository repository = new();
        FinalAclRevokingPermissions permissions = new();
        FolderCreationService service = new(AuthorizationService(permissions), repository, new FixedTimeProvider(Now));
        FolderCreationRequest request = new(
            "tenant-a", "principal-a",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [FolderCreationService.ActionToken]),
            "folder-a", "Folder A", "correlation-a", "task-a", "idempotency-a", null,
            new Dictionary<string, string?>(), new Dictionary<string, string?>());

        FolderResult result = await service.CreateAsync(request, TestContext.Current.CancellationToken);

        result.Code.ShouldBe(FolderResultCode.FolderAclDenied);
        permissions.Calls.ShouldBe(2);
        repository.AppendsAttempted.ShouldBe(0);
    }

    [Fact]
    public async Task ProviderBindingRejectsAclRevocationBeforeAppend()
    {
        RecordingOrganizationProviderBindingRepository repository = new(ProviderBindingCommandFactory.StateWithConfigurePermission());
        FinalAclRevokingPermissions permissions = new();
        ConfigureProviderBindingService service = new(AuthorizationService(permissions), repository, new FixedTimeProvider(Now));
        ConfigureProviderBindingServiceRequest request = new(
            "tenant-a", "principal-a",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [ConfigureProviderBindingService.ActionToken]),
            "binding-a", "github", "credential-a", "correlation-a", "task-a", "provider-binding-new-key", null,
            new Dictionary<string, string?>(), new Dictionary<string, string?>());

        OrganizationProviderBindingResult result = await service.ConfigureAsync(request, TestContext.Current.CancellationToken);

        result.Code.ShouldBe(OrganizationProviderBindingResultCode.MissingPermission);
        permissions.Calls.ShouldBe(2);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task GrantedProviderBindingUsesOrganizationScopeForBothPassesAndEmitsEvent()
    {
        RecordingOrganizationProviderBindingRepository repository = new();
        FinalAclRevokingPermissions permissions = new(allowedCalls: 2);
        ConfigureProviderBindingService service = new(AuthorizationService(permissions), repository,
            new FixedTimeProvider(Now));
        ConfigureProviderBindingServiceRequest request = new(
            "tenant-a", "principal-a",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a",
                [ConfigureProviderBindingService.ActionToken]),
            "binding-a", "github", "credential-a", "correlation-a", "task-a",
            "provider-binding-new-key", null, new Dictionary<string, string?>(),
            new Dictionary<string, string?>());

        OrganizationProviderBindingResult result = await service.ConfigureAsync(request,
            TestContext.Current.CancellationToken);

        result.Code.ShouldBe(OrganizationProviderBindingResultCode.Accepted);
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<ProviderBindingConfigured>()
            .ProviderBindingRef.ShouldBe("binding-a");
        repository.EventsAppended.ShouldBe(1);
        repository.LastStreamName.ShouldBe($"{request.AuthoritativeTenantId}:organizations:{request.ProviderBindingRef}");
        permissions.Requests.Count.ShouldBe(2);
        permissions.Requests.ShouldAllBe(item => item.OperationScope == "organization_baseline"
            && item.ActionToken == ConfigureProviderBindingService.ActionToken);
    }

    [Fact]
    public async Task AcceptedHostProfileSurvivesSourceProjectionAndSuppliesReadinessPoliciesAsync()
    {
        ProviderBindingProfile profile = new()
        {
            ManagedTenantId = "tenant-a",
            ProviderKind = "github",
            NamingPolicy = new("repository-policy", new Dictionary<string, string> { ["repository_owner"] = "private-owner" }),
            BranchPolicy = new("branch-policy", new Dictionary<string, string> { ["selected_ref"] = "private-ref" }),
        };
        var options = Options.Create(new FoldersProviderBindingOptions
        { Profiles = new Dictionary<string, ProviderBindingProfile> { ["known-profile"] = profile } });
        RecordingOrganizationProviderBindingRepository repository = new();
        ConfigureProviderBindingService service = new(AuthorizationService(new FinalAclRevokingPermissions(2)), repository,
            new FixedTimeProvider(Now), options);
        var request = new ConfigureProviderBindingServiceRequest("tenant-a", "principal-a",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [ConfigureProviderBindingService.ActionToken]),
            "binding-a", "github", "credential-a", "correlation-a", "task-a", "profile-key", null,
            new Dictionary<string, string?>(), new Dictionary<string, string?>())
        { CapabilityProfileRef = "known-profile" };
        var result = await service.ConfigureAsync(request, TestContext.Current.CancellationToken);
        result.Code.ShouldBe(OrganizationProviderBindingResultCode.Accepted);
        var configured = result.Events.ShouldHaveSingleItem().ShouldBeOfType<ProviderBindingConfigured>();
        configured.NamingPolicy.Metadata.ShouldNotContainKey("repository_owner");
        var source = new EventStoreProviderReadinessBindingReadModel(new InMemoryReadModelStore(), new OperationalStatusSequenceReader { Head = 1 });
        await source.ApplyAsync("tenant-a", ProviderBindingActorId.Create("binding-a"), "source-1", 1, "source-digest", configured,
            TestContext.Current.CancellationToken);
        var consumed = await new ConfiguredProviderReadinessBindingReader(source, options).GetAsync(new("tenant-a", "binding-a", "corr"), TestContext.Current.CancellationToken);
        consumed.ShouldNotBeNull().NamingPolicy.PolicyRef.ShouldBe(profile.NamingPolicy.PolicyRef);
        consumed.NamingPolicy.Metadata["repository_owner"].ShouldBe("private-owner");
        consumed.BranchPolicy.PolicyRef.ShouldBe(profile.BranchPolicy.PolicyRef);
        consumed.BranchPolicy.Metadata["selected_ref"].ShouldBe("private-ref");
    }

    [Theory]
    [InlineData("tenant-b", "github", "known-profile")]
    [InlineData("tenant-a", "forgejo", "known-profile")]
    [InlineData("tenant-a", "github", "unknown-profile")]
    public async Task ProviderBindingRejectsUnknownForeignTenantAndWrongProviderProfilesBeforeConfigurationAppendAsync(string tenantId, string providerKind, string profileRef)
    {
        RecordingOrganizationProviderBindingRepository repository = new();
        FinalAclRevokingPermissions permissions = new(allowedCalls: 2);
        ConfigureProviderBindingService service = new(AuthorizationService(permissions), repository,
            new FixedTimeProvider(Now), Options.Create(new FoldersProviderBindingOptions
            {
                Profiles = new Dictionary<string, ProviderBindingProfile>
                {
                    ["known-profile"] = new() { ManagedTenantId = tenantId, ProviderKind = providerKind },
                },
            }));
        var request = new ConfigureProviderBindingServiceRequest("tenant-a", "principal-a",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [ConfigureProviderBindingService.ActionToken]),
            "binding-a", "github", "credential-a", "correlation-a", "task-a", "profile-key", null,
            new Dictionary<string, string?>(), new Dictionary<string, string?>())
        { CapabilityProfileRef = profileRef };
        var result = await service.ConfigureAsync(request, TestContext.Current.CancellationToken);
        result.Code.ShouldBe(OrganizationProviderBindingResultCode.InvalidPolicy);
        repository.EventsAppended.ShouldBe(0);
        repository.StreamNamesConstructed.ShouldBe(0);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ProviderBindingRejectsMixedDnsAfterAuthorizationAndBeforeAppend(bool authorized, bool replay)
    {
        int resolutions = 0;
        ProviderDestinationPolicy policy = new(new(), (_, _) =>
        {
            resolutions++;
            return Task.FromResult(replay && resolutions == 1
                ? new[] { IPAddress.Parse("8.8.8.8") }
                : new[] { IPAddress.Parse("8.8.8.8"), IPAddress.Loopback });
        });
        RecordingOrganizationProviderBindingRepository repository = new();
        ConfigureProviderBindingService service = new(AuthorizationService(new FinalAclRevokingPermissions(authorized ? 4 : 0)),
            replay ? new InMemoryOrganizationProviderBindingRepository() : repository, new FixedTimeProvider(Now), Options.Create(new FoldersProviderBindingOptions
            {
                Profiles = new Dictionary<string, ProviderBindingProfile>
                {
                    ["known-profile"] = new()
                    {
                        ManagedTenantId = "tenant-a",
                        ProviderKind = "forgejo",
                        NamingPolicy = new("repository-policy", new Dictionary<string, string>
                        {
                            ["authorized_base_url"] = "https://fixture.example.test",
                        }),
                    },
                },
            }), policy);
        var request = new ConfigureProviderBindingServiceRequest("tenant-a", "principal-a",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [ConfigureProviderBindingService.ActionToken]),
            "binding-a", "forgejo", "credential-a", "correlation-a", "task-a", "profile-key", null,
            new Dictionary<string, string?>(), new Dictionary<string, string?>())
        { CapabilityProfileRef = "known-profile" };

        OrganizationProviderBindingResult result = await service.ConfigureAsync(request, TestContext.Current.CancellationToken);

        if (replay)
        {
            result.Code.ShouldBe(OrganizationProviderBindingResultCode.Accepted);
            OrganizationProviderBindingResult duplicate = await service.ConfigureAsync(request, TestContext.Current.CancellationToken);
            duplicate.Code.ShouldBe(OrganizationProviderBindingResultCode.AlreadyApplied);
            resolutions.ShouldBe(1);
            return;
        }

        result.Code.ShouldBe(authorized ? OrganizationProviderBindingResultCode.InvalidPolicy : OrganizationProviderBindingResultCode.MissingPermission);
        resolutions.ShouldBe(authorized ? 1 : 0);
        repository.StreamNamesConstructed.ShouldBe(authorized ? 1 : 0);
        repository.EventsAppended.ShouldBe(0);
    }

    [Theory]
    [InlineData("dns")]
    [InlineData("cancelled-dns")]
    [InlineData("internal-timeout")]
    [InlineData("timeout-exception")]
    [InlineData("caller-cancellation")]
    [InlineData("cancelled-denial")]
    [InlineData("cancelled-final-permit")]
    public async Task ProviderBindingDoesNotAppendWhenResolutionFailsOrCallerCancels(string failure)
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        ProviderDestinationPolicy policy = new(new(), async (_, token) =>
        {
            started.TrySetResult();
            if (failure is "dns" or "cancelled-dns")
            {
                if (failure == "cancelled-dns")
                {
                    caller.Cancel();
                }

                throw new SocketException((int)SocketError.HostNotFound);
            }

            if (failure == "internal-timeout")
            {
                throw new OperationCanceledException(new CancellationToken(canceled: true));
            }

            if (failure == "timeout-exception")
            {
                throw new TimeoutException();
            }

            if (failure == "cancelled-denial")
            {
                caller.Cancel();
                throw new ProviderDestinationProhibitedException();
            }

            if (failure == "cancelled-final-permit")
            {
                return [IPAddress.Parse("8.8.8.8")];
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
            throw new InvalidOperationException();
        });
        RecordingOrganizationProviderBindingRepository repository = new();
        FinalAclRevokingPermissions permissions = new(allowedCalls: 2);
        int daprPermits = 0;
        FinalAclAllowingDapr dapr = new(() =>
        {
            if (++daprPermits == 2 && failure == "cancelled-final-permit")
            {
                caller.Cancel();
            }
        });
        ConfigureProviderBindingService service = new(AuthorizationService(permissions, dapr), repository,
            new FixedTimeProvider(Now), Options.Create(new FoldersProviderBindingOptions
            {
                Profiles = new Dictionary<string, ProviderBindingProfile>
                {
                    ["known-profile"] = new()
                    {
                        ManagedTenantId = "tenant-a",
                        ProviderKind = "forgejo",
                        NamingPolicy = new("repository-policy", new Dictionary<string, string>
                        {
                            ["authorized_base_url"] = "https://fixture.example.test",
                        }),
                    },
                },
            }), policy);
        ConfigureProviderBindingServiceRequest request = new("tenant-a", "principal-a",
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "principal-a", [ConfigureProviderBindingService.ActionToken]),
            "binding-a", "forgejo", "credential-a", "correlation-a", "task-a", "profile-key", null,
            new Dictionary<string, string?>(), new Dictionary<string, string?>())
        { CapabilityProfileRef = "known-profile" };
        Task<OrganizationProviderBindingResult> operation = service.ConfigureAsync(request, caller.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        if (failure == "caller-cancellation")
        {
            caller.Cancel();
        }

        if (failure is "caller-cancellation" or "cancelled-dns" or "cancelled-denial" or "cancelled-final-permit")
        {
            _ = await Should.ThrowAsync<OperationCanceledException>(() => operation);
        }
        else
        {
            (await operation.ConfigureAwait(true)).Code.ShouldBe(OrganizationProviderBindingResultCode.UnavailableProjection);
        }

        int expectedPermits = failure == "cancelled-final-permit" ? 2 : 1;
        permissions.Calls.ShouldBe(expectedPermits);
        daprPermits.ShouldBe(expectedPermits);
        repository.EventsAppended.ShouldBe(0);
    }

    [Fact]
    public async Task BindAsyncRejectsAclRevocationBeforeProviderCall()
    {
        FinalAclRevokingPermissions permissions = new();
        RecordingFolderRepository repository = SeededRepository();
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = BindingService(permissions, repository, resolver);

        FolderResult result = await service.BindAsync(BindRequest(), TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Code.ShouldBe(FolderResultCode.FolderAclDenied);
        resolver.ProviderCalls.ShouldBe(0);
        repository.AppendsAttempted.ShouldBe(0);
    }

    [Fact]
    public async Task BindAsyncRejectsAclRevocationAfterProviderReturns()
    {
        FinalAclRevokingPermissions permissions = new(allowedCalls: 2);
        RecordingFolderRepository repository = SeededRepository();
        RecordingProviderCapabilityResolver resolver = new(FakeGitProvider.GitHubLike());
        RepositoryBindingService service = BindingService(permissions, repository, resolver);

        FolderResult result = await service.BindAsync(BindRequest(), TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.Code.ShouldBe(FolderResultCode.FolderAclDenied);
        resolver.ProviderCalls.ShouldBe(1);
        repository.AppendsAttempted.ShouldBe(0);
    }

    private static RepositoryBindingService BindingService(
        FinalAclRevokingPermissions permissions,
        RecordingFolderRepository repository,
        RecordingProviderCapabilityResolver resolver)
        => new(
            AuthorizationService(permissions),
            new AllowingRepositoryBindingReadinessValidator(),
            new FixedProviderBindingReader(),
            resolver,
            repository,
            new FixedTimeProvider(Now));

    private static RecordingFolderRepository SeededRepository()
    {
        RecordingFolderRepository repository = new();
        FolderStreamName streamName = FolderStreamName.Create("tenant-a", "folder-a");
        FolderResult created = FolderAggregate.Handle(FolderState.Empty, FolderCommandFactory.Create());
        repository.Seed(streamName, created.Events);
        return repository;
    }

    private static BindRepositoryRequest BindRequest()
    {
        string repositoryBindingId = FolderCommandValidator.DeriveRepositoryBindingId(
            "tenant-a",
            "folder-a",
            "provider-binding-a",
            "external-repository-a",
            "branch-ref-policy-a");
        string intentFingerprint = FolderCommandValidator.Validate(new BindRepository(
            "tenant-a",
            "tenant-a",
            "folder-a",
            "v1",
            repositoryBindingId,
            "provider-binding-a",
            "external-repository-a",
            "branch-ref-policy-a",
            "tenant-installation",
            "principal-a",
            "correlation-a",
            "task-a",
            "idempotency-bind-a",
            PayloadTenantId: null)).IdempotencyFingerprint!;

        return new BindRepositoryRequest(
            "tenant-a",
            "principal-a",
            EventStoreClaimTransformEvidence.Allowed(
                "tenant-a",
                "principal-a",
                [RepositoryBindingService.ActionToken, ProviderReadinessValidationService.ReadActionToken]),
            FolderId: "folder-a",
            RequestSchemaVersion: "v1",
            ProviderBindingRef: "provider-binding-a",
            ExternalRepositoryRef: "external-repository-a",
            BranchRefPolicyRef: "branch-ref-policy-a",
            CredentialScopeClass: "tenant-installation",
            CorrelationId: "correlation-a",
            TaskId: "task-a",
            IdempotencyKey: "idempotency-bind-a",
            PayloadTenantId: null,
            ClientControlledTenantValues: new Dictionary<string, string?>(StringComparer.Ordinal),
            ClientControlledPrincipalValues: new Dictionary<string, string?>(StringComparer.Ordinal),
            IdempotencyAdmission: new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.Execute,
                intentFingerprint));
    }

    private sealed class AllowingRepositoryBindingReadinessValidator : IRepositoryBindingReadinessValidator
    {
        public Task<ProviderReadinessValidationResult> ValidateAsync(
            ProviderReadinessValidationRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ProviderReadinessValidationResult(
                ProviderReadinessResultCode.Allowed,
                "ready",
                "success",
                "none",
                Retryable: false,
                RetryAfter: null,
                RemediationCategory: "none",
                CorrelationId: "correlation-a",
                ProviderReference: "provider-binding-a",
                ProviderBindingRef: "provider-binding-a",
                CapabilityProfileRef: "profile-a",
                Evidence: null,
                new ProviderReadinessFreshness("snapshot_per_task", Now, "tenant-a:7", Stale: false),
                ProviderFailureCategory.None,
                ProviderFailureCategory.None.ToCategoryCode()));
    }

    private sealed class FixedProviderBindingReader : IProviderReadinessBindingReader
    {
        public Task<OrganizationProviderBinding?> GetAsync(
            ProviderReadinessBindingReadRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult<OrganizationProviderBinding?>(new OrganizationProviderBinding(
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
                Now.AddMinutes(-1)));
    }

    private static LayeredFolderAuthorizationService AuthorizationService(
        IFolderPermissionEvidenceProvider permissions,
        IDaprPolicyEvidenceProvider? dapr = null)
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        store.SaveAsync(new FolderTenantAccessProjection
        {
            TenantId = "tenant-a",
            Enabled = true,
            Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
            {
                ["principal-a"] = new("principal-a", "Member"),
            },
            Watermark = 7,
            ProjectionWatermark = "tenant-a:7",
            LastEventTimestamp = Now.AddMinutes(-1),
        }).GetAwaiter().GetResult();
        FixedUtcClock clock = new(Now);
        return new LayeredFolderAuthorizationService(
            new TenantAccessAuthorizer(store, clock, new TenantAccessOptions
            {
                MutationFreshnessBudget = TimeSpan.FromMinutes(5),
                DiagnosticStalenessBudget = TimeSpan.FromMinutes(5),
            }),
            permissions,
            new FinalAclAllowingValidator(),
            dapr ?? new FinalAclAllowingDapr(),
            clock);
    }
}

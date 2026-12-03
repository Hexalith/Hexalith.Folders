using System.Net;
using System.Text.Json;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.Forgejo;
using Hexalith.Folders.Testing.Providers;
using Hexalith.Folders.Testing.Time;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Providers.Forgejo;

public sealed class ForgejoProviderTests
{
    [Fact]
    public async Task DiscoversForgejoCapabilityProfileThroughInternalHttpSeam()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("forgejo-token-1234567890");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = CreateProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        ProviderCapabilityProfile profile = result.Profile.ShouldNotBeNull();
        profile.ProviderFamily.ShouldBe("forgejo");
        profile.ProviderKey.ShouldBe("forgejo");
        profile.TargetEvidence.ApiSurfaceVersion.ShouldBe("forgejo-rest-v1");
        profile.TargetEvidence.Metadata["snapshot_version"].ShouldBe("16.0.3");
        profile.Evidence["profile_source"].ShouldBe("forgejo_http_seam");
        profile.Evidence["forgejo_product_version"].ShouldBe("16.0.3");
        profile.Evidence["forgejo_snapshot_version"].ShouldBe("16.0.3");
        profile.Evidence["forgejo_drift_classification"].ShouldBe("supported");
        profile.Evidence["credential_mode"].ShouldBe("userdelegatedreference");
        profile.KnownFailureMappings["timeout_mutation"].ShouldBe("unknown_provider_outcome");
        profile.KnownFailureMappings["schema_drift_breaking"].ShouldBe("reconciliation_required");
        profile.KnownFailureMappings["endpoint_destination_prohibited"].ShouldBe("provider_validation_failed");
        profile.Operations.Select(o => o.OperationId).ShouldContain(ProviderOperationCatalog.RepositoryCreation);
        profile.Operations.Select(o => o.OperationId).ShouldContain(ProviderOperationCatalog.RepositoryBinding);
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.FileMutationSupport).Support.ShouldBe(ProviderOperationSupport.Supported);
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.FileMutationSupport)
            .Limits["maximum_path_characters"].ShouldBe("500");
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.BranchRefInspection)
            .Limits["maximum_branch_name_characters"].ShouldBe("100");
        profile.RateLimit.Metadata["header_posture"].ShouldBe("forgejo_headers_metadata_only");

        credentialResolver.Calls.ShouldBe(1);
        credentialResolver.LastRequest.ShouldNotBeNull().CredentialReferenceId.ShouldBe("credential-ref-a");
        credentialResolver.LastRequest.ShouldNotBeNull().ProviderBindingRef.ShouldBe("binding-a");
        apiClientFactory.Calls.ShouldBe(1);
        apiClient.ReadinessCalls.ShouldBe(1);
        apiClientFactory.LastRequest.ShouldNotBeNull().BaseUri.AbsoluteUri.ShouldBe("https://forgejo.example.test/");
        apiClient.LastRequest.ShouldNotBeNull().SupportedSnapshotVersion.ShouldBe("16.0.3");

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("forgejo-token-1234567890", Case.Sensitive);
        serialized.ShouldNotContain("owner-secret", Case.Sensitive);
        serialized.ShouldNotContain("repo-secret", Case.Sensitive);
    }

    [Fact]
    public async Task DeniedRepositoryDestinationDoesNotResolveTargetOrCredentialsOrCallForgejo()
    {
        RecordingForgejoCredentialResolver credentials = RecordingForgejoCredentialResolver.Success("synthetic-credential");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory factory = new(apiClient);
        SuccessfulForgejoTargetResolver targets = new();
        ForgejoProvider provider = new(credentials, factory, targets, new UnconfiguredProviderOperationSourceResolver(),
            timeProvider: TestTimeProvider(), destinationPolicy: new(new() { AllowedPorts = [8443] }));

        ProviderRepositoryCreationResult creation = await provider.CreateRepositoryAsync(CreationRequest(), TestContext.Current.CancellationToken);
        ProviderRepositoryBindingResult binding = await provider.ValidateRepositoryBindingAsync(BindingRequest(), TestContext.Current.CancellationToken);

        creation.IsSuccess.ShouldBeFalse();
        creation.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        creation.ReasonCode.ShouldBe("endpoint_destination_prohibited");
        binding.IsSuccess.ShouldBeFalse();
        binding.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        binding.ReasonCode.ShouldBe("endpoint_destination_prohibited");
        targets.CreationCalls.ShouldBe(0);
        targets.BindingCalls.ShouldBe(0);
        credentials.Calls.ShouldBe(0);
        factory.Calls.ShouldBe(0);
        apiClient.RepositoryCreationCalls.ShouldBe(0);
        apiClient.RepositoryBindingCalls.ShouldBe(0);
    }

    [Fact]
    public async Task CreatesForgejoRepositoryThroughInternalApiSeam()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("forgejo-token-1234567890");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.RepositoryBindingId.ShouldBe("repository-binding-a");
        result.ProviderBindingRef.ShouldBe("binding-a");
        result.SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();
        credentialResolver.Calls.ShouldBe(1);
        credentialResolver.LastRequest.ShouldNotBeNull().CredentialReferenceId.ShouldBe("credential-ref-a");
        credentialResolver.LastRequest.ShouldNotBeNull().ProviderBindingRef.ShouldBe("binding-a");
        apiClient.RepositoryCreationCalls.ShouldBe(1);
        apiClient.LastRepositoryCreationRequest.ShouldNotBeNull().SupportedSnapshotVersion.ShouldBe("16.0.3");
        apiClient.LastRepositoryCreationRequest.ShouldNotBeNull().SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("forgejo-token-1234567890", Case.Sensitive);
        serialized.ShouldNotContain("repo-secret", Case.Sensitive);
        serialized.ShouldNotContain("https://", Case.Sensitive);
    }

    [Fact]
    public async Task ValidatesForgejoExistingRepositoryBindingThroughInternalApiSeam()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("forgejo-token-1234567890");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.RepositoryBindingId.ShouldBe("repository-binding-a");
        result.ProviderBindingRef.ShouldBe("binding-a");
        result.SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();
        credentialResolver.Calls.ShouldBe(1);
        credentialResolver.LastRequest.ShouldNotBeNull().CredentialReferenceId.ShouldBe("credential-ref-a");
        credentialResolver.LastRequest.ShouldNotBeNull().ProviderBindingRef.ShouldBe("binding-a");
        apiClient.RepositoryBindingCalls.ShouldBe(1);
        apiClient.LastRepositoryBindingRequest.ShouldNotBeNull().SupportedSnapshotVersion.ShouldBe("16.0.3");
        apiClient.LastRepositoryBindingRequest.ShouldNotBeNull().Target.Owner.ShouldBe("forgejo-owner");
        apiClient.LastRepositoryBindingRequest.ShouldNotBeNull().Target.RepositoryName.ShouldBe("forgejo-repository");

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("forgejo-token-1234567890", Case.Sensitive);
        serialized.ShouldNotContain("repo-secret", Case.Sensitive);
        serialized.ShouldNotContain("https://", Case.Sensitive);
    }

    [Fact]
    public async Task AdmitsFreshRepositoryCreationIntentThroughToTheProvider()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("forgejo-token-1234567890");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Execute,
                    "intent-forgejo-a"),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeFalse();
        credentialResolver.Calls.ShouldBe(1);
        apiClient.RepositoryCreationCalls.ShouldBe(1);
    }

    [Fact]
    public async Task AdmitsFreshRepositoryBindingIntentThroughToTheProvider()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("forgejo-token-1234567890");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Execute,
                    "intent-forgejo-a"),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        credentialResolver.Calls.ShouldBe(1);
        apiClient.RepositoryBindingCalls.ShouldBe(1);
    }

    [Fact]
    public async Task MapsForgejoEquivalentExistingRepositoryCreationAsSuccess()
    {
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.RepositoryCreationEquivalentExisting();
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeTrue();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.None);
        apiClient.RepositoryCreationCalls.ShouldBe(1);
    }

    [Fact]
    public async Task MapsForgejoEquivalentExistingRepositoryBindingAsSuccess()
    {
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.RepositoryBindingEquivalentExisting();
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeTrue();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.None);
        apiClient.RepositoryBindingCalls.ShouldBe(1);
    }

    [Theory]
    [InlineData("ValidationFailure", ProviderFailureCategory.ProviderValidationFailed, "forgejo_validation_failed")]
    [InlineData("AuthenticationRequired", ProviderFailureCategory.ProviderAuthenticationRequired, "forgejo_authentication_required")]
    [InlineData("PermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_permission_insufficient")]
    [InlineData("NotFoundOrHidden", ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_resource_hidden_or_missing")]
    [InlineData("MissingRepository", ProviderFailureCategory.ProviderValidationFailed, "forgejo_repository_missing")]
    [InlineData("MissingBranchOrPath", ProviderFailureCategory.ProviderValidationFailed, "forgejo_branch_or_path_missing")]
    [InlineData("RepositoryConflict", ProviderFailureCategory.ProviderConflict, "forgejo_repository_conflict")]
    [InlineData("BranchProtectionConflict", ProviderFailureCategory.ProviderConflict, "forgejo_branch_protection_conflict")]
    [InlineData("RedirectCrossOrigin", ProviderFailureCategory.ProviderReadinessFailed, "forgejo_cross_origin_redirect_rejected")]
    [InlineData("RateLimit", ProviderFailureCategory.ProviderRateLimited, "forgejo_rate_limited")]
    [InlineData("ServerUnavailable", ProviderFailureCategory.ProviderUnavailable, "forgejo_server_unavailable")]
    [InlineData("TimeoutDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown")]
    [InlineData("CancellationDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_cancellation_outcome_unknown")]
    [InlineData("ObservationCancelled", ProviderFailureCategory.ProviderFailureKnown, "forgejo_observation_cancelled")]
    [InlineData("MalformedResponse", ProviderFailureCategory.ProviderFailureKnown, "forgejo_malformed_response")]
    [InlineData("UnsupportedCapability", ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_capability_unsupported")]
    [InlineData("VersionIncompatible", ProviderFailureCategory.ReconciliationRequired, "forgejo_version_incompatible")]
    [InlineData("SchemaDriftBreaking", ProviderFailureCategory.ReconciliationRequired, "forgejo_schema_drift_breaking")]
    [InlineData("UnexpectedTransportFailure", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_transport_outcome_unknown")]
    public async Task MapsForgejoRepositoryCreationFailures(
        string conditionName,
        ProviderFailureCategory expectedCategory,
        string expectedReason)
    {
        ForgejoApiFailureCondition condition = Enum.Parse<ForgejoApiFailureCondition>(conditionName);
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.RepositoryCreationFailure(condition);
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(expectedCategory);
        result.ReasonCode.ShouldBe(expectedReason);
        result.SafeRemediationCode.ShouldNotContain("repository", Case.Sensitive);
    }

    [Theory]
    [InlineData("ValidationFailure", ProviderFailureCategory.ProviderValidationFailed, "forgejo_validation_failed")]
    [InlineData("AuthenticationRequired", ProviderFailureCategory.ProviderAuthenticationRequired, "forgejo_authentication_required")]
    [InlineData("PermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_permission_insufficient")]
    [InlineData("NotFoundOrHidden", ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_resource_hidden_or_missing")]
    [InlineData("MissingRepository", ProviderFailureCategory.ProviderValidationFailed, "forgejo_repository_missing")]
    [InlineData("MissingBranchOrPath", ProviderFailureCategory.ProviderValidationFailed, "forgejo_branch_or_path_missing")]
    [InlineData("RepositoryConflict", ProviderFailureCategory.ProviderConflict, "forgejo_repository_conflict")]
    [InlineData("BranchProtectionConflict", ProviderFailureCategory.ProviderConflict, "forgejo_branch_protection_conflict")]
    [InlineData("RedirectCrossOrigin", ProviderFailureCategory.ProviderReadinessFailed, "forgejo_cross_origin_redirect_rejected")]
    [InlineData("RateLimit", ProviderFailureCategory.ProviderRateLimited, "forgejo_rate_limited")]
    [InlineData("ServerUnavailable", ProviderFailureCategory.ProviderUnavailable, "forgejo_server_unavailable")]
    [InlineData("TimeoutDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown")]
    [InlineData("CancellationDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_cancellation_outcome_unknown")]
    [InlineData("ObservationCancelled", ProviderFailureCategory.ProviderFailureKnown, "forgejo_observation_cancelled")]
    [InlineData("MalformedResponse", ProviderFailureCategory.ProviderFailureKnown, "forgejo_malformed_response")]
    [InlineData("UnsupportedCapability", ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_capability_unsupported")]
    [InlineData("VersionIncompatible", ProviderFailureCategory.ReconciliationRequired, "forgejo_version_incompatible")]
    [InlineData("SchemaDriftBreaking", ProviderFailureCategory.ReconciliationRequired, "forgejo_schema_drift_breaking")]
    [InlineData("UnexpectedTransportFailure", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_transport_outcome_unknown")]
    public async Task MapsForgejoRepositoryBindingFailures(
        string conditionName,
        ProviderFailureCategory expectedCategory,
        string expectedReason)
    {
        ForgejoApiFailureCondition condition = Enum.Parse<ForgejoApiFailureCondition>(conditionName);
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.RepositoryBindingFailure(condition);
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(expectedCategory);
        result.ReasonCode.ShouldBe(expectedReason);
        result.SafeRemediationCode.ShouldNotContain("repository", Case.Sensitive);
    }

    [Fact]
    public async Task MapsForgejoRepositoryCreationExceptionToUnknownOutcomeWithoutLeakingDetails()
    {
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.RepositoryCreationThrows(
            new TimeoutException("repo-secret-timeout"));
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome);
        result.ReasonCode.ShouldBe("forgejo_repository_creation_outcome_unknown");
        apiClient.RepositoryCreationCalls.ShouldBe(1);
        JsonSerializer.Serialize(result).ShouldNotContain("repo-secret-timeout", Case.Sensitive);
    }

    [Fact]
    public async Task MapsForgejoRepositoryBindingExceptionToUnavailableWithoutLeakingDetails()
    {
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.RepositoryBindingThrows(
            new TimeoutException("repo-secret-timeout"));
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderUnavailable);
        result.ReasonCode.ShouldBe("forgejo_server_unavailable");
        apiClient.RepositoryBindingCalls.ShouldBe(1);
        JsonSerializer.Serialize(result).ShouldNotContain("repo-secret-timeout", Case.Sensitive);
    }

    [Fact]
    public async Task UnsupportedProviderIdentityFailsBeforeCredentialOrHttpConstruction()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("token");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request() with { ProviderFamily = "github", ProviderKey = "github" },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.UnsupportedProviderCapability);
        result.ReasonCode.ShouldBe("unsupported_provider_family");
        credentialResolver.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("missing", null, "missing_forgejo_authorized_base_url")]
    [InlineData("userinfo", "https://user:password@forgejo.example.test", "endpoint_destination_prohibited")]
    [InlineData("token-query", "https://forgejo.example.test?access_token=abc", "forgejo_base_url_token_query_rejected")]
    [InlineData("other-query", "https://forgejo.example.test/root/path?safe=value", "endpoint_destination_prohibited")]
    [InlineData("port", "https://forgejo.example.test:8443/", "endpoint_destination_prohibited")]
    [InlineData("literal", "https://10.10.0.1/", "endpoint_destination_prohibited")]
    [InlineData("http", "http://forgejo.example.test", "endpoint_destination_prohibited")]
    public async Task InvalidAuthorizedBaseUrlsFailBeforeCredentialOrHttpConstruction(
        string _,
        string? authorizedBaseUrl,
        string expectedReason)
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("token");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryRequest request = Request(authorizedBaseUrl);
        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe(expectedReason);
        credentialResolver.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task StaleAuthorizationEvidenceFailsBeforeAnyProviderObservation()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("token");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request() with
            {
                AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                    "stale-authz",
                    DateTimeOffset.Parse("2026-05-24T00:00:00+00:00"),
                    "stale"),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
        result.ReasonCode.ShouldBe("authorization_evidence_stale");
        credentialResolver.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task UnsafeTargetLabelsFailBeforeCredentialLookupAndDoNotLeakSentinels()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("token");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));
        string[] sentinels =
        [
            "owner-secret",
            "repo-secret",
            "branch-secret",
            "https://user:token@forgejo.example.test/acme/repo",
            "person@example.test",
            "raw-forgejo-payload",
        ];

        ProviderCapabilityDiscoveryRequest request = Request() with
        {
            TargetEvidence = ProviderCapabilityTestData.TargetEvidence() with
            {
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["authorized_base_url"] = "https://forgejo.example.test",
                    ["owner"] = sentinels[0],
                    ["repository"] = sentinels[1],
                    ["branch"] = sentinels[2],
                    ["clone_url"] = sentinels[3],
                    ["email"] = sentinels[4],
                    ["raw_payload"] = sentinels[5],
                    ["operation_scope"] = "readiness",
                },
            },
        };

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("unsafe_forgejo_target_metadata");
        credentialResolver.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);

        string serialized = JsonSerializer.Serialize(result);
        foreach (string sentinel in sentinels)
        {
            serialized.ShouldNotContain(sentinel, Case.Sensitive);
        }
    }

    [Fact]
    public async Task CredentialResolutionFailuresShortCircuitBeforeHttpClientCreation()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Failure(
            ProviderFailureCategory.ProviderAuthenticationRequired,
            "forgejo_credential_unavailable",
            TimeSpan.FromSeconds(30));
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = CreateProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderAuthenticationRequired);
        result.ReasonCode.ShouldBe("forgejo_credential_unavailable");
        result.RetryAfter.ShouldBeNull();
        credentialResolver.Calls.ShouldBe(1);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task RepositoryCreationCredentialResolutionFailuresShortCircuitBeforeHttpClientCreation()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Failure(
            ProviderFailureCategory.ProviderConfigurationMissing,
            "provider_credential_reference_missing");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = CreateProvider(credentialResolver, apiClientFactory);

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderConfigurationMissing);
        result.ReasonCode.ShouldBe("provider_credential_reference_missing");
        credentialResolver.Calls.ShouldBe(1);
        credentialResolver.LastRequest.ShouldNotBeNull().CredentialReferenceId.ShouldBe("credential-ref-a");
        credentialResolver.LastRequest.ShouldNotBeNull().ProviderBindingRef.ShouldBe("binding-a");
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryCreationCalls.ShouldBe(0);
    }

    [Fact]
    public async Task RepositoryBindingCredentialResolutionFailuresShortCircuitBeforeHttpClientCreation()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Failure(
            ProviderFailureCategory.ProviderPermissionInsufficient,
            "provider_credential_reference_denied");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = CreateProvider(credentialResolver, apiClientFactory);

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderPermissionInsufficient);
        result.ReasonCode.ShouldBe("provider_credential_reference_denied");
        credentialResolver.Calls.ShouldBe(1);
        credentialResolver.LastRequest.ShouldNotBeNull().CredentialReferenceId.ShouldBe("credential-ref-a");
        credentialResolver.LastRequest.ShouldNotBeNull().ProviderBindingRef.ShouldBe("binding-a");
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryBindingCalls.ShouldBe(0);
    }

    [Fact]
    public async Task MalformedExpectedCanonicalRepositoryIdentityStopsBeforeCredentialResolution()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("token");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = new(
            credentialResolver,
            apiClientFactory,
            new SuccessfulForgejoTargetResolver(ResolvedTarget(expectedCanonicalRepositoryId: "001")),
            TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("resolved_provider_target_malformed");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryBindingCalls.ShouldBe(0);
    }

    [Fact]
    public async Task AuthorizationHeaderIsBearerOnlyAndTokenQueryParametersAreNeverProduced()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("token");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = CreateProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request("https://forgejo.example.test/root/path"),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        apiClientFactory.LastRequest.ShouldNotBeNull().BaseUri.Query.ShouldBeEmpty();
        apiClientFactory.LastRequest.ShouldNotBeNull().BaseUri.AbsoluteUri.ShouldNotContain("token=", Case.Insensitive);
        apiClientFactory.LastRequest.ShouldNotBeNull().BaseUri.AbsoluteUri.ShouldNotContain("access_token=", Case.Insensitive);
        apiClientFactory.CredentialWasAvailableAtCreation.ShouldBeTrue();
    }

    [Fact]
    public async Task UnsupportedSnapshotEvidenceFailsClosed()
    {
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success(
            version: new ForgejoVersionEvidence(
                "16.0.0",
                "16.0.0",
                "forgejo-rest-v1",
                "unknown-unclassified",
                "unknown-unclassified"));
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
        result.ReasonCode.ShouldBe("forgejo_snapshot_version_unsupported");
    }

    [Fact]
    public async Task UnsupportedTargetVersionFailsBeforeCredentialOrHttpConstruction()
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("token");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(targetEvidence: TargetEvidence("readiness", "16.0.4")),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
        result.ReasonCode.ShouldBe("forgejo_target_version_unsupported");
        credentialResolver.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("file_mutation")]
    [InlineData("commit")]
    [InlineData("status")]
    [InlineData("repository_creation")]
    public async Task ReadinessRequiresTheExactReadinessOperationScope(string operationScope)
    {
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("token");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        ForgejoProvider provider = CreateProvider(credentialResolver, new RecordingForgejoApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(targetEvidence: TargetEvidence(operationScope)),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("forgejo_operation_scope_mismatch");
        credentialResolver.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task UnsupportedSameFamilyLiveVersionCannotDowngradeToPinnedSnapshot()
    {
        StubHttpMessageHandler handler = new(request => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                request.RequestUri?.AbsolutePath.EndsWith("/user", StringComparison.Ordinal) == true
                    ? """{"id":7,"login":"forgejo-user"}"""
                    : """{"version":"16.0.4"}""",
                System.Text.Encoding.UTF8,
                "application/json"),
        });
        HttpClient httpClient = new(handler)
        {
            BaseAddress = new Uri("https://forgejo.example.test/"),
        };
        ForgejoHttpApiClient client = new(httpClient, httpClient.BaseAddress);

        ForgejoReadinessResult result = await client.GetReadinessAsync(
            new ForgejoReadinessRequest(
                "tenant-a",
                "organization-a",
                "binding-a",
                ProviderCredentialMode.UserDelegatedReference,
                "forgejo-rest-v1",
                "16.0.3",
                "safe-target-a",
                "correlation-a"),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.VersionIncompatible);
    }

    [Fact]
    public async Task TargetVersionSelectsTheMatchingPinnedSnapshot()
    {
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success(
            version: new ForgejoVersionEvidence(
                "15.0.7",
                "15.0.7",
                "forgejo-rest-v1",
                "supported",
                "supported"));
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(targetEvidence: TargetEvidence("readiness", "15.0.7")),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        apiClient.LastRequest.ShouldNotBeNull().SupportedSnapshotVersion.ShouldBe("15.0.7");
        result.Profile.ShouldNotBeNull().TargetEvidence.Metadata["snapshot_version"].ShouldBe("15.0.7");
        result.Profile.ShouldNotBeNull().Evidence["forgejo_snapshot_version"].ShouldBe("15.0.7");
        apiClientFactory.LastRequest.ShouldNotBeNull().BaseUri.AbsoluteUri.ShouldBe("https://forgejo.example.test/");
    }

    [Fact]
    public async Task ObservedSnapshotMustMatchAuthorizedTargetSnapshot()
    {
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success(
            version: new ForgejoVersionEvidence(
                "15.0.7",
                "15.0.7",
                "forgejo-rest-v1",
                "supported",
                "supported"));
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(targetEvidence: TargetEvidence("readiness", "16.0.3")),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
        result.ReasonCode.ShouldBe("forgejo_snapshot_version_mismatch");
    }

    [Theory]
    [InlineData("ValidationFailure", ProviderFailureCategory.ProviderValidationFailed, "forgejo_validation_failed", false)]
    [InlineData("AuthenticationRequired", ProviderFailureCategory.ProviderAuthenticationRequired, "forgejo_authentication_required", false)]
    [InlineData("PermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_permission_insufficient", false)]
    [InlineData("NotFoundOrHidden", ProviderFailureCategory.ProviderPermissionInsufficient, "forgejo_resource_hidden_or_missing", false)]
    [InlineData("MissingRepository", ProviderFailureCategory.ProviderValidationFailed, "forgejo_repository_missing", false)]
    [InlineData("MissingBranchOrPath", ProviderFailureCategory.ProviderValidationFailed, "forgejo_branch_or_path_missing", false)]
    [InlineData("RepositoryConflict", ProviderFailureCategory.ProviderConflict, "forgejo_repository_conflict", false)]
    [InlineData("BranchProtectionConflict", ProviderFailureCategory.ProviderConflict, "forgejo_branch_protection_conflict", false)]
    [InlineData("RedirectCrossOrigin", ProviderFailureCategory.ProviderReadinessFailed, "forgejo_cross_origin_redirect_rejected", false)]
    [InlineData("RateLimit", ProviderFailureCategory.ProviderRateLimited, "forgejo_rate_limited", true)]
    [InlineData("ServerUnavailable", ProviderFailureCategory.ProviderUnavailable, "forgejo_server_unavailable", true)]
    [InlineData("TimeoutDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_outcome_unknown", false)]
    [InlineData("CancellationDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_mutation_cancellation_outcome_unknown", false)]
    [InlineData("ObservationCancelled", ProviderFailureCategory.ProviderFailureKnown, "forgejo_observation_cancelled", false)]
    [InlineData("MalformedResponse", ProviderFailureCategory.ProviderFailureKnown, "forgejo_malformed_response", false)]
    [InlineData("UnsupportedCapability", ProviderFailureCategory.UnsupportedProviderCapability, "forgejo_capability_unsupported", false)]
    [InlineData("VersionIncompatible", ProviderFailureCategory.ReconciliationRequired, "forgejo_version_incompatible", false)]
    [InlineData("SchemaDriftBreaking", ProviderFailureCategory.ReconciliationRequired, "forgejo_schema_drift_breaking", false)]
    [InlineData("UnexpectedTransportFailure", ProviderFailureCategory.UnknownProviderOutcome, "forgejo_transport_outcome_unknown", false)]
    public async Task MapsForgejoFailuresToCanonicalProviderResults(
        string conditionName,
        ProviderFailureCategory expectedCategory,
        string expectedReason,
        bool expectedRetryable)
    {
        ForgejoApiFailureCondition condition = Enum.Parse<ForgejoApiFailureCondition>(conditionName);
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Failure(condition);
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(expectedCategory);
        result.ReasonCode.ShouldBe(expectedReason);
        result.Retryable.ShouldBe(expectedRetryable);
        result.SafeRemediationCode.ShouldNotContain("owner", Case.Sensitive);
        result.SafeRemediationCode.ShouldNotContain("repository", Case.Sensitive);
    }

    [Fact]
    public async Task SafeTargetFingerprintIncludesBindingAuthorizationCredentialModeBaseUrlAndSnapshot()
    {
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("token"),
            new RecordingForgejoApiClientFactory(RecordingForgejoApiClient.Success()));
        ProviderCapabilityDiscoveryRequest baseline = Request(targetEvidence: TargetEvidence("readiness"));

        string baselineFingerprint = await DiscoverSafeTargetFingerprintAsync(provider, baseline);
        string bindingFingerprint = await DiscoverSafeTargetFingerprintAsync(provider, baseline with { ProviderBindingRef = "binding-b" });
        string authorizationFingerprint = await DiscoverSafeTargetFingerprintAsync(
            provider,
            baseline with
            {
                AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                    "authz-snapshot-b",
                    DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                    "fresh"),
            });
        string credentialModeFingerprint = await DiscoverSafeTargetFingerprintAsync(
            provider,
            baseline with { CredentialModeRequirements = [ProviderCredentialMode.ServiceAccountReference] });
        string baseUrlFingerprint = await DiscoverSafeTargetFingerprintAsync(
            provider,
            Request("https://forgejo-b.example.test"));
        string basePathFingerprint = await DiscoverSafeTargetFingerprintAsync(
            provider,
            Request("https://forgejo.example.test/installation-b/"));

        bindingFingerprint.ShouldNotBe(baselineFingerprint);
        authorizationFingerprint.ShouldNotBe(baselineFingerprint);
        credentialModeFingerprint.ShouldNotBe(baselineFingerprint);
        baseUrlFingerprint.ShouldNotBe(baselineFingerprint);
        basePathFingerprint.ShouldNotBe(baselineFingerprint);
    }

    [Theory]
    [InlineData("Conflict", "idempotency_conflict")]
    [InlineData("Expired", "idempotency_key_expired")]
    public async Task DurableCreationRejectionMakesZeroTargetCredentialClientOrProviderCalls(
        string dispositionName,
        string expectedReason)
    {
        SuccessfulForgejoTargetResolver targetResolver = new();
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());
        ProviderRepositoryCreationRequest request = CreationRequest() with
        {
            IdempotencyAdmission = new ProviderIdempotencyAdmission(
                Enum.Parse<ProviderIdempotencyDisposition>(dispositionName),
                "intent-forgejo-a"),
        };

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderConflict);
        result.ReasonCode.ShouldBe(expectedReason);
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryCreationCalls.ShouldBe(0);
    }

    [Fact]
    public async Task EquivalentSuccessfulCreationReplayReturnsExactSafeEvidenceWithZeroDownstreamCalls()
    {
        const string priorFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        SuccessfulForgejoTargetResolver targetResolver = new();
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());
        ProviderRepositoryCreationRequest request = CreationRequest() with
        {
            IdempotencyAdmission = new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorSafeOutcomeFingerprint: priorFingerprint,
                PriorOperationReference: "operation-prior-a",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "42"),
        };

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeTrue();
        result.PriorSafeOutcomeFingerprint.ShouldBe(priorFingerprint);
        result.PriorOperationReference.ShouldBe("operation-prior-a");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryCreationCalls.ShouldBe(0);
    }

    [Fact]
    public async Task EquivalentUnknownBindingReplayPreservesReconciliationEvidenceWithZeroDownstreamCalls()
    {
        SuccessfulForgejoTargetResolver targetResolver = new();
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());
        ProviderRepositoryBindingRequest request = BindingRequest() with
        {
            IdempotencyAdmission = new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorReconciliationReference: "reconciliation-prior-a",
                PriorOperationReference: "operation-prior-a",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown),
        };

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome);
        result.ReasonCode.ShouldBe("forgejo_repository_binding_outcome_unknown");
        result.PriorOperationReference.ShouldBe("operation-prior-a");
        result.PriorReconciliationReference.ShouldBe("reconciliation-prior-a");
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryBindingCalls.ShouldBe(0);
    }

    [Fact]
    public async Task StaleAuthorizationPrecedesMalformedReplayEvidenceAndMakesZeroDownstreamCalls()
    {
        SuccessfulForgejoTargetResolver targetResolver = new();
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
        RecordingForgejoApiClientFactory apiClientFactory = new(RecordingForgejoApiClient.Success());
        ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());
        ProviderRepositoryCreationRequest request = CreationRequest() with
        {
            AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                "authz-stale-a",
                DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                "stale"),
            IdempotencyAdmission = new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a"),
        };

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
        result.ReasonCode.ShouldBe("authorization_evidence_stale");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task MalformedReplayEvidenceFailsBeforeTargetCredentialClientOrProviderAccess()
    {
        SuccessfulForgejoTargetResolver targetResolver = new();
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());
        ProviderRepositoryBindingRequest request = BindingRequest() with
        {
            IdempotencyAdmission = new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success),
        };

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("forgejo_replay_evidence_malformed");
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryBindingCalls.ShouldBe(0);
    }

    [Fact]
    public async Task FreshOperationsResolveOpaqueReferencesBeforeCredentialAndProviderAccess()
    {
        SuccessfulForgejoTargetResolver targetResolver = new();
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult creation = await provider.CreateRepositoryAsync(
            CreationRequest() with { RepositoryProfileRef = "profile-opaque-a" },
            TestContext.Current.CancellationToken);
        ProviderRepositoryBindingResult binding = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        creation.IsSuccess.ShouldBeTrue(creation.ReasonCode);
        binding.IsSuccess.ShouldBeTrue(binding.ReasonCode);
        targetResolver.LastCreationRequest.ShouldNotBeNull().RepositoryProfileRef.ShouldBe("profile-opaque-a");
        targetResolver.LastBindingRequest.ShouldNotBeNull().ExternalRepositoryRef.ShouldBe("external-repository-a");
        targetResolver.LastBindingRequest.ShouldNotBeNull().BranchRefPolicyRef.ShouldBe("branch-ref-policy-a");
        credentialResolver.Calls.ShouldBe(2);
        apiClientFactory.Calls.ShouldBe(2);
        apiClient.RepositoryCreationCalls.ShouldBe(1);
        apiClient.RepositoryBindingCalls.ShouldBe(1);
    }

    [Fact]
    public async Task CreationFingerprintBindsTheOpaqueRepositoryProfileReference()
    {
        ForgejoProvider provider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("provider-secret"),
            new RecordingForgejoApiClientFactory(RecordingForgejoApiClient.Success()));

        ProviderRepositoryCreationResult first = await provider.CreateRepositoryAsync(
            CreationRequest() with { RepositoryProfileRef = "profile-a" },
            TestContext.Current.CancellationToken);
        ProviderRepositoryCreationResult second = await provider.CreateRepositoryAsync(
            CreationRequest() with { RepositoryProfileRef = "profile-b" },
            TestContext.Current.CancellationToken);

        first.IsSuccess.ShouldBeTrue(first.ReasonCode);
        second.IsSuccess.ShouldBeTrue(second.ReasonCode);
        first.SafeTargetFingerprint.ShouldNotBe(second.SafeTargetFingerprint);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KnownDenialOrRateLimitReplayReturnsExactSafeTerminalEvidenceWithZeroDownstreamCalls(bool rateLimited)
    {
        ProviderFailureCategory category = rateLimited ? ProviderFailureCategory.ProviderRateLimited : ProviderFailureCategory.ProviderValidationFailed;
        string reason = rateLimited ? "forgejo_rate_limited" : "endpoint_destination_prohibited";
        TimeSpan? retryAfter = rateLimited ? TimeSpan.FromSeconds(30) : null;
        const string priorFingerprint = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        SuccessfulForgejoTargetResolver targetResolver = new();
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
        RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
        RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
        ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());
        ProviderRepositoryCreationRequest request = CreationRequest() with
        {
            IdempotencyAdmission = new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorSafeOutcomeFingerprint: priorFingerprint,
                PriorOperationReference: "operation-prior-a",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.KnownFailure,
                PriorFailureCategory: category,
                PriorReasonCode: reason,
                PriorRemediationCode: rateLimited ? "provider_rate_limited_remediation" : "provider_validation_failed_remediation",
                PriorRetryable: rateLimited,
                PriorRetryAfter: retryAfter),
        };

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(category);
        result.ReasonCode.ShouldBe(reason);
        result.RetryAfter.ShouldBe(retryAfter);
        result.PriorSafeOutcomeFingerprint.ShouldBe(priorFingerprint);
        ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
            BindingRequest() with { IdempotencyAdmission = request.IdempotencyAdmission },
            TestContext.Current.CancellationToken);
        bindingResult.IsSuccess.ShouldBeFalse();
        bindingResult.FailureCategory.ShouldBe(category);
        bindingResult.ReasonCode.ShouldBe(reason);
        bindingResult.RetryAfter.ShouldBe(retryAfter);
        bindingResult.PriorSafeOutcomeFingerprint.ShouldBe(priorFingerprint);
        targetResolver.BindingCalls.ShouldBe(0);
        apiClient.RepositoryBindingCalls.ShouldBe(0);
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryCreationCalls.ShouldBe(0);
    }

    [Fact]
    public async Task UnknownReplayRejectsUnsafePriorFingerprintBeforeDownstreamAccess()
    {
        SuccessfulForgejoTargetResolver targetResolver = new();
        RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
        RecordingForgejoApiClientFactory apiClientFactory = new(RecordingForgejoApiClient.Success());
        ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());
        ProviderRepositoryBindingRequest request = BindingRequest() with
        {
            IdempotencyAdmission = new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorSafeOutcomeFingerprint: "unsafe-prior-fingerprint",
                PriorReconciliationReference: "reconciliation-prior-a",
                PriorOperationReference: "operation-prior-a",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown),
        };

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("forgejo_replay_evidence_malformed");
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task CreationAndBindingReplayAcceptExactLengthAndRejectUnsafePriorReferences()
    {
        const string priorFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        string exact128Operation = new('r', 128);
        string exact128Reconciliation = new('c', 128);

        ProviderIdempotencyAdmission[] validAdmissions =
        [
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorSafeOutcomeFingerprint: priorFingerprint,
                PriorOperationReference: exact128Operation,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "42"),
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorReconciliationReference: exact128Reconciliation,
                PriorOperationReference: exact128Operation,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown),
        ];

        foreach (ProviderIdempotencyAdmission admission in validAdmissions)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with { IdempotencyAdmission = admission },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with { IdempotencyAdmission = admission },
                TestContext.Current.CancellationToken);

            creationResult.PriorOperationReference.ShouldBe(exact128Operation);
            bindingResult.PriorOperationReference.ShouldBe(exact128Operation);
            if (admission.PriorOutcomeDisposition == ProviderPriorOutcomeDisposition.Success)
            {
                creationResult.IsSuccess.ShouldBeTrue();
                creationResult.EquivalentExisting.ShouldBeTrue();
                bindingResult.IsSuccess.ShouldBeTrue();
                bindingResult.EquivalentExisting.ShouldBeTrue();
            }
            else
            {
                creationResult.IsSuccess.ShouldBeFalse();
                creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome);
                creationResult.PriorReconciliationReference.ShouldBe(exact128Reconciliation);
                bindingResult.IsSuccess.ShouldBeFalse();
                bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome);
                bindingResult.PriorReconciliationReference.ShouldBe(exact128Reconciliation);
            }

            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.RepositoryCreationCalls.ShouldBe(0);
            apiClient.RepositoryBindingCalls.ShouldBe(0);
        }

        string[] invalidReferences = [new string('r', 129), "operation/invalid space"];

        foreach (string invalidReference in invalidReferences)
        {
            ProviderIdempotencyAdmission[] invalidAdmissions =
            [
                new(
                    ProviderIdempotencyDisposition.EquivalentReplay,
                    "intent-forgejo-a",
                    PriorSafeOutcomeFingerprint: priorFingerprint,
                    PriorOperationReference: invalidReference,
                    PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                    PriorCanonicalRepositoryId: "42"),
                new(
                    ProviderIdempotencyDisposition.EquivalentReplay,
                    "intent-forgejo-a",
                    PriorSafeOutcomeFingerprint: priorFingerprint,
                    PriorOperationReference: invalidReference,
                    PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.KnownFailure,
                    PriorFailureCategory: ProviderFailureCategory.ProviderRateLimited,
                    PriorReasonCode: "forgejo_rate_limited",
                    PriorRemediationCode: "provider_rate_limited_remediation",
                    PriorRetryable: true,
                    PriorRetryAfter: TimeSpan.FromSeconds(30)),
                new(
                    ProviderIdempotencyDisposition.EquivalentReplay,
                    "intent-forgejo-a",
                    PriorReconciliationReference: invalidReference,
                    PriorOperationReference: "operation-prior-a",
                    PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown),
            ];

            foreach (ProviderIdempotencyAdmission admission in invalidAdmissions)
            {
                SuccessfulForgejoTargetResolver targetResolver = new();
                RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
                RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
                RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
                ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

                ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                    CreationRequest() with { IdempotencyAdmission = admission },
                    TestContext.Current.CancellationToken);
                ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                    BindingRequest() with { IdempotencyAdmission = admission },
                    TestContext.Current.CancellationToken);

                creationResult.IsSuccess.ShouldBeFalse();
                creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                creationResult.ReasonCode.ShouldBe("forgejo_replay_evidence_malformed");
                bindingResult.IsSuccess.ShouldBeFalse();
                bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                bindingResult.ReasonCode.ShouldBe("forgejo_replay_evidence_malformed");
                targetResolver.CreationCalls.ShouldBe(0);
                targetResolver.BindingCalls.ShouldBe(0);
                credentialResolver.Calls.ShouldBe(0);
                apiClientFactory.Calls.ShouldBe(0);
                apiClient.RepositoryCreationCalls.ShouldBe(0);
                apiClient.RepositoryBindingCalls.ShouldBe(0);
            }
        }
    }

    [Fact]
    public async Task CreationAndBindingAcceptOpaqueIdempotencyKeysAndRejectUnsafeKeys()
    {
        string[] validKeys = [new string('k', 256), new string('k', 512)];
        foreach (string validKey in validKeys)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with { IdempotencyKey = validKey },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with { IdempotencyKey = validKey },
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeTrue(creationResult.ReasonCode);
            bindingResult.IsSuccess.ShouldBeTrue(bindingResult.ReasonCode);
            targetResolver.CreationCalls.ShouldBe(1);
            targetResolver.BindingCalls.ShouldBe(1);
            credentialResolver.Calls.ShouldBe(2);
            apiClientFactory.Calls.ShouldBe(2);
            apiClient.RepositoryCreationCalls.ShouldBe(1);
            apiClient.RepositoryBindingCalls.ShouldBe(1);
        }

        string?[] unsafeKeys =
        [
            null,
            string.Empty,
            "   ",
            "secret-key-sentinel\rkey",
            "secret-key-sentinel\nkey",
            "secret-key-sentinel\0key",
            "secret-key-sentinel\tkey",
            "https://unsafe.example/secret-key-sentinel",
            new string('k', 513),
            "secret-key-sentinel-e\u0301",
        ];

        foreach (string? unsafeKey in unsafeKeys)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with { IdempotencyKey = unsafeKey! },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with { IdempotencyKey = unsafeKey! },
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeFalse();
            creationResult.EquivalentExisting.ShouldBeFalse();
            creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            creationResult.ReasonCode.ShouldBe("forgejo_mutation_intent_malformed");
            creationResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            creationResult.SafeTargetFingerprint.ShouldBeNull();

            bindingResult.IsSuccess.ShouldBeFalse();
            bindingResult.EquivalentExisting.ShouldBeFalse();
            bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            bindingResult.ReasonCode.ShouldBe("forgejo_mutation_intent_malformed");
            bindingResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            bindingResult.SafeTargetFingerprint.ShouldBeNull();

            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.RepositoryCreationCalls.ShouldBe(0);
            apiClient.RepositoryBindingCalls.ShouldBe(0);

            string creationJson = JsonSerializer.Serialize(creationResult);
            string bindingJson = JsonSerializer.Serialize(bindingResult);
            creationJson.ShouldNotContain("secret-key-sentinel", Case.Insensitive);
            creationJson.ShouldNotContain("://", Case.Sensitive);
            creationJson.ShouldNotContain("provider-secret", Case.Insensitive);
            bindingJson.ShouldNotContain("secret-key-sentinel", Case.Insensitive);
            bindingJson.ShouldNotContain("://", Case.Sensitive);
            bindingJson.ShouldNotContain("provider-secret", Case.Insensitive);
            if (!string.IsNullOrWhiteSpace(unsafeKey))
            {
                creationJson.ShouldNotContain(unsafeKey, Case.Sensitive);
                bindingJson.ShouldNotContain(unsafeKey, Case.Sensitive);
            }
        }
    }

    [Fact]
    public async Task CreationAndBindingReplayRejectUnsafeIdempotencyKeysEvenWithValidPriorEvidence()
    {
        const string priorFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        ProviderIdempotencyAdmission[] validReplayAdmissions =
        [
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorSafeOutcomeFingerprint: priorFingerprint,
                PriorOperationReference: "operation-prior-a",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "42"),
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-forgejo-a",
                PriorSafeOutcomeFingerprint: priorFingerprint,
                PriorReconciliationReference: "reconciliation-prior-a",
                PriorOperationReference: "operation-prior-a",
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown),
        ];

        string?[] unsafeKeys =
        [
            null,
            string.Empty,
            "   ",
            "secret-key-sentinel\r\nkey",
            "https://unsafe.example/secret-key-sentinel",
            new string('k', 513),
        ];

        foreach (ProviderIdempotencyAdmission admission in validReplayAdmissions)
        {
            foreach (string? unsafeKey in unsafeKeys)
            {
                SuccessfulForgejoTargetResolver targetResolver = new();
                RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
                RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
                RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
                ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

                ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                    CreationRequest() with { IdempotencyKey = unsafeKey!, IdempotencyAdmission = admission },
                    TestContext.Current.CancellationToken);
                ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                    BindingRequest() with { IdempotencyKey = unsafeKey!, IdempotencyAdmission = admission },
                    TestContext.Current.CancellationToken);

                creationResult.IsSuccess.ShouldBeFalse();
                creationResult.EquivalentExisting.ShouldBeFalse();
                creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                creationResult.ReasonCode.ShouldBe("forgejo_mutation_intent_malformed");
                creationResult.PriorOperationReference.ShouldBeNull();
                creationResult.PriorSafeOutcomeFingerprint.ShouldBeNull();
                creationResult.PriorReconciliationReference.ShouldBeNull();

                bindingResult.IsSuccess.ShouldBeFalse();
                bindingResult.EquivalentExisting.ShouldBeFalse();
                bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                bindingResult.ReasonCode.ShouldBe("forgejo_mutation_intent_malformed");
                bindingResult.PriorOperationReference.ShouldBeNull();
                bindingResult.PriorSafeOutcomeFingerprint.ShouldBeNull();
                bindingResult.PriorReconciliationReference.ShouldBeNull();

                targetResolver.CreationCalls.ShouldBe(0);
                targetResolver.BindingCalls.ShouldBe(0);
                credentialResolver.Calls.ShouldBe(0);
                apiClientFactory.Calls.ShouldBe(0);
                apiClient.RepositoryCreationCalls.ShouldBe(0);
                apiClient.RepositoryBindingCalls.ShouldBe(0);

                string creationJson = JsonSerializer.Serialize(creationResult);
                string bindingJson = JsonSerializer.Serialize(bindingResult);
                creationJson.ShouldNotContain("secret-key-sentinel", Case.Insensitive);
                creationJson.ShouldNotContain("://", Case.Sensitive);
                creationJson.ShouldNotContain("provider-secret", Case.Insensitive);
                bindingJson.ShouldNotContain("secret-key-sentinel", Case.Insensitive);
                bindingJson.ShouldNotContain("://", Case.Sensitive);
                bindingJson.ShouldNotContain("provider-secret", Case.Insensitive);
            }
        }
    }

    [Fact]
    public async Task CreationAndBindingAcceptValidBoundaryOpaqueFieldsAndRejectUnsafeValuesWithoutLeakage()
    {
        string validMaxOpaque = new('b', 512);
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with
                {
                    CorrelationId = validMaxOpaque,
                    RepositoryBindingId = validMaxOpaque,
                    ProviderBindingRef = validMaxOpaque,
                    CredentialReferenceId = validMaxOpaque,
                },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with
                {
                    CorrelationId = validMaxOpaque,
                    RepositoryBindingId = validMaxOpaque,
                    ProviderBindingRef = validMaxOpaque,
                    CredentialReferenceId = validMaxOpaque,
                },
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeTrue(creationResult.ReasonCode);
            creationResult.CorrelationId.ShouldBe(validMaxOpaque);
            creationResult.RepositoryBindingId.ShouldBe(validMaxOpaque);
            creationResult.ProviderBindingRef.ShouldBe(validMaxOpaque);

            bindingResult.IsSuccess.ShouldBeTrue(bindingResult.ReasonCode);
            bindingResult.CorrelationId.ShouldBe(validMaxOpaque);
            bindingResult.RepositoryBindingId.ShouldBe(validMaxOpaque);
            bindingResult.ProviderBindingRef.ShouldBe(validMaxOpaque);

            targetResolver.CreationCalls.ShouldBe(1);
            targetResolver.BindingCalls.ShouldBe(1);
            credentialResolver.Calls.ShouldBe(2);
            apiClientFactory.Calls.ShouldBe(2);
            apiClient.RepositoryCreationCalls.ShouldBe(1);
            apiClient.RepositoryBindingCalls.ShouldBe(1);
        }

        string?[] unsafeValues =
        [
            null,
            string.Empty,
            "   ",
            "secret-boundary-sentinel\r\nval",
            "secret-boundary-sentinel\0val",
            "secret-boundary-sentinel\tval",
            "https://unsafe.example/secret-boundary-sentinel",
            new string('x', 513),
            "secret-boundary-sentinel-e\u0301",
        ];

        const string priorFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        string[] fields = ["CorrelationId", "RepositoryBindingId", "ProviderBindingRef", "CredentialReferenceId"];
        ProviderIdempotencyAdmission replayAdmission = new(
            ProviderIdempotencyDisposition.EquivalentReplay,
            "intent-forgejo-a",
            PriorSafeOutcomeFingerprint: priorFingerprint,
            PriorOperationReference: "operation-prior-a",
            PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
            PriorCanonicalRepositoryId: "42");

        foreach (string field in fields)
        {
            foreach (string? unsafeValue in unsafeValues)
            {
                SuccessfulForgejoTargetResolver targetResolver = new();
                RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
                RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
                RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
                ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

                ProviderRepositoryCreationRequest creationRequest = (field switch
                {
                    "CorrelationId" => CreationRequest() with { CorrelationId = unsafeValue! },
                    "RepositoryBindingId" => CreationRequest() with { RepositoryBindingId = unsafeValue! },
                    "ProviderBindingRef" => CreationRequest() with { ProviderBindingRef = unsafeValue! },
                    _ => CreationRequest() with { CredentialReferenceId = unsafeValue! },
                }) with
                { IdempotencyAdmission = replayAdmission };

                ProviderRepositoryBindingRequest bindingRequest = (field switch
                {
                    "CorrelationId" => BindingRequest() with { CorrelationId = unsafeValue! },
                    "RepositoryBindingId" => BindingRequest() with { RepositoryBindingId = unsafeValue! },
                    "ProviderBindingRef" => BindingRequest() with { ProviderBindingRef = unsafeValue! },
                    _ => BindingRequest() with { CredentialReferenceId = unsafeValue! },
                }) with
                { IdempotencyAdmission = replayAdmission };

                ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                    creationRequest,
                    TestContext.Current.CancellationToken);
                ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                    bindingRequest,
                    TestContext.Current.CancellationToken);

                creationResult.IsSuccess.ShouldBeFalse();
                creationResult.EquivalentExisting.ShouldBeFalse();
                creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                creationResult.ReasonCode.ShouldBe("forgejo_operation_evidence_malformed");
                creationResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
                creationResult.SafeTargetFingerprint.ShouldBeNull();
                creationResult.CorrelationId.ShouldBe(field == "CorrelationId" ? string.Empty : "correlation-a");
                creationResult.RepositoryBindingId.ShouldBe(field == "RepositoryBindingId" ? string.Empty : "repository-binding-a");
                creationResult.ProviderBindingRef.ShouldBe(field == "ProviderBindingRef" ? string.Empty : "binding-a");

                bindingResult.IsSuccess.ShouldBeFalse();
                bindingResult.EquivalentExisting.ShouldBeFalse();
                bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                bindingResult.ReasonCode.ShouldBe("forgejo_operation_evidence_malformed");
                bindingResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
                bindingResult.SafeTargetFingerprint.ShouldBeNull();
                bindingResult.CorrelationId.ShouldBe(field == "CorrelationId" ? string.Empty : "correlation-a");
                bindingResult.RepositoryBindingId.ShouldBe(field == "RepositoryBindingId" ? string.Empty : "repository-binding-a");
                bindingResult.ProviderBindingRef.ShouldBe(field == "ProviderBindingRef" ? string.Empty : "binding-a");

                targetResolver.CreationCalls.ShouldBe(0);
                targetResolver.BindingCalls.ShouldBe(0);
                credentialResolver.Calls.ShouldBe(0);
                apiClientFactory.Calls.ShouldBe(0);
                apiClient.RepositoryCreationCalls.ShouldBe(0);
                apiClient.RepositoryBindingCalls.ShouldBe(0);

                string creationJson = JsonSerializer.Serialize(creationResult);
                string bindingJson = JsonSerializer.Serialize(bindingResult);
                creationJson.ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
                creationJson.ShouldNotContain("://", Case.Sensitive);
                creationJson.ShouldNotContain("provider-secret", Case.Insensitive);
                bindingJson.ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
                bindingJson.ShouldNotContain("://", Case.Sensitive);
                bindingJson.ShouldNotContain("provider-secret", Case.Insensitive);
                if (!string.IsNullOrWhiteSpace(unsafeValue))
                {
                    creationJson.ShouldNotContain(unsafeValue, Case.Sensitive);
                    bindingJson.ShouldNotContain(unsafeValue, Case.Sensitive);
                }
            }
        }

        // Earlier boundary failures (e.g. unsupported provider family) must also sanitize unsafe echoed fields.
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            const string hostile = "https://unsafe.example/secret-boundary-sentinel";
            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with
                {
                    ProviderFamily = "unsupported",
                    CorrelationId = hostile,
                    RepositoryBindingId = hostile,
                    ProviderBindingRef = hostile,
                },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with
                {
                    ProviderFamily = "unsupported",
                    CorrelationId = hostile,
                    RepositoryBindingId = hostile,
                    ProviderBindingRef = hostile,
                },
                TestContext.Current.CancellationToken);

            creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.UnsupportedProviderCapability);
            creationResult.CorrelationId.ShouldBe(string.Empty);
            creationResult.RepositoryBindingId.ShouldBe(string.Empty);
            creationResult.ProviderBindingRef.ShouldBe(string.Empty);
            JsonSerializer.Serialize(creationResult).ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);

            bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.UnsupportedProviderCapability);
            bindingResult.CorrelationId.ShouldBe(string.Empty);
            bindingResult.RepositoryBindingId.ShouldBe(string.Empty);
            bindingResult.ProviderBindingRef.ShouldBe(string.Empty);
            JsonSerializer.Serialize(bindingResult).ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
        }
    }

    [Fact]
    public async Task CreationAndBindingRejectNullEvidenceWithoutThrowing()
    {
        Func<ProviderRepositoryCreationRequest, ProviderRepositoryCreationRequest>[] creationMutations =
        [
            static request => request with { AuthorizationEvidence = null! },
            static request => request with { TargetEvidence = null! },
            static request => request with { TargetEvidence = request.TargetEvidence with { Metadata = null! } },
        ];

        Func<ProviderRepositoryBindingRequest, ProviderRepositoryBindingRequest>[] bindingMutations =
        [
            static request => request with { AuthorizationEvidence = null! },
            static request => request with { TargetEvidence = null! },
            static request => request with { TargetEvidence = request.TargetEvidence with { Metadata = null! } },
        ];

        for (int index = 0; index < creationMutations.Length; index++)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                creationMutations[index](CreationRequest()),
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                bindingMutations[index](BindingRequest()),
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeFalse();
            creationResult.EquivalentExisting.ShouldBeFalse();
            creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            creationResult.ReasonCode.ShouldBe("forgejo_operation_evidence_malformed");
            creationResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            creationResult.SafeTargetFingerprint.ShouldBeNull();
            creationResult.CorrelationId.ShouldBe("correlation-a");
            creationResult.RepositoryBindingId.ShouldBe("repository-binding-a");
            creationResult.ProviderBindingRef.ShouldBe("binding-a");

            bindingResult.IsSuccess.ShouldBeFalse();
            bindingResult.EquivalentExisting.ShouldBeFalse();
            bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            bindingResult.ReasonCode.ShouldBe("forgejo_operation_evidence_malformed");
            bindingResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            bindingResult.SafeTargetFingerprint.ShouldBeNull();
            bindingResult.CorrelationId.ShouldBe("correlation-a");
            bindingResult.RepositoryBindingId.ShouldBe("repository-binding-a");
            bindingResult.ProviderBindingRef.ShouldBe("binding-a");

            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.RepositoryCreationCalls.ShouldBe(0);
            apiClient.RepositoryBindingCalls.ShouldBe(0);
        }
    }

    [Fact]
    public async Task DiscoveryAcceptsValidBoundaryOpaqueFieldsAndRejectsUnsafeValuesWithoutLeakage()
    {
        string validMaxOpaque = new('b', 512);
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                Request() with
                {
                    ManagedTenantId = validMaxOpaque,
                    OrganizationId = validMaxOpaque,
                    ProviderBindingRef = validMaxOpaque,
                    CredentialReferenceId = validMaxOpaque,
                    ProfileSchemaVersion = validMaxOpaque,
                    CorrelationId = validMaxOpaque,
                },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeTrue(result.ReasonCode);
            result.CorrelationId.ShouldBe(validMaxOpaque);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(1);
            apiClientFactory.Calls.ShouldBe(1);
            apiClient.ReadinessCalls.ShouldBe(1);
        }

        string?[] unsafeValues =
        [
            null,
            string.Empty,
            "   ",
            "secret-boundary-sentinel\r\nval",
            "secret-boundary-sentinel\0val",
            "secret-boundary-sentinel\tval",
            "https://unsafe.example/secret-boundary-sentinel",
            new string('x', 513),
            "secret-boundary-sentinel-e\u0301",
        ];

        string[] fields =
        [
            "ManagedTenantId",
            "OrganizationId",
            "ProviderBindingRef",
            "CredentialReferenceId",
            "ProfileSchemaVersion",
            "CorrelationId",
        ];

        ProviderRepositoryBindingTargetResolutionRequest repositoryTarget = new(
            "tenant-a",
            "organization-a",
            "binding-a",
            "repository-binding-a",
            "external-repository-a",
            "external-ref-fingerprint-a",
            "branch-ref-policy-a",
            "authz-snapshot-default",
            "correlation-a");

        foreach (string field in fields)
        {
            foreach (string? unsafeValue in unsafeValues)
            {
                SuccessfulForgejoTargetResolver targetResolver = new();
                RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
                RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
                RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
                ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

                ProviderCapabilityDiscoveryRequest request = (field switch
                {
                    "ManagedTenantId" => Request() with { ManagedTenantId = unsafeValue! },
                    "OrganizationId" => Request() with { OrganizationId = unsafeValue! },
                    "ProviderBindingRef" => Request() with { ProviderBindingRef = unsafeValue! },
                    "CredentialReferenceId" => Request() with { CredentialReferenceId = unsafeValue! },
                    "ProfileSchemaVersion" => Request() with { ProfileSchemaVersion = unsafeValue! },
                    _ => Request() with { CorrelationId = unsafeValue! },
                }) with
                { RepositoryTarget = repositoryTarget };

                ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                    request,
                    TestContext.Current.CancellationToken);

                result.IsSuccess.ShouldBeFalse();
                result.Profile.ShouldBeNull();
                result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                result.ReasonCode.ShouldBe("forgejo_operation_evidence_malformed");
                result.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
                result.CorrelationId.ShouldBe(field == "CorrelationId" ? "correlation_unavailable" : "correlation-a");

                targetResolver.CreationCalls.ShouldBe(0);
                targetResolver.BindingCalls.ShouldBe(0);
                credentialResolver.Calls.ShouldBe(0);
                apiClientFactory.Calls.ShouldBe(0);
                apiClient.ReadinessCalls.ShouldBe(0);

                string serialized = JsonSerializer.Serialize(result);
                serialized.ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
                serialized.ShouldNotContain("://", Case.Sensitive);
                serialized.ShouldNotContain("provider-secret", Case.Insensitive);
                if (!string.IsNullOrWhiteSpace(unsafeValue))
                {
                    serialized.ShouldNotContain(unsafeValue, Case.Sensitive);
                }
            }
        }

        foreach (string reservedTenant in new[] { "system", "SYSTEM", " system " })
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                Request() with
                {
                    ManagedTenantId = reservedTenant,
                    RepositoryTarget = repositoryTarget,
                },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.Profile.ShouldBeNull();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            result.ReasonCode.ShouldBe("forgejo_operation_evidence_malformed");
            result.CorrelationId.ShouldBe("correlation-a");
            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.ReadinessCalls.ShouldBe(0);
        }

        foreach (string? unsafeFingerprint in unsafeValues)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                Request() with
                {
                    AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                        unsafeFingerprint!,
                        DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                        "fresh"),
                    RepositoryTarget = repositoryTarget,
                },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.Profile.ShouldBeNull();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            result.ReasonCode.ShouldBe("authorization_evidence_malformed");
            result.CorrelationId.ShouldBe("correlation-a");
            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.ReadinessCalls.ShouldBe(0);

            string serialized = JsonSerializer.Serialize(result);
            serialized.ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
            serialized.ShouldNotContain("://", Case.Sensitive);
            serialized.ShouldNotContain("provider-secret", Case.Insensitive);
        }

        // Earlier boundary failures (e.g. unsupported provider family) must also sanitize unsafe correlation IDs.
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            const string hostile = "https://unsafe.example/secret-boundary-sentinel";
            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                Request() with
                {
                    ProviderFamily = "unsupported",
                    CorrelationId = hostile,
                    RepositoryTarget = repositoryTarget,
                },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.UnsupportedProviderCapability);
            result.ReasonCode.ShouldBe("unsupported_provider_family");
            result.CorrelationId.ShouldBe("correlation_unavailable");
            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.ReadinessCalls.ShouldBe(0);
            JsonSerializer.Serialize(result).ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
        }
    }

    [Fact]
    public async Task DiscoveryRejectsNullEvidenceWithoutThrowing()
    {
        Func<ProviderCapabilityDiscoveryRequest, ProviderCapabilityDiscoveryRequest>[] mutations =
        [
            static request => request with { AuthorizationEvidence = null! },
            static request => request with { TargetEvidence = null! },
            static request => request with { TargetEvidence = request.TargetEvidence with { Metadata = null! } },
        ];

        ProviderRepositoryBindingTargetResolutionRequest repositoryTarget = new(
            "tenant-a",
            "organization-a",
            "binding-a",
            "repository-binding-a",
            "external-repository-a",
            "external-ref-fingerprint-a",
            "branch-ref-policy-a",
            "authz-snapshot-default",
            "correlation-a");

        foreach (Func<ProviderCapabilityDiscoveryRequest, ProviderCapabilityDiscoveryRequest> mutate in mutations)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                mutate(Request()) with { RepositoryTarget = repositoryTarget },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.Profile.ShouldBeNull();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            result.ReasonCode.ShouldBe("forgejo_operation_evidence_malformed");
            result.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            result.CorrelationId.ShouldBe("correlation-a");

            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.ReadinessCalls.ShouldBe(0);
        }
    }

    [Fact]
    public async Task CreationAndBindingValidateAuthorizationEvidenceFingerprintAndCapturedAtBeforeReplayOrProviderAccess()
    {
        DateTimeOffset now = DateTimeOffset.Parse("2026-05-24T07:01:00+00:00");
        string validMaxFingerprint = new('f', 512);

        ProviderAuthorizationEvidenceSnapshot[] validEvidence =
        [
            new(validMaxFingerprint, now, "fresh"),
            new("authz-boundary-5min", now - TimeSpan.FromMinutes(5), "fresh"),
        ];

        foreach (ProviderAuthorizationEvidenceSnapshot evidence in validEvidence)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(now));

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with { AuthorizationEvidence = evidence },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with { AuthorizationEvidence = evidence },
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeTrue(creationResult.ReasonCode);
            bindingResult.IsSuccess.ShouldBeTrue(bindingResult.ReasonCode);
            targetResolver.CreationCalls.ShouldBe(1);
            targetResolver.BindingCalls.ShouldBe(1);
            credentialResolver.Calls.ShouldBe(2);
            apiClientFactory.Calls.ShouldBe(2);
            apiClient.RepositoryCreationCalls.ShouldBe(1);
            apiClient.RepositoryBindingCalls.ShouldBe(1);
        }

        ProviderIdempotencyAdmission replayAdmission = new(
            ProviderIdempotencyDisposition.EquivalentReplay,
            "intent-forgejo-a",
            PriorSafeOutcomeFingerprint: new string('a', 64),
            PriorOperationReference: "operation-prior-a",
            PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
            PriorCanonicalRepositoryId: "101");

        string?[] unsafeFingerprints =
        [
            null,
            string.Empty,
            "   ",
            "secret-authz-sentinel\r\nval",
            "secret-authz-sentinel\0val",
            "secret-authz-sentinel\tval",
            "https://unsafe.example/secret-authz-sentinel",
            new string('f', 513),
            "secret-authz-sentinel-e\u0301",
        ];

        foreach (string? unsafeFingerprint in unsafeFingerprints)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(now));

            ProviderAuthorizationEvidenceSnapshot malformedEvidence = new(
                unsafeFingerprint!,
                now,
                "fresh");

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with
                {
                    AuthorizationEvidence = malformedEvidence,
                    IdempotencyAdmission = replayAdmission,
                },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with
                {
                    AuthorizationEvidence = malformedEvidence,
                    IdempotencyAdmission = replayAdmission,
                },
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeFalse();
            creationResult.EquivalentExisting.ShouldBeFalse();
            creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            creationResult.ReasonCode.ShouldBe("authorization_evidence_malformed");
            creationResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            creationResult.SafeTargetFingerprint.ShouldBeNull();
            creationResult.PriorOperationReference.ShouldBeNull();
            creationResult.PriorSafeOutcomeFingerprint.ShouldBeNull();

            bindingResult.IsSuccess.ShouldBeFalse();
            bindingResult.EquivalentExisting.ShouldBeFalse();
            bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            bindingResult.ReasonCode.ShouldBe("authorization_evidence_malformed");
            bindingResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            bindingResult.SafeTargetFingerprint.ShouldBeNull();
            bindingResult.PriorOperationReference.ShouldBeNull();
            bindingResult.PriorSafeOutcomeFingerprint.ShouldBeNull();

            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.RepositoryCreationCalls.ShouldBe(0);
            apiClient.RepositoryBindingCalls.ShouldBe(0);

            string creationJson = JsonSerializer.Serialize(creationResult);
            string bindingJson = JsonSerializer.Serialize(bindingResult);
            creationJson.ShouldNotContain("secret-authz-sentinel", Case.Insensitive);
            creationJson.ShouldNotContain("://", Case.Sensitive);
            creationJson.ShouldNotContain("provider-secret", Case.Insensitive);
            bindingJson.ShouldNotContain("secret-authz-sentinel", Case.Insensitive);
            bindingJson.ShouldNotContain("://", Case.Sensitive);
            bindingJson.ShouldNotContain("provider-secret", Case.Insensitive);
            if (!string.IsNullOrWhiteSpace(unsafeFingerprint))
            {
                creationJson.ShouldNotContain(unsafeFingerprint, Case.Sensitive);
                bindingJson.ShouldNotContain(unsafeFingerprint, Case.Sensitive);
            }
        }

        DateTimeOffset[] malformedTimestamps =
        [
            default,
            now.AddTicks(1),
            now.AddMinutes(1),
        ];

        foreach (DateTimeOffset malformedTimestamp in malformedTimestamps)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(now));

            ProviderAuthorizationEvidenceSnapshot malformedEvidence = new(
                "authz-snapshot-default",
                malformedTimestamp,
                "fresh");

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with
                {
                    AuthorizationEvidence = malformedEvidence,
                    IdempotencyAdmission = replayAdmission,
                },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with
                {
                    AuthorizationEvidence = malformedEvidence,
                    IdempotencyAdmission = replayAdmission,
                },
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeFalse();
            creationResult.EquivalentExisting.ShouldBeFalse();
            creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            creationResult.ReasonCode.ShouldBe("authorization_evidence_malformed");
            creationResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            creationResult.SafeTargetFingerprint.ShouldBeNull();
            creationResult.PriorOperationReference.ShouldBeNull();

            bindingResult.IsSuccess.ShouldBeFalse();
            bindingResult.EquivalentExisting.ShouldBeFalse();
            bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            bindingResult.ReasonCode.ShouldBe("authorization_evidence_malformed");
            bindingResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            bindingResult.SafeTargetFingerprint.ShouldBeNull();
            bindingResult.PriorOperationReference.ShouldBeNull();

            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.RepositoryCreationCalls.ShouldBe(0);
            apiClient.RepositoryBindingCalls.ShouldBe(0);
        }

        DateTimeOffset[] staleTimestamps =
        [
            now - TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1),
            now - TimeSpan.FromMinutes(6),
        ];

        foreach (DateTimeOffset staleTimestamp in staleTimestamps)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(now));

            ProviderAuthorizationEvidenceSnapshot staleEvidence = new(
                "authz-snapshot-default",
                staleTimestamp,
                "fresh");

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with
                {
                    AuthorizationEvidence = staleEvidence,
                    IdempotencyAdmission = replayAdmission,
                },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with
                {
                    AuthorizationEvidence = staleEvidence,
                    IdempotencyAdmission = replayAdmission,
                },
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeFalse();
            creationResult.EquivalentExisting.ShouldBeFalse();
            creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
            creationResult.ReasonCode.ShouldBe("authorization_evidence_stale");
            creationResult.SafeRemediationCode.ShouldBe("reconciliation_required_remediation");
            creationResult.SafeTargetFingerprint.ShouldBeNull();
            creationResult.PriorOperationReference.ShouldBeNull();

            bindingResult.IsSuccess.ShouldBeFalse();
            bindingResult.EquivalentExisting.ShouldBeFalse();
            bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
            bindingResult.ReasonCode.ShouldBe("authorization_evidence_stale");
            bindingResult.SafeRemediationCode.ShouldBe("reconciliation_required_remediation");
            bindingResult.SafeTargetFingerprint.ShouldBeNull();
            bindingResult.PriorOperationReference.ShouldBeNull();

            targetResolver.CreationCalls.ShouldBe(0);
            targetResolver.BindingCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.RepositoryCreationCalls.ShouldBe(0);
            apiClient.RepositoryBindingCalls.ShouldBe(0);
        }
    }

    [Fact]
    public async Task CreationAllowsEmptyOrSafeRepositoryProfileRefAndRejectsUnsafeValuesBeforeReplayOrProviderAccess()
    {
        string[] validProfiles =
        [
            string.Empty,
            "repository-profile-a",
            new string('p', 512),
        ];

        foreach (string validProfile in validProfiles)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
                CreationRequest() with { RepositoryProfileRef = validProfile },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeTrue(result.ReasonCode);
            targetResolver.CreationCalls.ShouldBe(1);
            targetResolver.LastCreationRequest.ShouldNotBeNull().RepositoryProfileRef.ShouldBe(validProfile);
            credentialResolver.Calls.ShouldBe(1);
            apiClientFactory.Calls.ShouldBe(1);
            apiClient.RepositoryCreationCalls.ShouldBe(1);
        }

        ProviderIdempotencyAdmission replayAdmission = new(
            ProviderIdempotencyDisposition.EquivalentReplay,
            "intent-forgejo-a",
            PriorSafeOutcomeFingerprint: new string('a', 64),
            PriorOperationReference: "operation-prior-a",
            PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
            PriorCanonicalRepositoryId: "101");

        string[] unsafeProfiles =
        [
            "   ",
            "secret-profile-sentinel\r\nval",
            "secret-profile-sentinel\0val",
            "secret-profile-sentinel\tval",
            "https://unsafe.example/secret-profile-sentinel",
            new string('p', 513),
            "secret-profile-sentinel-e\u0301",
        ];

        foreach (string unsafeProfile in unsafeProfiles)
        {
            SuccessfulForgejoTargetResolver targetResolver = new();
            RecordingForgejoCredentialResolver credentialResolver = RecordingForgejoCredentialResolver.Success("provider-secret");
            RecordingForgejoApiClient apiClient = RecordingForgejoApiClient.Success();
            RecordingForgejoApiClientFactory apiClientFactory = new(apiClient);
            ForgejoProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
                CreationRequest() with
                {
                    RepositoryProfileRef = unsafeProfile,
                    IdempotencyAdmission = replayAdmission,
                },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.EquivalentExisting.ShouldBeFalse();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            result.ReasonCode.ShouldBe("forgejo_operation_evidence_malformed");
            result.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            result.SafeTargetFingerprint.ShouldBeNull();
            result.PriorOperationReference.ShouldBeNull();
            result.PriorSafeOutcomeFingerprint.ShouldBeNull();

            targetResolver.CreationCalls.ShouldBe(0);
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.RepositoryCreationCalls.ShouldBe(0);

            string serialized = JsonSerializer.Serialize(result);
            serialized.ShouldNotContain("secret-profile-sentinel", Case.Insensitive);
            serialized.ShouldNotContain("://", Case.Sensitive);
            serialized.ShouldNotContain("provider-secret", Case.Insensitive);
            if (!string.IsNullOrWhiteSpace(unsafeProfile))
            {
                serialized.ShouldNotContain(unsafeProfile, Case.Sensitive);
            }
        }
    }

    [Fact]
    public async Task ApiSuccessWithoutCanonicalIdentityFailsClosed()
    {
        ForgejoProvider creationProvider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("provider-secret"),
            new RecordingForgejoApiClientFactory(RecordingForgejoApiClient.RepositoryCreationSuccessWithCanonical("invalid")));
        ForgejoProvider bindingProvider = CreateProvider(
            RecordingForgejoCredentialResolver.Success("provider-secret"),
            new RecordingForgejoApiClientFactory(RecordingForgejoApiClient.RepositoryBindingSuccessWithCanonical(null)));

        ProviderRepositoryCreationResult creation = await creationProvider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);
        ProviderRepositoryBindingResult binding = await bindingProvider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        creation.IsSuccess.ShouldBeFalse();
        creation.ReasonCode.ShouldBe("forgejo_canonical_repository_identity_malformed");
        binding.IsSuccess.ShouldBeFalse();
        binding.ReasonCode.ShouldBe("forgejo_canonical_repository_identity_malformed");
    }

    [Fact]
    public async Task ClientFactoryCancellationBeforeCreateDispatchIsKnownAndNotUnknown()
    {
        ForgejoProvider provider = new(
            RecordingForgejoCredentialResolver.Success("provider-secret"),
            new ThrowingForgejoApiClientFactory(new OperationCanceledException("pre-dispatch")),
            new SuccessfulForgejoTargetResolver(),
            TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderFailureKnown);
        result.ReasonCode.ShouldBe("forgejo_cancellation_before_dispatch");
    }

    [Fact]
    public async Task ClientFactoryFailureBeforeCreateDispatchIsUnavailableAndNotUnknown()
    {
        ForgejoProvider provider = new(
            RecordingForgejoCredentialResolver.Success("provider-secret"),
            new ThrowingForgejoApiClientFactory(new InvalidOperationException("pre-dispatch")),
            new SuccessfulForgejoTargetResolver(),
            TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderUnavailable);
        result.ReasonCode.ShouldBe("forgejo_server_unavailable");
    }

    [Fact]
    public async Task ClientFactoryCancellationBeforeBindingObservationIsKnownAndNotUnknown()
    {
        ForgejoProvider provider = new(
            RecordingForgejoCredentialResolver.Success("provider-secret"),
            new ThrowingForgejoApiClientFactory(new OperationCanceledException("pre-observation")),
            new SuccessfulForgejoTargetResolver(),
            TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderFailureKnown);
        result.ReasonCode.ShouldBe("forgejo_observation_cancelled");
    }

    [Fact]
    public async Task HttpApiClientMapsVersionEndpointToMetadataOnlyReadiness()
    {
        StubHttpMessageHandler handler = new(request => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                request.RequestUri?.AbsolutePath.EndsWith("/user", StringComparison.Ordinal) == true
                    ? """{"id":7,"login":"forgejo-user"}"""
                    : """{"version":"16.0.3"}""",
                System.Text.Encoding.UTF8,
                "application/json"),
        });
        HttpClient httpClient = new(handler)
        {
            BaseAddress = new Uri("https://forgejo.example.test/"),
        };
        ForgejoHttpApiClient client = new(httpClient, httpClient.BaseAddress);

        ForgejoReadinessResult result = await client.GetReadinessAsync(
            new ForgejoReadinessRequest(
                "tenant-a",
                "organization-a",
                "binding-a",
                ProviderCredentialMode.UserDelegatedReference,
                "forgejo-rest-v1",
                "16.0.3",
                "safe-target-a",
                "correlation-a"),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Version.ShouldNotBeNull().SnapshotVersion.ShouldBe("16.0.3");
        result.Permissions.ShouldNotBeNull().SupportsRepositoryCreation.ShouldBeTrue();
        handler.LastRequestUri.ShouldNotBeNull().AbsoluteUri.ShouldBe("https://forgejo.example.test/api/v1/version");
        handler.LastRequestUri.ShouldNotBeNull().Query.ShouldBeEmpty();
    }

    [Fact]
    public async Task HttpApiClientRejectsCrossOriginRedirectWithoutFollowingCredentials()
    {
        StubHttpMessageHandler handler = new(_ =>
        {
            HttpResponseMessage response = new(HttpStatusCode.Redirect)
            {
                Headers =
                {
                    Location = new Uri("https://other.example.test/api/v1/version"),
                },
            };
            return response;
        });
        HttpClient httpClient = new(handler)
        {
            BaseAddress = new Uri("https://forgejo.example.test/"),
        };
        ForgejoHttpApiClient client = new(httpClient, httpClient.BaseAddress);

        ForgejoReadinessResult result = await client.GetReadinessAsync(
            new ForgejoReadinessRequest(
                "tenant-a",
                "organization-a",
                "binding-a",
                ProviderCredentialMode.UserDelegatedReference,
                "forgejo-rest-v1",
                "16.0.3",
                "safe-target-a",
                "correlation-a"),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.RedirectCrossOrigin);
        handler.Calls.ShouldBe(1);
    }

    private static ForgejoProvider CreateProvider(
        IForgejoCredentialResolver credentialResolver,
        IForgejoApiClientFactory apiClientFactory)
        => new(
            credentialResolver,
            apiClientFactory,
            new SuccessfulForgejoTargetResolver(),
            TestTimeProvider());

    private static TimeProvider TestTimeProvider()
        => new FixedTimeProvider(DateTimeOffset.Parse("2026-05-24T07:01:00+00:00"));

    private static ProviderRepositoryResolvedTarget ResolvedTarget(
        string? expectedCanonicalRepositoryId = null,
        bool equivalentExistingAuthorized = false,
        ProviderRepositoryRefKind refKind = ProviderRepositoryRefKind.Branch)
        => new(
            Owner: "forgejo-owner",
            RepositoryName: "forgejo-repository",
            Visibility: ProviderRepositoryVisibility.Private,
            DefaultBranch: "main",
            SelectedRef: "main",
            RequireProtectedRef: true,
            RequireContentsPermission: true,
            RequireAdministrationPermission: true,
            ExpectedCanonicalRepositoryId: expectedCanonicalRepositoryId,
            EquivalentExistingAuthorized: equivalentExistingAuthorized,
            SelectedRefKind: refKind);

    private static async Task<string> DiscoverSafeTargetFingerprintAsync(
        ForgejoProvider provider,
        ProviderCapabilityDiscoveryRequest request)
    {
        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request,
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        return result.Profile.ShouldNotBeNull().TargetEvidence.Metadata["safe_target_fingerprint"];
    }

    private static ProviderTargetEvidence TargetEvidence(string operationScope, string productVersion = "16.0.3")
        => ProviderCapabilityTestData.TargetEvidence(productVersion) with
        {
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["authorized_base_url"] = "https://forgejo.example.test",
                ["safe_target_fingerprint"] = "safe-target-a",
                ["operation_scope"] = operationScope,
            },
        };

    private static ProviderCapabilityDiscoveryRequest Request(
        string? authorizedBaseUrl = "https://forgejo.example.test",
        ProviderTargetEvidence? targetEvidence = null)
    {
        ProviderTargetEvidence evidence = targetEvidence ?? ProviderCapabilityTestData.TargetEvidence("16.0.3") with
        {
            Metadata = authorizedBaseUrl is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["safe_target_fingerprint"] = "safe-target-a",
                    ["operation_scope"] = "readiness",
                }
                : new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["authorized_base_url"] = authorizedBaseUrl,
                    ["safe_target_fingerprint"] = "safe-target-a",
                    ["operation_scope"] = "readiness",
                },
        };

        return ProviderCapabilityTestData.Request(
            providerFamily: "forgejo",
            providerKey: "forgejo",
            targetEvidence: evidence) with
        {
            CredentialModeRequirements = [ProviderCredentialMode.UserDelegatedReference],
            AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                "authz-snapshot-default",
                DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                "fresh"),
        };
    }

    private static ProviderRepositoryCreationRequest CreationRequest()
        => new(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            ProviderBindingRef: "binding-a",
            CredentialReferenceId: "credential-ref-a",
            RepositoryBindingId: "repository-binding-a",
            ProviderFamily: "forgejo",
            ProviderKey: "forgejo",
            TargetEvidence: TargetEvidence("repository_creation"),
            CredentialModeRequirements: [ProviderCredentialMode.UserDelegatedReference],
            AuthorizationEvidence: new ProviderAuthorizationEvidenceSnapshot(
                "authz-snapshot-default",
                DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                "fresh"),
            CorrelationId: "correlation-a",
            IdempotencyKey: "idempotency-binding-a",
            IdempotencyAdmission: new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.Fresh,
                "intent-forgejo-a"));

    private static ProviderRepositoryBindingRequest BindingRequest()
        => new(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            ProviderBindingRef: "binding-a",
            CredentialReferenceId: "credential-ref-a",
            RepositoryBindingId: "repository-binding-a",
            ExternalRepositoryRef: "external-repository-a",
            ExternalRepositoryRefFingerprint: "external-ref-fingerprint-a",
            BranchRefPolicyRef: "branch-ref-policy-a",
            ProviderFamily: "forgejo",
            ProviderKey: "forgejo",
            TargetEvidence: TargetEvidence("existing_repository_binding"),
            CredentialModeRequirements: [ProviderCredentialMode.UserDelegatedReference],
            AuthorizationEvidence: new ProviderAuthorizationEvidenceSnapshot(
                "authz-snapshot-default",
                DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                "fresh"),
            CorrelationId: "correlation-a",
            IdempotencyKey: "idempotency-binding-a",
            IdempotencyAdmission: new ProviderIdempotencyAdmission(
                ProviderIdempotencyDisposition.Fresh,
                "intent-forgejo-a"));

    private sealed class RecordingForgejoCredentialResolver : IForgejoCredentialResolver
    {
        private readonly ForgejoCredentialResolutionResult _result;

        private RecordingForgejoCredentialResolver(ForgejoCredentialResolutionResult result)
        {
            _result = result;
        }

        public int Calls { get; private set; }

        public ForgejoCredentialResolutionRequest? LastRequest { get; private set; }

        public static RecordingForgejoCredentialResolver Success(string token)
            => new(ForgejoCredentialResolutionResult.Success(ForgejoCredentialLease.CreateForTesting(token)));

        public static RecordingForgejoCredentialResolver Failure(
            ProviderFailureCategory category,
            string reasonCode,
            TimeSpan? retryAfter = null)
            => new(ForgejoCredentialResolutionResult.Failure(category, reasonCode, retryAfter));

        public ValueTask<ForgejoCredentialResolutionResult> ResolveAsync(
            ForgejoCredentialResolutionRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            LastRequest = request;
            return ValueTask.FromResult(_result);
        }
    }

    private sealed class SuccessfulForgejoTargetResolver(
        ProviderRepositoryResolvedTarget? resolvedTarget = null) : IProviderRepositoryTargetResolver
    {
        public int CreationCalls { get; private set; }

        public int BindingCalls { get; private set; }

        public ProviderRepositoryCreationTargetResolutionRequest? LastCreationRequest { get; private set; }

        public ProviderRepositoryBindingTargetResolutionRequest? LastBindingRequest { get; private set; }

        public ValueTask<ProviderRepositoryTargetResolutionResult> ResolveCreationAsync(
            ProviderRepositoryCreationTargetResolutionRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreationCalls++;
            LastCreationRequest = request;
            return ValueTask.FromResult(ProviderRepositoryTargetResolutionResult.Success(resolvedTarget ?? ResolvedTarget()));
        }

        public ValueTask<ProviderRepositoryTargetResolutionResult> ResolveBindingAsync(
            ProviderRepositoryBindingTargetResolutionRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BindingCalls++;
            LastBindingRequest = request;
            return ValueTask.FromResult(ProviderRepositoryTargetResolutionResult.Success(resolvedTarget ?? ResolvedTarget()));
        }
    }

    private sealed class RecordingForgejoApiClientFactory : IForgejoApiClientFactory
    {
        private readonly RecordingForgejoApiClient _apiClient;

        public RecordingForgejoApiClientFactory(RecordingForgejoApiClient apiClient)
        {
            _apiClient = apiClient;
        }

        public int Calls { get; private set; }

        public ForgejoApiClientRequest? LastRequest { get; private set; }

        public bool CredentialWasAvailableAtCreation { get; private set; }

        public ValueTask<IForgejoApiClient> CreateAsync(
            ForgejoApiClientRequest request,
            ForgejoCredentialLease credential,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            LastRequest = request;
            CredentialWasAvailableAtCreation = !string.IsNullOrWhiteSpace(credential.AccessToken);
            return ValueTask.FromResult<IForgejoApiClient>(_apiClient);
        }
    }

    private sealed class RecordingForgejoApiClient : IForgejoApiClient
    {
        private readonly ForgejoReadinessResult _result;
        private readonly Exception? _repositoryCreationException;
        private readonly ForgejoRepositoryCreationResult? _repositoryCreationResult;
        private readonly Exception? _repositoryBindingException;
        private readonly ForgejoRepositoryBindingResult? _repositoryBindingResult;

        private RecordingForgejoApiClient(
            ForgejoReadinessResult result,
            ForgejoRepositoryCreationResult? repositoryCreationResult = null,
            Exception? repositoryCreationException = null,
            ForgejoRepositoryBindingResult? repositoryBindingResult = null,
            Exception? repositoryBindingException = null)
        {
            _result = result;
            _repositoryCreationResult = repositoryCreationResult;
            _repositoryCreationException = repositoryCreationException;
            _repositoryBindingResult = repositoryBindingResult;
            _repositoryBindingException = repositoryBindingException;
        }

        public int ReadinessCalls { get; private set; }

        public int RepositoryCreationCalls { get; private set; }

        public int RepositoryBindingCalls { get; private set; }

        public ForgejoReadinessRequest? LastRequest { get; private set; }

        public ForgejoRepositoryCreationRequest? LastRepositoryCreationRequest { get; private set; }

        public ForgejoRepositoryBindingRequest? LastRepositoryBindingRequest { get; private set; }

        public static RecordingForgejoApiClient Success(ForgejoVersionEvidence? version = null)
            => new(ForgejoReadinessResult.Success(
                version ?? new ForgejoVersionEvidence(
                    "16.0.3",
                    "16.0.3",
                    "forgejo-rest-v1",
                    "supported",
                    "supported"),
                new ForgejoPermissionEvidence(
                    SupportsRepositoryCreation: true,
                    SupportsRepositoryBinding: true,
                    SupportsBranchRefInspection: true,
                    SupportsFileMutation: true,
                    SupportsCommit: true,
                    SupportsStatus: true,
                    SupportsMetadata: true,
                    SupportsPagination: true,
                    SupportsContentsApi: true,
                    RequiredScopePosture: "repository_contents_status_scope"),
                new ForgejoRateLimitEvidence(
                    "bounded",
                    Retryable: true,
                    TimeSpan.FromSeconds(120),
                    "forgejo_headers_metadata_only")));

        public static RecordingForgejoApiClient Failure(ForgejoApiFailureCondition condition)
            => new(ForgejoReadinessResult.Failure(
                condition,
                condition is ForgejoApiFailureCondition.RateLimit ? TimeSpan.FromSeconds(120) : null));

        public static RecordingForgejoApiClient RepositoryCreationFailure(ForgejoApiFailureCondition condition)
            => new(
                Success()._result,
                ForgejoRepositoryCreationResult.Failure(
                    condition,
                    condition is ForgejoApiFailureCondition.RateLimit ? TimeSpan.FromSeconds(120) : null));

        public static RecordingForgejoApiClient RepositoryCreationEquivalentExisting()
            => new(Success()._result, ForgejoRepositoryCreationResult.Success(equivalentExisting: true, canonicalRepositoryId: "42"));

        public static RecordingForgejoApiClient RepositoryCreationThrows(Exception exception)
            => new(Success()._result, repositoryCreationException: exception);

        public static RecordingForgejoApiClient RepositoryCreationSuccessWithCanonical(string? canonicalRepositoryId)
            => new(Success()._result, ForgejoRepositoryCreationResult.Success(canonicalRepositoryId: canonicalRepositoryId));

        public static RecordingForgejoApiClient RepositoryBindingFailure(ForgejoApiFailureCondition condition)
            => new(
                Success()._result,
                repositoryBindingResult: ForgejoRepositoryBindingResult.Failure(
                    condition,
                    condition is ForgejoApiFailureCondition.RateLimit ? TimeSpan.FromSeconds(120) : null));

        public static RecordingForgejoApiClient RepositoryBindingEquivalentExisting()
            => new(
                Success()._result,
                repositoryBindingResult: ForgejoRepositoryBindingResult.Success(equivalentExisting: true, canonicalRepositoryId: "42"));

        public static RecordingForgejoApiClient RepositoryBindingThrows(Exception exception)
            => new(Success()._result, repositoryBindingException: exception);

        public static RecordingForgejoApiClient RepositoryBindingSuccessWithCanonical(string? canonicalRepositoryId)
            => new(
                Success()._result,
                repositoryBindingResult: ForgejoRepositoryBindingResult.Success(canonicalRepositoryId: canonicalRepositoryId));

        public Task<ForgejoReadinessResult> GetReadinessAsync(
            ForgejoReadinessRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadinessCalls++;
            LastRequest = request;
            return Task.FromResult(_result);
        }

        public Task<ForgejoRepositoryCreationResult> CreateRepositoryAsync(
            ForgejoRepositoryCreationRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RepositoryCreationCalls++;
            LastRepositoryCreationRequest = request;
            if (_repositoryCreationException is not null)
            {
                throw _repositoryCreationException;
            }

            return Task.FromResult(_repositoryCreationResult ?? ForgejoRepositoryCreationResult.Success(canonicalRepositoryId: "42"));
        }

        public Task<ForgejoRepositoryBindingResult> ValidateRepositoryBindingAsync(
            ForgejoRepositoryBindingRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RepositoryBindingCalls++;
            LastRepositoryBindingRequest = request;
            if (_repositoryBindingException is not null)
            {
                throw _repositoryBindingException;
            }

            return Task.FromResult(_repositoryBindingResult ?? ForgejoRepositoryBindingResult.Success(canonicalRepositoryId: "42"));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ThrowingForgejoApiClientFactory(Exception exception) : IForgejoApiClientFactory
    {
        public ValueTask<IForgejoApiClient> CreateAsync(
            ForgejoApiClientRequest request,
            ForgejoCredentialLease credential,
            CancellationToken cancellationToken = default)
            => ValueTask.FromException<IForgejoApiClient>(exception);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responseFactory;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        {
            _responseFactory = responseFactory;
        }

        public int Calls { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            LastRequestUri = request.RequestUri;
            return Task.FromResult(_responseFactory(request));
        }
    }
}

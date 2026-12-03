using System.Text.Json;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.GitHub;
using Hexalith.Folders.Testing.Providers;
using Hexalith.Folders.Testing.Time;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Providers.GitHub;

public sealed partial class GitHubProviderTests
{
    private static readonly DateTimeOffset DiscoveryNow = new(2026, 5, 24, 6, 1, 0, TimeSpan.Zero);

    [Fact]
    public async Task DiscoversGitHubCapabilityProfileThroughInternalApiSeam()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("ghp_123456789012345678901234567890123456");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        ProviderCapabilityProfile profile = result.Profile.ShouldNotBeNull();
        profile.ProviderFamily.ShouldBe("github");
        profile.ProviderKey.ShouldBe("github");
        profile.TargetEvidence.ApiSurfaceVersion.ShouldBe("github-rest-2022-11-28");
        profile.Evidence["profile_source"].ShouldBe("github_octokit_seam");
        profile.Evidence["github_api_version"].ShouldBe("2022-11-28");
        profile.Evidence["credential_mode"].ShouldBe("appinstallationreference");
        profile.Evidence["authorization_freshness"].ShouldBe("fresh");
        profile.Evidence["safe_target_fingerprint"].ShouldNotBeNullOrWhiteSpace();
        profile.KnownFailureMappings["timeout_mutation"].ShouldBe("unknown_provider_outcome");
        profile.KnownFailureMappings["endpoint_destination_prohibited"].ShouldBe("provider_validation_failed");
        profile.Operations.Select(o => o.OperationId).ShouldContain(ProviderOperationCatalog.RepositoryCreation);
        profile.Operations.Select(o => o.OperationId).ShouldContain(ProviderOperationCatalog.BranchRefInspection);
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.FileMutationSupport).Support.ShouldBe(ProviderOperationSupport.Partial);
        profile.RateLimit.RetryAfter.ShouldBe(TimeSpan.FromSeconds(90));

        credentialResolver.Calls.ShouldBe(1);
        credentialResolver.LastRequest.ShouldNotBeNull().CredentialReferenceId.ShouldBe("credential-ref-a");
        credentialResolver.LastRequest.ShouldNotBeNull().ProviderBindingRef.ShouldBe("binding-a");
        apiClientFactory.Calls.ShouldBe(1);
        apiClient.ReadinessCalls.ShouldBe(1);

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("ghp_123456789012345678901234567890123456", Case.Sensitive);
        serialized.ShouldNotContain("unauthorized-owner", Case.Sensitive);
        serialized.ShouldNotContain("repository-secret", Case.Sensitive);
    }

    [Fact]
    public async Task CreatesGitHubRepositoryThroughInternalApiSeam()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("ghp_123456789012345678901234567890123456");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        GitHubProvider provider = new(credentialResolver, new RecordingGitHubApiClientFactory(apiClient), targetResolver, TestTimeProvider());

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
        targetResolver.CreationCalls.ShouldBe(1);
        targetResolver.LastCreationRequest.ShouldNotBeNull().RepositoryProfileRef.ShouldBe("repository-profile-a");
        apiClient.RepositoryCreationCalls.ShouldBe(1);
        GitHubRepositoryCreationRequest sent = apiClient.LastRepositoryCreationRequest.ShouldNotBeNull();
        sent.SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();
        sent.Target.Owner.ShouldBe("octokit-owner-sentinel");
        sent.Target.RepositoryName.ShouldBe("octokit-repository-sentinel");

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("ghp_123456789012345678901234567890123456", Case.Sensitive);
        serialized.ShouldNotContain("repository-secret", Case.Sensitive);
        serialized.ShouldNotContain("https://", Case.Sensitive);
    }

    [Fact]
    public async Task ValidatesGitHubExistingRepositoryBindingThroughInternalApiSeam()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("ghp_123456789012345678901234567890123456");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        GitHubProvider provider = new(credentialResolver, new RecordingGitHubApiClientFactory(apiClient), targetResolver, TestTimeProvider());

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
        targetResolver.BindingCalls.ShouldBe(1);
        targetResolver.LastBindingRequest.ShouldNotBeNull().ExternalRepositoryRef.ShouldBe("external-repository-a");
        apiClient.RepositoryBindingCalls.ShouldBe(1);
        GitHubRepositoryBindingRequest sent = apiClient.LastRepositoryBindingRequest.ShouldNotBeNull();
        sent.Target.Owner.ShouldBe("octokit-owner-sentinel");
        sent.Target.RepositoryName.ShouldBe("octokit-repository-sentinel");
        sent.SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("ghp_123456789012345678901234567890123456", Case.Sensitive);
        serialized.ShouldNotContain("repository-secret", Case.Sensitive);
        serialized.ShouldNotContain("https://", Case.Sensitive);
    }

    [Fact]
    public async Task MapsGitHubEquivalentExistingRepositoryCreationAsSuccess()
    {
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.RepositoryCreationEquivalentExisting();
        GitHubProvider provider = new(
            RecordingGitHubCredentialResolver.Success("token"),
            new RecordingGitHubApiClientFactory(apiClient),
            RecordingProviderRepositoryTargetResolver.Success(),
            TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeTrue();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.None);
        apiClient.RepositoryCreationCalls.ShouldBe(1);
    }

    [Fact]
    public async Task MapsGitHubEquivalentExistingRepositoryBindingAsSuccess()
    {
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.RepositoryBindingEquivalentExisting();
        GitHubProvider provider = new(
            RecordingGitHubCredentialResolver.Success("token"),
            new RecordingGitHubApiClientFactory(apiClient),
            RecordingProviderRepositoryTargetResolver.Success(),
            TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeTrue();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.None);
        apiClient.RepositoryBindingCalls.ShouldBe(1);
    }

    [Theory]
    [InlineData("ValidationFailure", ProviderFailureCategory.ProviderValidationFailed, "github_validation_failed")]
    [InlineData("AuthenticationRequired", ProviderFailureCategory.ProviderAuthenticationRequired, "github_authentication_required")]
    [InlineData("PermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_permission_insufficient")]
    [InlineData("NotFoundOrHidden", ProviderFailureCategory.ProviderPermissionInsufficient, "github_resource_hidden_or_missing")]
    [InlineData("RepositoryConflict", ProviderFailureCategory.ProviderConflict, "github_repository_conflict")]
    [InlineData("DefaultBranchConflict", ProviderFailureCategory.ProviderConflict, "github_default_branch_conflict")]
    [InlineData("MissingBranchOrRef", ProviderFailureCategory.ProviderValidationFailed, "github_branch_or_ref_missing")]
    [InlineData("UnsupportedRefOperation", ProviderFailureCategory.UnsupportedProviderCapability, "github_ref_operation_unsupported")]
    [InlineData("ContentsPermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_contents_permission_insufficient")]
    [InlineData("AdministrationPermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_administration_permission_insufficient")]
    [InlineData("BranchProtectionConflict", ProviderFailureCategory.ProviderConflict, "github_branch_protection_conflict")]
    [InlineData("PrimaryRateLimit", ProviderFailureCategory.ProviderRateLimited, "github_primary_rate_limited")]
    [InlineData("SecondaryRateLimit", ProviderFailureCategory.ProviderRateLimited, "github_secondary_rate_limited")]
    [InlineData("ServerUnavailable", ProviderFailureCategory.ProviderUnavailable, "github_server_unavailable")]
    [InlineData("CancellationBeforeDispatch", ProviderFailureCategory.ProviderTransientFailure, "github_operation_cancelled_before_dispatch")]
    [InlineData("TimeoutDuringObservation", ProviderFailureCategory.ProviderUnavailable, "github_evidence_temporarily_unavailable")]
    [InlineData("TimeoutDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "github_mutation_outcome_unknown")]
    [InlineData("AmbiguousMutationResponse", ProviderFailureCategory.UnknownProviderOutcome, "github_mutation_evidence_ambiguous")]
    [InlineData("MalformedResponse", ProviderFailureCategory.ProviderFailureKnown, "github_malformed_response")]
    [InlineData("UnexpectedTransportFailure", ProviderFailureCategory.UnknownProviderOutcome, "github_transport_outcome_unknown")]
    public async Task MapsGitHubRepositoryCreationFailures(
        string conditionName,
        ProviderFailureCategory expectedCategory,
        string expectedReason)
    {
        GitHubApiFailureCondition condition = Enum.Parse<GitHubApiFailureCondition>(conditionName);
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.RepositoryCreationFailure(condition);
        GitHubProvider provider = new(
            RecordingGitHubCredentialResolver.Success("token"),
            new RecordingGitHubApiClientFactory(apiClient),
            RecordingProviderRepositoryTargetResolver.Success(),
            TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(expectedCategory);
        result.ReasonCode.ShouldBe(expectedReason);
        result.SafeRemediationCode.ShouldNotContain("repository", Case.Sensitive);
    }

    [Theory]
    [InlineData("ValidationFailure", ProviderFailureCategory.ProviderValidationFailed, "github_validation_failed")]
    [InlineData("AuthenticationRequired", ProviderFailureCategory.ProviderAuthenticationRequired, "github_authentication_required")]
    [InlineData("PermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_permission_insufficient")]
    [InlineData("NotFoundOrHidden", ProviderFailureCategory.ProviderPermissionInsufficient, "github_resource_hidden_or_missing")]
    [InlineData("RepositoryConflict", ProviderFailureCategory.ProviderConflict, "github_repository_conflict")]
    [InlineData("DefaultBranchConflict", ProviderFailureCategory.ProviderConflict, "github_default_branch_conflict")]
    [InlineData("MissingBranchOrRef", ProviderFailureCategory.ProviderValidationFailed, "github_branch_or_ref_missing")]
    [InlineData("UnsupportedRefOperation", ProviderFailureCategory.UnsupportedProviderCapability, "github_ref_operation_unsupported")]
    [InlineData("ContentsPermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_contents_permission_insufficient")]
    [InlineData("AdministrationPermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_administration_permission_insufficient")]
    [InlineData("BranchProtectionConflict", ProviderFailureCategory.ProviderConflict, "github_branch_protection_conflict")]
    [InlineData("PrimaryRateLimit", ProviderFailureCategory.ProviderRateLimited, "github_primary_rate_limited")]
    [InlineData("SecondaryRateLimit", ProviderFailureCategory.ProviderRateLimited, "github_secondary_rate_limited")]
    [InlineData("ServerUnavailable", ProviderFailureCategory.ProviderUnavailable, "github_server_unavailable")]
    [InlineData("CancellationBeforeDispatch", ProviderFailureCategory.ProviderTransientFailure, "github_operation_cancelled_before_dispatch")]
    [InlineData("TimeoutDuringObservation", ProviderFailureCategory.ProviderUnavailable, "github_evidence_temporarily_unavailable")]
    [InlineData("TimeoutDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "github_mutation_outcome_unknown")]
    [InlineData("AmbiguousMutationResponse", ProviderFailureCategory.UnknownProviderOutcome, "github_mutation_evidence_ambiguous")]
    [InlineData("MalformedResponse", ProviderFailureCategory.ProviderFailureKnown, "github_malformed_response")]
    [InlineData("UnexpectedTransportFailure", ProviderFailureCategory.UnknownProviderOutcome, "github_transport_outcome_unknown")]
    public async Task MapsGitHubRepositoryBindingFailures(
        string conditionName,
        ProviderFailureCategory expectedCategory,
        string expectedReason)
    {
        GitHubApiFailureCondition condition = Enum.Parse<GitHubApiFailureCondition>(conditionName);
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.RepositoryBindingFailure(condition);
        GitHubProvider provider = new(
            RecordingGitHubCredentialResolver.Success("token"),
            new RecordingGitHubApiClientFactory(apiClient),
            RecordingProviderRepositoryTargetResolver.Success(),
            TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(expectedCategory);
        result.ReasonCode.ShouldBe(expectedReason);
        result.SafeRemediationCode.ShouldNotContain("repository", Case.Sensitive);
    }

    [Fact]
    public async Task MapsGitHubRepositoryCreationExceptionToUnknownOutcomeWithoutLeakingDetails()
    {
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.RepositoryCreationThrows(
            new TimeoutException("repository-secret-timeout"));
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        GitHubProvider provider = new(
            credentialResolver,
            new RecordingGitHubApiClientFactory(apiClient),
            RecordingProviderRepositoryTargetResolver.Success(),
            TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome);
        result.ReasonCode.ShouldBe("github_repository_creation_outcome_unknown");
        apiClient.RepositoryCreationCalls.ShouldBe(1);
        credentialResolver.CredentialIsDisposed.ShouldBeTrue();
        JsonSerializer.Serialize(result).ShouldNotContain("repository-secret-timeout", Case.Sensitive);
    }

    [Fact]
    public async Task MapsGitHubRepositoryBindingExceptionToUnknownOutcomeWithoutLeakingDetails()
    {
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.RepositoryBindingThrows(
            new TimeoutException("repository-secret-timeout"));
        GitHubProvider provider = new(
            RecordingGitHubCredentialResolver.Success("token"),
            new RecordingGitHubApiClientFactory(apiClient),
            RecordingProviderRepositoryTargetResolver.Success(),
            TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome);
        result.ReasonCode.ShouldBe("github_repository_binding_outcome_unknown");
        apiClient.RepositoryBindingCalls.ShouldBe(1);
        JsonSerializer.Serialize(result).ShouldNotContain("repository-secret-timeout", Case.Sensitive);
    }

    [Fact]
    public async Task UnsupportedCredentialModesFailBeforeCredentialsOrOctokitClientCreation()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(
                credentialModes:
                [
                    ProviderCredentialMode.AppInstallationReference,
                    ProviderCredentialMode.UserDelegatedReference,
                ]),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("ambiguous_github_credential_mode");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task MissingCredentialModesFailBeforeCredentialsOrOctokitClientCreation()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(credentialModes: []),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("missing_github_credential_mode");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task UnsupportedSingleCredentialModeFailsBeforeCredentialsOrOctokitClientCreation()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(credentialModes: [ProviderCredentialMode.ServiceAccountReference]),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("unsupported_github_credential_mode");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task UnsafeTargetLabelsFailBeforeCredentialsOrProviderObservation()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);
        ProviderCapabilityDiscoveryRequest request = Request() with
        {
            TargetEvidence = ProviderCapabilityTestData.TargetEvidence() with
            {
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["owner"] = "unauthorized-owner",
                    ["repository"] = "repository-secret",
                    ["branch"] = "branch-secret-prod",
                },
            },
        };

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("unsafe_github_target_metadata");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("unauthorized-owner", Case.Sensitive);
        serialized.ShouldNotContain("repository-secret", Case.Sensitive);
        serialized.ShouldNotContain("branch-secret-prod", Case.Sensitive);
    }

    [Fact]
    public async Task StaleTargetEvidenceFailsBeforeCredentialsOrProviderObservation()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request() with
            {
                TargetEvidence = ProviderCapabilityTestData.TargetEvidence(isStale: true),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
        result.ReasonCode.ShouldBe("target_evidence_stale");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task PropagatesPinnedGitHubCompatibilityMetadataOnlyToInternalApiSeam()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("ghp_123456789012345678901234567890123456");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryRequest request = Request(
            credentialModes: [ProviderCredentialMode.UserDelegatedReference],
            correlationId: "correlation-github-compatibility");

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        credentialResolver.LastRequest.ShouldNotBeNull().CredentialMode.ShouldBe(ProviderCredentialMode.UserDelegatedReference);
        credentialResolver.LastRequest.ShouldNotBeNull().AuthorizationEvidenceFingerprint.ShouldBe("authz-snapshot-default");
        apiClientFactory.LastRequest.ShouldNotBeNull().ProductHeader.ShouldBe("Hexalith-Folders");
        apiClientFactory.LastRequest.ShouldNotBeNull().ApiVersion.ShouldBe("2022-11-28");
        apiClientFactory.LastRequest.ShouldNotBeNull().CredentialMode.ShouldBe(ProviderCredentialMode.UserDelegatedReference);
        apiClientFactory.LastRequest.ShouldNotBeNull().ProviderBindingRef.ShouldBe("binding-a");
        apiClientFactory.LastRequest.ShouldNotBeNull().CorrelationId.ShouldBe("correlation-github-compatibility");
        apiClientFactory.CredentialWasAvailableAtCreation.ShouldBeTrue();

        GitHubReadinessRequest readinessRequest = apiClient.LastRequest.ShouldNotBeNull();
        readinessRequest.ManagedTenantId.ShouldBe("tenant-a");
        readinessRequest.OrganizationId.ShouldBe("organization-a");
        readinessRequest.ProviderBindingRef.ShouldBe("binding-a");
        readinessRequest.CredentialMode.ShouldBe(ProviderCredentialMode.UserDelegatedReference);
        readinessRequest.ApiVersion.ShouldBe("2022-11-28");
        readinessRequest.SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();
        readinessRequest.CorrelationId.ShouldBe("correlation-github-compatibility");

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("ghp_123456789012345678901234567890123456", Case.Sensitive);
    }

    [Fact]
    public async Task CredentialResolutionFailuresShortCircuitBeforeOctokitClientCreation()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Failure(
            ProviderFailureCategory.ProviderAuthenticationRequired,
            "github_credential_unavailable",
            TimeSpan.FromSeconds(30));
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderAuthenticationRequired);
        result.ReasonCode.ShouldBe("github_credential_unavailable");
        result.RetryAfter.ShouldBe(TimeSpan.FromSeconds(30));
        credentialResolver.Calls.ShouldBe(1);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task RepositoryCreationCredentialResolutionFailuresShortCircuitBeforeOctokitClientCreation()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Failure(
            ProviderFailureCategory.ProviderConfigurationMissing,
            "provider_credential_reference_missing");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = new(
            credentialResolver,
            apiClientFactory,
            RecordingProviderRepositoryTargetResolver.Success(),
            TestTimeProvider());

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
    public async Task RepositoryBindingCredentialResolutionFailuresShortCircuitBeforeOctokitClientCreation()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Failure(
            ProviderFailureCategory.ProviderPermissionInsufficient,
            "provider_credential_reference_denied");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = new(
            credentialResolver,
            apiClientFactory,
            RecordingProviderRepositoryTargetResolver.Success(),
            TestTimeProvider());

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
    public async Task RepositoryTargetResolutionFailureShortCircuitsBeforeCredentialsAndClientCreation()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Failure(
            ProviderFailureCategory.ProviderConfigurationMissing,
            "github_repository_target_unavailable");
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderConfigurationMissing);
        result.ReasonCode.ShouldBe("github_repository_target_unavailable");
        targetResolver.CreationCalls.ShouldBe(1);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.RepositoryCreationCalls.ShouldBe(0);
    }

    [Fact]
    public async Task StaleCreationEvidenceFailsBeforeTargetResolutionOrCredentialAccess()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest() with
            {
                AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                    "stale-authorization-evidence",
                    DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                    "stale"),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("authorization_evidence_stale");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task PermissionEvidenceMapsUnavailableGitHubCapabilitiesWithoutRawProviderDetails()
    {
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success(
            new GitHubPermissionEvidence(
                SupportsRepositoryCreation: false,
                SupportsRepositoryBinding: true,
                SupportsBranchRefInspection: false,
                SupportsFileMutation: false,
                SupportsCommit: false,
                SupportsStatus: false,
                SupportsMetadata: false));
        GitHubProvider provider = CreateDiscoveryProvider(
            RecordingGitHubCredentialResolver.Success("token"),
            new RecordingGitHubApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(),
            TestContext.Current.CancellationToken);

        ProviderCapabilityProfile profile = result.Profile.ShouldNotBeNull();
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.ProviderSupportEvidence).Support.ShouldBe(ProviderOperationSupport.Unavailable);
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.RepositoryCreation).Support.ShouldBe(ProviderOperationSupport.Unavailable);
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.BranchRefInspection).FailureCategory.ShouldBe(ProviderFailureCategory.ProviderPermissionInsufficient);
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.FileMutationSupport).Support.ShouldBe(ProviderOperationSupport.Unavailable);
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.CommitSupport).Support.ShouldBe(ProviderOperationSupport.Unavailable);
        profile.Operations.Single(o => o.OperationId == ProviderOperationCatalog.StatusQuery).Support.ShouldBe(ProviderOperationSupport.Unavailable);

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("permissions", Case.Insensitive);
        serialized.ShouldNotContain("raw_payload", Case.Sensitive);
    }

    [Fact]
    public async Task SafeTargetFingerprintIsIsolatedByBindingAuthorizationCredentialModeAndOperationScope()
    {
        GitHubProvider provider = CreateDiscoveryProvider(
            RecordingGitHubCredentialResolver.Success("token"),
            new RecordingGitHubApiClientFactory(RecordingGitHubApiClient.Success()));

        ProviderCapabilityDiscoveryRequest baseline = Request(targetEvidence: TargetEvidenceWithoutDeclaredFingerprint("readiness"));

        string baselineFingerprint = await DiscoverSafeTargetFingerprintAsync(provider, baseline);
        string bindingFingerprint = await DiscoverSafeTargetFingerprintAsync(provider, baseline with { ProviderBindingRef = "binding-b" });
        string authorizationFingerprint = await DiscoverSafeTargetFingerprintAsync(
            provider,
            baseline with
            {
                AuthorizationEvidence = baseline.AuthorizationEvidence with { Fingerprint = "authz-snapshot-b" },
            });
        string credentialModeFingerprint = await DiscoverSafeTargetFingerprintAsync(
            provider,
            baseline with { CredentialModeRequirements = [ProviderCredentialMode.UserDelegatedReference] });
        string operationScopeFingerprint = await DiscoverSafeTargetFingerprintAsync(
            provider,
            baseline with { TargetEvidence = TargetEvidenceWithoutDeclaredFingerprint("repository_creation") });

        bindingFingerprint.ShouldNotBe(baselineFingerprint);
        authorizationFingerprint.ShouldNotBe(baselineFingerprint);
        credentialModeFingerprint.ShouldNotBe(baselineFingerprint);
        operationScopeFingerprint.ShouldNotBe(baselineFingerprint);
    }

    [Theory]
    [InlineData("ValidationFailure", ProviderFailureCategory.ProviderValidationFailed, "github_validation_failed", false)]
    [InlineData("AuthenticationRequired", ProviderFailureCategory.ProviderAuthenticationRequired, "github_authentication_required", false)]
    [InlineData("PermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_permission_insufficient", false)]
    [InlineData("NotFoundOrHidden", ProviderFailureCategory.ProviderPermissionInsufficient, "github_resource_hidden_or_missing", false)]
    [InlineData("RepositoryConflict", ProviderFailureCategory.ProviderConflict, "github_repository_conflict", false)]
    [InlineData("DefaultBranchConflict", ProviderFailureCategory.ProviderConflict, "github_default_branch_conflict", false)]
    [InlineData("MissingBranchOrRef", ProviderFailureCategory.ProviderValidationFailed, "github_branch_or_ref_missing", false)]
    [InlineData("UnsupportedRefOperation", ProviderFailureCategory.UnsupportedProviderCapability, "github_ref_operation_unsupported", false)]
    [InlineData("ContentsPermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_contents_permission_insufficient", false)]
    [InlineData("AdministrationPermissionInsufficient", ProviderFailureCategory.ProviderPermissionInsufficient, "github_administration_permission_insufficient", false)]
    [InlineData("BranchProtectionConflict", ProviderFailureCategory.ProviderConflict, "github_branch_protection_conflict", false)]
    [InlineData("PrimaryRateLimit", ProviderFailureCategory.ProviderRateLimited, "github_primary_rate_limited", true)]
    [InlineData("SecondaryRateLimit", ProviderFailureCategory.ProviderRateLimited, "github_secondary_rate_limited", true)]
    [InlineData("ServerUnavailable", ProviderFailureCategory.ProviderUnavailable, "github_server_unavailable", true)]
    [InlineData("CancellationBeforeDispatch", ProviderFailureCategory.ProviderTransientFailure, "github_operation_cancelled_before_dispatch", true)]
    [InlineData("TimeoutDuringObservation", ProviderFailureCategory.ProviderUnavailable, "github_evidence_temporarily_unavailable", true)]
    [InlineData("TimeoutDuringMutation", ProviderFailureCategory.UnknownProviderOutcome, "github_mutation_outcome_unknown", false)]
    [InlineData("AmbiguousMutationResponse", ProviderFailureCategory.UnknownProviderOutcome, "github_mutation_evidence_ambiguous", false)]
    [InlineData("MalformedResponse", ProviderFailureCategory.ProviderFailureKnown, "github_malformed_response", false)]
    [InlineData("UnexpectedTransportFailure", ProviderFailureCategory.UnknownProviderOutcome, "github_transport_outcome_unknown", false)]
    public async Task MapsGitHubFailuresToCanonicalProviderResults(
        string conditionName,
        ProviderFailureCategory expectedCategory,
        string expectedReason,
        bool expectedRetryable)
    {
        GitHubApiFailureCondition condition = Enum.Parse<GitHubApiFailureCondition>(conditionName);
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Failure(condition);
        GitHubProvider provider = CreateDiscoveryProvider(
            RecordingGitHubCredentialResolver.Success("token"),
            new RecordingGitHubApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            Request(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(expectedCategory);
        result.ReasonCode.ShouldBe(expectedReason);
        result.Retryable.ShouldBe(expectedRetryable);
        result.SafeRemediationCode.ShouldNotContain("unauthorized", Case.Sensitive);
        result.SafeRemediationCode.ShouldNotContain("repository", Case.Sensitive);
    }

    [Fact]
    public async Task StaleAuthorizationEvidenceFailsBeforeCredentialLookup()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, new RecordingGitHubApiClientFactory(apiClient));
        ProviderCapabilityDiscoveryRequest request = Request();

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request with
            {
                AuthorizationEvidence = request.AuthorizationEvidence with { FreshnessClass = "stale" },
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ReconciliationRequired);
        result.ReasonCode.ShouldBe("authorization_evidence_stale");
        credentialResolver.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData(null, ProviderFailureCategory.ProviderValidationFailed, "authorization_evidence_malformed")]
    [InlineData(1L, ProviderFailureCategory.ProviderValidationFailed, "authorization_evidence_malformed")]
    [InlineData((-5 * TimeSpan.TicksPerMinute) - 1, ProviderFailureCategory.ReconciliationRequired, "authorization_evidence_stale")]
    public async Task DiscoveryRejectsInvalidAuthorizationTimestampsBeforeProviderAccess(
        long? capturedOffsetTicks,
        ProviderFailureCategory expectedCategory,
        string expectedReason)
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);
        ProviderCapabilityDiscoveryRequest request = Request();

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request with
            {
                AuthorizationEvidence = request.AuthorizationEvidence with
                {
                    CapturedAt = capturedOffsetTicks is { } ticks ? DiscoveryNow.AddTicks(ticks) : default,
                },
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(expectedCategory);
        result.ReasonCode.ShouldBe(expectedReason);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoveryCreationAndBindingRejectFutureTargetEvidenceBeforeProviderAccess(bool isStale)
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        TimeProvider clock = TestTimeProvider();
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, clock);
        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset observedAt = now.AddTicks(1);
        ProviderCapabilityDiscoveryRequest discovery = Request();
        ProviderRepositoryCreationRequest creation = CreationRequest();
        ProviderRepositoryBindingRequest binding = BindingRequest();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        ProviderCapabilityDiscoveryResult discoveryResult = await provider.DiscoverCapabilitiesAsync(discovery with
        {
            AuthorizationEvidence = discovery.AuthorizationEvidence with { CapturedAt = now },
            TargetEvidence = discovery.TargetEvidence with { ObservedAt = observedAt, IsStale = isStale },
        }, cancellationToken);
        ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(creation with
        {
            TargetEvidence = creation.TargetEvidence with { ObservedAt = observedAt, IsStale = isStale },
        }, cancellationToken);
        ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(binding with
        {
            TargetEvidence = binding.TargetEvidence with { ObservedAt = observedAt, IsStale = isStale },
        }, cancellationToken);

        discoveryResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        discoveryResult.ReasonCode.ShouldBe("target_evidence_malformed");
        creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        creationResult.ReasonCode.ShouldBe("target_evidence_malformed");
        bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        bindingResult.ReasonCode.ShouldBe("target_evidence_malformed");
        targetResolver.CreationCalls.ShouldBe(0);
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);
        apiClient.RepositoryCreationCalls.ShouldBe(0);
        apiClient.RepositoryBindingCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(5, true)]
    [InlineData(0, false)]
    public async Task DiscoveryCreationAndBindingAcceptBoundaryValidEvidence(int authorizationAgeMinutes, bool hasObservation)
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.SuccessPerCall("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        TimeProvider clock = TestTimeProvider();
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, clock);
        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset capturedAt = now.AddMinutes(-authorizationAgeMinutes);
        DateTimeOffset? observedAt = hasObservation ? now : null;
        ProviderCapabilityDiscoveryRequest discovery = Request();
        ProviderRepositoryCreationRequest creation = CreationRequest();
        ProviderRepositoryBindingRequest binding = BindingRequest();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        ProviderCapabilityDiscoveryResult discoveryResult = await provider.DiscoverCapabilitiesAsync(discovery with
        {
            AuthorizationEvidence = discovery.AuthorizationEvidence with { CapturedAt = capturedAt },
            TargetEvidence = discovery.TargetEvidence with { ObservedAt = observedAt },
        }, cancellationToken);
        ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(creation with
        {
            AuthorizationEvidence = creation.AuthorizationEvidence with { CapturedAt = capturedAt },
            TargetEvidence = creation.TargetEvidence with { ObservedAt = observedAt },
        }, cancellationToken);
        ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(binding with
        {
            AuthorizationEvidence = binding.AuthorizationEvidence with { CapturedAt = capturedAt },
            TargetEvidence = binding.TargetEvidence with { ObservedAt = observedAt },
        }, cancellationToken);

        discoveryResult.IsSuccess.ShouldBeTrue(discoveryResult.ReasonCode);
        creationResult.IsSuccess.ShouldBeTrue(creationResult.ReasonCode);
        bindingResult.IsSuccess.ShouldBeTrue(bindingResult.ReasonCode);
        targetResolver.CreationCalls.ShouldBe(1);
        targetResolver.BindingCalls.ShouldBe(1);
        credentialResolver.Calls.ShouldBe(3);
        apiClientFactory.Calls.ShouldBe(3);
        apiClient.ReadinessCalls.ShouldBe(1);
        apiClient.RepositoryCreationCalls.ShouldBe(1);
        apiClient.RepositoryBindingCalls.ShouldBe(1);
    }

    [Fact]
    public async Task DiscoveryAcceptsValidBoundaryOpaqueFieldsAndRejectsUnsafeValuesWithoutLeakage()
    {
        string validMaxOpaque = new('b', 512);
        {
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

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

        foreach (string field in fields)
        {
            foreach (string? unsafeValue in unsafeValues)
            {
                RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
                RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
                RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
                GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

                ProviderCapabilityDiscoveryRequest request = field switch
                {
                    "ManagedTenantId" => Request() with { ManagedTenantId = unsafeValue! },
                    "OrganizationId" => Request() with { OrganizationId = unsafeValue! },
                    "ProviderBindingRef" => Request() with { ProviderBindingRef = unsafeValue! },
                    "CredentialReferenceId" => Request() with { CredentialReferenceId = unsafeValue! },
                    "ProfileSchemaVersion" => Request() with { ProfileSchemaVersion = unsafeValue! },
                    _ => Request() with { CorrelationId = unsafeValue! },
                };

                ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                    request,
                    TestContext.Current.CancellationToken);

                result.IsSuccess.ShouldBeFalse();
                result.Profile.ShouldBeNull();
                result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                result.ReasonCode.ShouldBe("github_operation_evidence_malformed");
                result.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
                result.CorrelationId.ShouldBe(field == "CorrelationId" ? "correlation_unavailable" : "correlation-a");

                credentialResolver.Calls.ShouldBe(0);
                apiClientFactory.Calls.ShouldBe(0);
                apiClient.ReadinessCalls.ShouldBe(0);

                string serialized = JsonSerializer.Serialize(result);
                serialized.ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
                serialized.ShouldNotContain("://", Case.Sensitive);
                serialized.ShouldNotContain("token-sentinel", Case.Insensitive);
                if (!string.IsNullOrWhiteSpace(unsafeValue))
                {
                    serialized.ShouldNotContain(unsafeValue, Case.Sensitive);
                }
            }
        }

        foreach (string reservedTenant in new[] { "system", "SYSTEM", " system " })
        {
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                Request() with { ManagedTenantId = reservedTenant },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.Profile.ShouldBeNull();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            result.ReasonCode.ShouldBe("github_operation_evidence_malformed");
            result.CorrelationId.ShouldBe("correlation-a");
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.ReadinessCalls.ShouldBe(0);
        }

        foreach (string? unsafeFingerprint in unsafeValues)
        {
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                Request() with
                {
                    AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                        unsafeFingerprint!,
                        DateTimeOffset.Parse("2026-05-24T06:00:00+00:00"),
                        "fresh"),
                },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.Profile.ShouldBeNull();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            result.ReasonCode.ShouldBe("authorization_evidence_malformed");
            result.CorrelationId.ShouldBe("correlation-a");
            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.ReadinessCalls.ShouldBe(0);

            string serialized = JsonSerializer.Serialize(result);
            serialized.ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
            serialized.ShouldNotContain("://", Case.Sensitive);
            serialized.ShouldNotContain("token-sentinel", Case.Insensitive);
        }

        // Earlier boundary failures (e.g. unsupported provider family) must also sanitize unsafe correlation IDs.
        {
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

            const string hostile = "https://unsafe.example/secret-boundary-sentinel";
            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                Request() with
                {
                    ProviderFamily = "unsupported",
                    CorrelationId = hostile,
                },
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.UnsupportedProviderCapability);
            result.ReasonCode.ShouldBe("unsupported_provider_family");
            result.CorrelationId.ShouldBe("correlation_unavailable");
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

        foreach (Func<ProviderCapabilityDiscoveryRequest, ProviderCapabilityDiscoveryRequest> mutate in mutations)
        {
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

            ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
                mutate(Request()),
                TestContext.Current.CancellationToken);

            result.IsSuccess.ShouldBeFalse();
            result.Profile.ShouldBeNull();
            result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            result.ReasonCode.ShouldBe("github_operation_evidence_malformed");
            result.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            result.CorrelationId.ShouldBe("correlation-a");

            credentialResolver.Calls.ShouldBe(0);
            apiClientFactory.Calls.ShouldBe(0);
            apiClient.ReadinessCalls.ShouldBe(0);
        }
    }

    [Fact]
    public async Task ForbiddenTargetLabelsAreRejectedWithoutLeakingSentinels()
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, apiClientFactory);

        string[] sentinels =
        [
            "owner-acme-secret",
            "repository-secret",
            "branch-secret-prod",
            "installation-id-998877",
            "https://user:ghp_secret@github.com/acme/repo.git",
            "person@example.com",
            "Display Name Secret",
            "raw-github-payload-blob",
        ];

        ProviderCapabilityDiscoveryRequest request = Request() with
        {
            TargetEvidence = ProviderCapabilityTestData.TargetEvidence() with
            {
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["owner"] = sentinels[0],
                    ["repository"] = sentinels[1],
                    ["branch"] = sentinels[2],
                    ["installation_id"] = sentinels[3],
                    ["clone_url"] = sentinels[4],
                    ["email"] = sentinels[5],
                    ["display_name"] = sentinels[6],
                    ["raw_payload"] = sentinels[7],
                },
            },
        };

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("unsafe_github_target_metadata");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        apiClient.ReadinessCalls.ShouldBe(0);

        string serialized = JsonSerializer.Serialize(result);
        foreach (string sentinel in sentinels)
        {
            serialized.ShouldNotContain(sentinel, Case.Sensitive);
        }
    }

    [Theory]
    [InlineData("ghp_123456789012345678901234567890123456")]
    [InlineData("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dQw4w9WgXcQ")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----MIIabc-----END RSA PRIVATE KEY-----")]
    public async Task SensitiveTargetValuesAreRejectedWithoutLeakingSentinels(string sentinel)
    {
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        GitHubProvider provider = CreateDiscoveryProvider(credentialResolver, new RecordingGitHubApiClientFactory(apiClient));

        ProviderCapabilityDiscoveryRequest request = Request() with
        {
            TargetEvidence = ProviderCapabilityTestData.TargetEvidence() with
            {
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["operation_scope"] = sentinel,
                },
            },
        };

        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("sensitive_provider_metadata_rejected");

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain(sentinel, Case.Sensitive);
    }

    [Fact]
    public void ResolvedTargetStringRepresentationShouldNotExposeRawProviderValues()
    {
        ProviderRepositoryResolvedTarget target = new(
            Owner: "owner-sentinel",
            RepositoryName: "repository-sentinel",
            Visibility: ProviderRepositoryVisibility.Private,
            DefaultBranch: "default-branch-sentinel",
            SelectedRef: "selected-ref-sentinel",
            RequireProtectedRef: true,
            RequireContentsPermission: true,
            RequireAdministrationPermission: true,
            ExpectedCanonicalRepositoryId: "canonical-sentinel",
            EquivalentExistingAuthorized: true);

        string rendered = target.ToString();

        rendered.ShouldBe(nameof(ProviderRepositoryResolvedTarget));
        rendered.ShouldNotContain("sentinel", Case.Sensitive);
    }

    private static async Task<string> DiscoverSafeTargetFingerprintAsync(
        GitHubProvider provider,
        ProviderCapabilityDiscoveryRequest request)
    {
        ProviderCapabilityDiscoveryResult result = await provider.DiscoverCapabilitiesAsync(
            request,
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        return result.Profile.ShouldNotBeNull().TargetEvidence.Metadata["safe_target_fingerprint"];
    }

    private static GitHubProvider CreateDiscoveryProvider(
        IGitHubCredentialResolver credentialResolver,
        IGitHubApiClientFactory apiClientFactory)
        => new(credentialResolver, apiClientFactory, new UnconfiguredProviderRepositoryTargetResolver(), new FixedTimeProvider(DiscoveryNow));

    private static ProviderTargetEvidence TargetEvidenceWithoutDeclaredFingerprint(string operationScope)
        => ProviderCapabilityTestData.TargetEvidence() with
        {
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["operation_scope"] = operationScope,
            },
        };

    private static ProviderCapabilityDiscoveryRequest Request(
        IReadOnlyList<ProviderCredentialMode>? credentialModes = null,
        string correlationId = "correlation-a",
        ProviderTargetEvidence? targetEvidence = null)
        => ProviderCapabilityTestData.Request() with
        {
            CorrelationId = correlationId,
            TargetEvidence = targetEvidence ?? ProviderCapabilityTestData.TargetEvidence() with
            {
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["safe_target_fingerprint"] = "safe-target-a",
                    ["operation_scope"] = "readiness",
                },
            },
            CredentialModeRequirements = credentialModes ?? [ProviderCredentialMode.AppInstallationReference],
        };

    [Theory]
    [InlineData(ProviderIdempotencyDisposition.Conflict, "idempotency_conflict")]
    [InlineData(ProviderIdempotencyDisposition.Expired, "idempotency_key_expired")]
    public async Task RejectsRepositoryCreationAdmissionBeforeAnyProviderAccess(
        ProviderIdempotencyDisposition disposition,
        string expectedReasonCode)
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(disposition),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderConflict);
        result.ReasonCode.ShouldBe(expectedReasonCode);
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("intent-repository-creation-a", Case.Sensitive);
        serialized.ShouldNotContain(PriorOutcomeFingerprint, Case.Sensitive);
    }

    [Theory]
    [InlineData(ProviderIdempotencyDisposition.Conflict, "idempotency_conflict")]
    [InlineData(ProviderIdempotencyDisposition.Expired, "idempotency_key_expired")]
    public async Task RejectsRepositoryBindingAdmissionBeforeAnyProviderAccess(
        ProviderIdempotencyDisposition disposition,
        string expectedReasonCode)
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(disposition),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderConflict);
        result.ReasonCode.ShouldBe(expectedReasonCode);
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("intent-repository-binding-a", Case.Sensitive);
        serialized.ShouldNotContain(PriorOutcomeFingerprint, Case.Sensitive);
    }

    [Fact]
    public void PriorOutcomeFingerprintChangesUnderToUpperInvariant()
        => PriorOutcomeFingerprint.ToUpperInvariant().ShouldNotBe(PriorOutcomeFingerprint);

    [Fact]
    public async Task UppercasedPriorOutcomeFingerprintRejectsEquivalentReplayBeforeProviderAccess()
    {
        string uppercased = PriorOutcomeFingerprint.ToUpperInvariant();
        uppercased.ShouldNotBe(PriorOutcomeFingerprint);

        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        // Every other Success-replay field is otherwise well-formed (including the numeric
        // PriorCanonicalRepositoryId a Success disposition requires), so the uppercased fingerprint
        // is the only reason ValidateBoundary rejects this admission.
        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.EquivalentReplay,
                    "intent-repository-creation-a",
                    uppercased,
                    PriorOperationReference: PriorOperationReference,
                    PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                    PriorCanonicalRepositoryId: "101"),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("github_replay_evidence_malformed");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task ReplaysEquivalentRepositoryCreationWithoutProviderAccess()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(ProviderIdempotencyDisposition.EquivalentReplay, PriorOutcomeFingerprint),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeTrue();
        result.ReasonCode.ShouldBe("existing_equivalent");
        result.SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();

        // The replay carries the prior evidence forward rather than discarding it. Both values are
        // metadata-only: a SHA-256 digest and an opaque operation reference.
        result.PriorSafeOutcomeFingerprint.ShouldBe(PriorOutcomeFingerprint);
        result.PriorOperationReference.ShouldBe(PriorOperationReference);
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("octokit-owner-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("octokit-repository-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("token-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("https://", Case.Sensitive);
    }

    [Fact]
    public async Task ReplaysEquivalentRepositoryBindingWithoutProviderAccess()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(ProviderIdempotencyDisposition.EquivalentReplay, PriorOutcomeFingerprint),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeTrue();
        result.ReasonCode.ShouldBe("existing_equivalent");
        result.SafeTargetFingerprint.ShouldNotBeNullOrWhiteSpace();

        // The replay carries the prior evidence forward rather than discarding it. Both values are
        // metadata-only: a SHA-256 digest and an opaque operation reference.
        result.PriorSafeOutcomeFingerprint.ShouldBe(PriorOutcomeFingerprint);
        result.PriorOperationReference.ShouldBe(PriorOperationReference);
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);

        string serialized = JsonSerializer.Serialize(result);
        serialized.ShouldNotContain("octokit-owner-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("octokit-repository-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("token-sentinel", Case.Sensitive);
        serialized.ShouldNotContain("https://", Case.Sensitive);
    }

    [Fact]
    public async Task RejectsRepositoryCreationReplayWithMalformedPriorOutcomeEvidence()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(ProviderIdempotencyDisposition.EquivalentReplay, "   "),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("github_replay_evidence_malformed");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task RejectsRepositoryBindingReplayWithMalformedPriorOutcomeEvidence()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(ProviderIdempotencyDisposition.EquivalentReplay, "   "),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("github_replay_evidence_malformed");
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task DeniesStaleAuthorizationEvidenceBeforeEvaluatingRepositoryCreationAdmission()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(ProviderIdempotencyDisposition.Expired) with
            {
                AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                    "stale-authorization-evidence",
                    DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                    "stale"),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("authorization_evidence_stale");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task DeniesStaleAuthorizationEvidenceBeforeEvaluatingRepositoryBindingAdmission()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(ProviderIdempotencyDisposition.Expired) with
            {
                AuthorizationEvidence = new ProviderAuthorizationEvidenceSnapshot(
                    "stale-authorization-evidence",
                    DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                    "stale"),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("authorization_evidence_stale");
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task AdmitsFreshRepositoryCreationIntentThroughToTheProvider()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        GitHubProvider provider = new(credentialResolver, new RecordingGitHubApiClientFactory(apiClient), targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(ProviderIdempotencyDisposition.Execute),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        result.EquivalentExisting.ShouldBeFalse();
        targetResolver.CreationCalls.ShouldBe(1);
        credentialResolver.Calls.ShouldBe(1);
        apiClient.RepositoryCreationCalls.ShouldBe(1);
    }

    [Fact]
    public async Task AdmitsFreshRepositoryBindingIntentThroughToTheProvider()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        GitHubProvider provider = new(credentialResolver, new RecordingGitHubApiClientFactory(apiClient), targetResolver, TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(ProviderIdempotencyDisposition.Execute),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.ReasonCode);
        targetResolver.BindingCalls.ShouldBe(1);
        credentialResolver.Calls.ShouldBe(1);
        apiClient.RepositoryBindingCalls.ShouldBe(1);
    }

    // Carries a trailing hex letter (not a bare digit) so a future ToUpperInvariant()
    // negative assertion on this constant is not a silent no-op (DW-304).
    private const string PriorOutcomeFingerprint =
        "111111111111111111111111111111111111111111111111111111111111111a";

    private const string PriorOperationReference = "01JBQ8Z4R7WYVX2K5N9M3T6P0A";

    private const string PriorReconciliationReference = "01JBQ8Z4R7WYVX2K5N9M3T6P0B";

    /// <summary>
    /// Builds an admission that satisfies the provider's replay-evidence rules. A replay must carry a
    /// defined prior disposition and a safe prior operation reference, exactly as the Story 3.11 gate
    /// requires, so one durable producer can feed every gate on this provider.
    /// </summary>
    private static ProviderIdempotencyAdmission Admission(
        ProviderIdempotencyDisposition disposition,
        string intentFingerprint,
        string? priorSafeOutcomeFingerprint,
        ProviderPriorOutcomeDisposition? priorOutcomeDisposition,
        ProviderFailureCategory priorFailureCategory,
        string? priorReasonCode,
        bool priorRetryable)
    {
        if (disposition != ProviderIdempotencyDisposition.EquivalentReplay)
        {
            return new(disposition, intentFingerprint, priorSafeOutcomeFingerprint);
        }

        ProviderPriorOutcomeDisposition prior = priorOutcomeDisposition ?? ProviderPriorOutcomeDisposition.Success;
        return new(
            disposition,
            intentFingerprint,
            priorSafeOutcomeFingerprint,
            prior == ProviderPriorOutcomeDisposition.Unknown ? PriorReconciliationReference : null,
            PriorOperationReference,
            prior,
            priorFailureCategory,
            priorReasonCode,
            PriorRetryable: priorRetryable,
            PriorCanonicalRepositoryId: prior == ProviderPriorOutcomeDisposition.Success ? "101" : null);
    }

    [Fact]
    public async Task ReplayOfAnAmbiguousRepositoryCreationStaysUnknownAndRequiresReconciliation()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(
                ProviderIdempotencyDisposition.EquivalentReplay,
                PriorOutcomeFingerprint,
                ProviderPriorOutcomeDisposition.Unknown),
            TestContext.Current.CancellationToken);

        // A prior mutation that was never proven must not be replayed as a created repository.
        result.IsSuccess.ShouldBeFalse();
        result.EquivalentExisting.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome);
        result.ReasonCode.ShouldBe("github_repository_creation_outcome_unknown");
        result.SafeRemediationCode.ShouldBe("reconciliation_required_metadata_only");
        result.Retryable.ShouldBeFalse();
        result.PriorReconciliationReference.ShouldBe(PriorReconciliationReference);
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task ReplayOfAKnownRepositoryCreationFailureReturnsThePriorCategory()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(
                ProviderIdempotencyDisposition.EquivalentReplay,
                PriorOutcomeFingerprint,
                ProviderPriorOutcomeDisposition.KnownFailure,
                ProviderFailureCategory.ProviderPermissionInsufficient,
                "github_permission_insufficient"),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderPermissionInsufficient);
        result.ReasonCode.ShouldBe("github_permission_insufficient");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task ReplayOfAnAmbiguousRepositoryBindingStaysUnknownAndRequiresReconciliation()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest(
                ProviderIdempotencyDisposition.EquivalentReplay,
                PriorOutcomeFingerprint,
                ProviderPriorOutcomeDisposition.Unknown),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.UnknownProviderOutcome);
        result.ReasonCode.ShouldBe("github_repository_binding_outcome_unknown");
        result.SafeRemediationCode.ShouldBe("reconciliation_required_metadata_only");
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task RejectsReplayEvidenceThatOmitsThePriorOperationReference()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.EquivalentReplay,
                    "intent-repository-creation-a",
                    PriorOutcomeFingerprint,
                    PriorOperationReference: null,
                    PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("github_replay_evidence_malformed");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task CreationAndBindingReplayAcceptExactLengthAndRejectUnsafePriorReferences()
    {
        string exact128Operation = new('r', 128);
        string exact128Reconciliation = new('c', 128);

        ProviderIdempotencyAdmission[] validAdmissions =
        [
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-repository-creation-a",
                PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
                PriorOperationReference: exact128Operation,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "101"),
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-repository-creation-a",
                PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
                PriorReconciliationReference: exact128Reconciliation,
                PriorOperationReference: exact128Operation,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown),
        ];

        foreach (ProviderIdempotencyAdmission admission in validAdmissions)
        {
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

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
        }

        string[] invalidReferences = [new string('r', 129), "operation/invalid space"];

        foreach (string invalidReference in invalidReferences)
        {
            ProviderIdempotencyAdmission[] invalidAdmissions =
            [
                new(
                    ProviderIdempotencyDisposition.EquivalentReplay,
                    "intent-repository-creation-a",
                    PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
                    PriorOperationReference: invalidReference,
                    PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                    PriorCanonicalRepositoryId: "101"),
                new(
                    ProviderIdempotencyDisposition.EquivalentReplay,
                    "intent-repository-creation-a",
                    PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
                    PriorOperationReference: invalidReference,
                    PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.KnownFailure,
                    PriorFailureCategory: ProviderFailureCategory.ProviderPermissionInsufficient,
                    PriorReasonCode: "github_permission_insufficient"),
                new(
                    ProviderIdempotencyDisposition.EquivalentReplay,
                    "intent-repository-creation-a",
                    PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
                    PriorReconciliationReference: invalidReference,
                    PriorOperationReference: PriorOperationReference,
                    PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Unknown),
            ];

            foreach (ProviderIdempotencyAdmission admission in invalidAdmissions)
            {
                RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
                RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
                RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
                GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

                ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                    CreationRequest() with { IdempotencyAdmission = admission },
                    TestContext.Current.CancellationToken);
                ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                    BindingRequest() with { IdempotencyAdmission = admission },
                    TestContext.Current.CancellationToken);

                creationResult.IsSuccess.ShouldBeFalse();
                creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                creationResult.ReasonCode.ShouldBe("github_replay_evidence_malformed");
                bindingResult.IsSuccess.ShouldBeFalse();
                bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                bindingResult.ReasonCode.ShouldBe("github_replay_evidence_malformed");
                targetResolver.CreationCalls.ShouldBe(0);
                targetResolver.BindingCalls.ShouldBe(0);
                credentialResolver.Calls.ShouldBe(0);
                apiClientFactory.Calls.ShouldBe(0);
            }
        }
    }

    [Fact]
    public async Task CreationAndBindingAcceptOpaqueIdempotencyKeysAndRejectUnsafeKeys()
    {
        string[] validKeys = [new string('k', 256), new string('k', 512)];
        foreach (string validKey in validKeys)
        {
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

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
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                CreationRequest() with { IdempotencyKey = unsafeKey! },
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                BindingRequest() with { IdempotencyKey = unsafeKey! },
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeFalse();
            creationResult.EquivalentExisting.ShouldBeFalse();
            creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            creationResult.ReasonCode.ShouldBe("github_mutation_intent_malformed");
            creationResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            creationResult.SafeTargetFingerprint.ShouldBeNull();

            bindingResult.IsSuccess.ShouldBeFalse();
            bindingResult.EquivalentExisting.ShouldBeFalse();
            bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            bindingResult.ReasonCode.ShouldBe("github_mutation_intent_malformed");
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
            creationJson.ShouldNotContain("token-sentinel", Case.Insensitive);
            bindingJson.ShouldNotContain("secret-key-sentinel", Case.Insensitive);
            bindingJson.ShouldNotContain("://", Case.Sensitive);
            bindingJson.ShouldNotContain("token-sentinel", Case.Insensitive);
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
        ProviderIdempotencyAdmission[] validReplayAdmissions =
        [
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-repository-creation-a",
                PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
                PriorOperationReference: PriorOperationReference,
                PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
                PriorCanonicalRepositoryId: "101"),
            new(
                ProviderIdempotencyDisposition.EquivalentReplay,
                "intent-repository-creation-a",
                PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
                PriorReconciliationReference: "reconciliation-prior-a",
                PriorOperationReference: PriorOperationReference,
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
                RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
                RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
                RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
                RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
                GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

                ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                    CreationRequest() with { IdempotencyKey = unsafeKey!, IdempotencyAdmission = admission },
                    TestContext.Current.CancellationToken);
                ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                    BindingRequest() with { IdempotencyKey = unsafeKey!, IdempotencyAdmission = admission },
                    TestContext.Current.CancellationToken);

                creationResult.IsSuccess.ShouldBeFalse();
                creationResult.EquivalentExisting.ShouldBeFalse();
                creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                creationResult.ReasonCode.ShouldBe("github_mutation_intent_malformed");
                creationResult.PriorOperationReference.ShouldBeNull();
                creationResult.PriorSafeOutcomeFingerprint.ShouldBeNull();
                creationResult.PriorReconciliationReference.ShouldBeNull();

                bindingResult.IsSuccess.ShouldBeFalse();
                bindingResult.EquivalentExisting.ShouldBeFalse();
                bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                bindingResult.ReasonCode.ShouldBe("github_mutation_intent_malformed");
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
                creationJson.ShouldNotContain("token-sentinel", Case.Insensitive);
                bindingJson.ShouldNotContain("secret-key-sentinel", Case.Insensitive);
                bindingJson.ShouldNotContain("://", Case.Sensitive);
                bindingJson.ShouldNotContain("token-sentinel", Case.Insensitive);
            }
        }
    }

    [Fact]
    public async Task CreationAndBindingAcceptValidBoundaryOpaqueFieldsAndRejectUnsafeValuesWithoutLeakage()
    {
        string validMaxOpaque = new('b', 512);
        {
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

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

        string[] fields = ["CorrelationId", "RepositoryBindingId", "ProviderBindingRef", "CredentialReferenceId"];
        ProviderIdempotencyAdmission replayAdmission = new(
            ProviderIdempotencyDisposition.EquivalentReplay,
            "intent-repository-creation-a",
            PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
            PriorOperationReference: PriorOperationReference,
            PriorOutcomeDisposition: ProviderPriorOutcomeDisposition.Success,
            PriorCanonicalRepositoryId: "101");

        foreach (string field in fields)
        {
            foreach (string? unsafeValue in unsafeValues)
            {
                RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
                RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
                RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
                RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
                GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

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
                creationResult.ReasonCode.ShouldBe("github_operation_evidence_malformed");
                creationResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
                creationResult.SafeTargetFingerprint.ShouldBeNull();
                creationResult.CorrelationId.ShouldBe(field == "CorrelationId" ? string.Empty : "correlation-a");
                creationResult.RepositoryBindingId.ShouldBe(field == "RepositoryBindingId" ? string.Empty : "repository-binding-a");
                creationResult.ProviderBindingRef.ShouldBe(field == "ProviderBindingRef" ? string.Empty : "binding-a");

                bindingResult.IsSuccess.ShouldBeFalse();
                bindingResult.EquivalentExisting.ShouldBeFalse();
                bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
                bindingResult.ReasonCode.ShouldBe("github_operation_evidence_malformed");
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
                creationJson.ShouldNotContain("token-sentinel", Case.Insensitive);
                bindingJson.ShouldNotContain("secret-boundary-sentinel", Case.Insensitive);
                bindingJson.ShouldNotContain("://", Case.Sensitive);
                bindingJson.ShouldNotContain("token-sentinel", Case.Insensitive);
                if (!string.IsNullOrWhiteSpace(unsafeValue))
                {
                    creationJson.ShouldNotContain(unsafeValue, Case.Sensitive);
                    bindingJson.ShouldNotContain(unsafeValue, Case.Sensitive);
                }
            }
        }

        // Earlier boundary failures (e.g. unsupported provider family) must also sanitize unsafe echoed fields.
        {
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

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
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

            ProviderRepositoryCreationResult creationResult = await provider.CreateRepositoryAsync(
                creationMutations[index](CreationRequest()),
                TestContext.Current.CancellationToken);
            ProviderRepositoryBindingResult bindingResult = await provider.ValidateRepositoryBindingAsync(
                bindingMutations[index](BindingRequest()),
                TestContext.Current.CancellationToken);

            creationResult.IsSuccess.ShouldBeFalse();
            creationResult.EquivalentExisting.ShouldBeFalse();
            creationResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            creationResult.ReasonCode.ShouldBe("github_operation_evidence_malformed");
            creationResult.SafeRemediationCode.ShouldBe("provider_validation_failed_remediation");
            creationResult.SafeTargetFingerprint.ShouldBeNull();
            creationResult.CorrelationId.ShouldBe("correlation-a");
            creationResult.RepositoryBindingId.ShouldBe("repository-binding-a");
            creationResult.ProviderBindingRef.ShouldBe("binding-a");

            bindingResult.IsSuccess.ShouldBeFalse();
            bindingResult.EquivalentExisting.ShouldBeFalse();
            bindingResult.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
            bindingResult.ReasonCode.ShouldBe("github_operation_evidence_malformed");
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
    public async Task DeniesReservedTenantBeforeAnyTargetCredentialOrProviderAccess()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest() with { ManagedTenantId = "system" },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task AThrowingTargetResolverIsMappedAndNeverReachesCredentialsOrTheProvider()
    {
        ThrowingProviderRepositoryTargetResolver targetResolver = new();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("github_repository_target_resolution_unavailable");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
        JsonSerializer.Serialize(result).ShouldNotContain("acme", Case.Insensitive);
    }

    [Fact]
    public async Task AResolverThatReportsSuccessWithNoTargetIsMappedInsteadOfThrowing()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.SuccessWithoutTarget();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("resolved_provider_target_malformed");
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task AnUntrustedResolverReasonCodeNeverReachesThePublicResult()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Failure(
            ProviderFailureCategory.ProviderConfigurationMissing,
            "owner_acme_repo_secret_not_found");
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldNotContain("acme", Case.Insensitive);
        result.ReasonCode.ShouldNotContain("secret", Case.Insensitive);
        JsonSerializer.Serialize(result).ShouldNotContain("acme", Case.Insensitive);
    }

    [Fact]
    public async Task RejectsMalformedRepositoryCreationAdmissionBeforeAnyProviderAccess()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest() with { IdempotencyAdmission = null! },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("github_mutation_intent_malformed");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task RejectsMalformedRepositoryBindingAdmissionBeforeAnyProviderAccess()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryBindingResult result = await provider.ValidateRepositoryBindingAsync(
            BindingRequest() with { IdempotencyAdmission = null! },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("github_mutation_intent_malformed");
        targetResolver.BindingCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task RejectsUndefinedRepositoryCreationDispositionInsteadOfTreatingItAsExpired()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest((ProviderIdempotencyDisposition)42),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("github_mutation_intent_malformed");
        result.ReasonCode.ShouldNotBe("idempotency_key_expired");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task RejectsBlankRepositoryCreationIntentFingerprintBeforeAnyProviderAccess()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClientFactory apiClientFactory = new(RecordingGitHubApiClient.Success());
        GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest() with
            {
                IdempotencyAdmission = new ProviderIdempotencyAdmission(
                    ProviderIdempotencyDisposition.Fresh,
                    "   "),
            },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.ReasonCode.ShouldBe("github_mutation_intent_malformed");
        targetResolver.CreationCalls.ShouldBe(0);
        credentialResolver.Calls.ShouldBe(0);
        apiClientFactory.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task FreshRepositoryCreationCarryingPriorEvidenceRejectsBeforeProviderAccess()
    {
        RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
        RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
        RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
        GitHubProvider provider = new(credentialResolver, new RecordingGitHubApiClientFactory(apiClient), targetResolver, TestTimeProvider());

        ProviderRepositoryCreationResult result = await provider.CreateRepositoryAsync(
            CreationRequest(ProviderIdempotencyDisposition.Fresh, PriorOutcomeFingerprint),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.EquivalentExisting.ShouldBeFalse();
        result.FailureCategory.ShouldBe(ProviderFailureCategory.ProviderValidationFailed);
        result.ReasonCode.ShouldBe("github_mutation_intent_malformed");
        targetResolver.CreationCalls.ShouldBe(0);
        apiClient.RepositoryCreationCalls.ShouldBe(0);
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
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(now));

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
            "intent-repository-creation-a",
            PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
            PriorOperationReference: PriorOperationReference,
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
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(now));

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
            creationJson.ShouldNotContain("token-sentinel", Case.Insensitive);
            bindingJson.ShouldNotContain("secret-authz-sentinel", Case.Insensitive);
            bindingJson.ShouldNotContain("://", Case.Sensitive);
            bindingJson.ShouldNotContain("token-sentinel", Case.Insensitive);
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
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(now));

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
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, new FixedTimeProvider(now));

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
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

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
            "intent-repository-creation-a",
            PriorSafeOutcomeFingerprint: PriorOutcomeFingerprint,
            PriorOperationReference: PriorOperationReference,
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
            RecordingProviderRepositoryTargetResolver targetResolver = RecordingProviderRepositoryTargetResolver.Success();
            RecordingGitHubCredentialResolver credentialResolver = RecordingGitHubCredentialResolver.Success("token-sentinel");
            RecordingGitHubApiClient apiClient = RecordingGitHubApiClient.Success();
            RecordingGitHubApiClientFactory apiClientFactory = new(apiClient);
            GitHubProvider provider = new(credentialResolver, apiClientFactory, targetResolver, TestTimeProvider());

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
            result.ReasonCode.ShouldBe("github_operation_evidence_malformed");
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
            serialized.ShouldNotContain("token-sentinel", Case.Insensitive);
            if (!string.IsNullOrWhiteSpace(unsafeProfile))
            {
                serialized.ShouldNotContain(unsafeProfile, Case.Sensitive);
            }
        }
    }

    private static TimeProvider TestTimeProvider()
        => new FixedTimeProvider(DateTimeOffset.Parse("2026-05-24T07:01:00+00:00"));

    private static ProviderRepositoryCreationRequest CreationRequest(
        ProviderIdempotencyDisposition disposition = ProviderIdempotencyDisposition.Fresh,
        string? priorSafeOutcomeFingerprint = null,
        ProviderPriorOutcomeDisposition? priorOutcomeDisposition = null,
        ProviderFailureCategory priorFailureCategory = ProviderFailureCategory.None,
        string? priorReasonCode = null,
        bool priorRetryable = false)
        => new(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            ProviderBindingRef: "binding-a",
            CredentialReferenceId: "credential-ref-a",
            RepositoryBindingId: "repository-binding-a",
            ProviderFamily: "github",
            ProviderKey: "github",
            TargetEvidence: ProviderCapabilityTestData.TargetEvidence() with
            {
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["safe_target_fingerprint"] = "safe-target-a",
                    ["operation_scope"] = "repository_creation",
                },
            },
            CredentialModeRequirements: [ProviderCredentialMode.AppInstallationReference],
            AuthorizationEvidence: new ProviderAuthorizationEvidenceSnapshot(
                "authz-snapshot-default",
                DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                "fresh"),
            CorrelationId: "correlation-a",
            IdempotencyKey: "idempotency-binding-a",
            IdempotencyAdmission: Admission(
                disposition,
                "intent-repository-creation-a",
                priorSafeOutcomeFingerprint,
                priorOutcomeDisposition,
                priorFailureCategory,
                priorReasonCode,
                priorRetryable),
            RepositoryProfileRef: "repository-profile-a");

    private static ProviderRepositoryBindingRequest BindingRequest(
        ProviderIdempotencyDisposition disposition = ProviderIdempotencyDisposition.Fresh,
        string? priorSafeOutcomeFingerprint = null,
        ProviderPriorOutcomeDisposition? priorOutcomeDisposition = null,
        ProviderFailureCategory priorFailureCategory = ProviderFailureCategory.None,
        string? priorReasonCode = null,
        bool priorRetryable = false)
        => new(
            ManagedTenantId: "tenant-a",
            OrganizationId: "organization-a",
            ProviderBindingRef: "binding-a",
            CredentialReferenceId: "credential-ref-a",
            RepositoryBindingId: "repository-binding-a",
            ExternalRepositoryRef: "external-repository-a",
            ExternalRepositoryRefFingerprint: "external-ref-fingerprint-a",
            BranchRefPolicyRef: "branch-ref-policy-a",
            ProviderFamily: "github",
            ProviderKey: "github",
            TargetEvidence: ProviderCapabilityTestData.TargetEvidence() with
            {
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["safe_target_fingerprint"] = "safe-target-a",
                    ["operation_scope"] = "existing_repository_binding",
                },
            },
            CredentialModeRequirements: [ProviderCredentialMode.AppInstallationReference],
            AuthorizationEvidence: new ProviderAuthorizationEvidenceSnapshot(
                "authz-snapshot-default",
                DateTimeOffset.Parse("2026-05-24T07:00:00+00:00"),
                "fresh"),
            CorrelationId: "correlation-a",
            IdempotencyKey: "idempotency-binding-a",
            IdempotencyAdmission: Admission(
                disposition,
                "intent-repository-binding-a",
                priorSafeOutcomeFingerprint,
                priorOutcomeDisposition,
                priorFailureCategory,
                priorReasonCode,
                priorRetryable));
}

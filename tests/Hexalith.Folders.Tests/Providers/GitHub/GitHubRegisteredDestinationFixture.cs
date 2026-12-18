using Hexalith.Folders.Providers.GitHub;
using Hexalith.Folders.Providers.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Hexalith.Folders.Tests.Providers.GitHub;

internal static class GitHubRegisteredDestinationFixture
{
    /// <summary>Gets the logical host expected by the registered GitHub client.</summary>
    internal static string ApiHost => OctokitGitHubApiClientFactory.ApiOrigin.Host;

    private static ProviderRepositoryResolvedTarget Target => new(
        "fixture", "repository", ProviderRepositoryVisibility.Private, "main", "main",
        RequireProtectedRef: false, RequireContentsPermission: true, RequireAdministrationPermission: false,
        ExpectedCanonicalRepositoryId: null, EquivalentExistingAuthorized: false);

    internal static async Task<string?> ExecuteAsync(IServiceProvider registrations, string credential, string host, bool mutation, CancellationToken token, bool raw)
    {
        GitHubCredentialLease lease = GitHubCredentialLease.CreateForTesting(credential);
        await using var leaseScope = lease.ConfigureAwait(false);
        IGitHubApiClient client = await CreateClientAsync(registrations, lease, token).ConfigureAwait(false);
        if (raw)
        {
            GitHubOperationStatusResult observation = await client.GetOperationStatusAsync(
                new(new ProviderGitOperationResolvedTarget("fixture", "repository", "heads/main", new string('a', 40)),
                    new string('b', 40)), token).ConfigureAwait(false);
            return observation.IsSuccess ? null : observation.FailureCondition.ToString();
        }

        if (mutation)
        {
            GitHubRepositoryCreationResult mutationResult = await client.CreateRepositoryAsync(
                new("tenant-a", "organization-a", "binding-a", "repository-binding-a", Target,
                    ProviderCredentialMode.AppInstallationReference, "2022-11-28", "safe-target-fingerprint",
                    "corr-a", "idem-a"), token).ConfigureAwait(false);
            return mutationResult.IsSuccess ? null : mutationResult.FailureCondition.ToString();
        }

        GitHubRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(new(
            "tenant-a", "organization-a", "binding-a", "repository-binding-a",
            Target,
            ProviderCredentialMode.AppInstallationReference, "2022-11-28", "safe-target-fingerprint", "corr-a", "idem-a"),
            token).ConfigureAwait(false);
        return result.IsSuccess ? null : result.FailureCondition.ToString();
    }

    internal static ValueTask<IGitHubApiClient> CreateClientAsync(
        IServiceProvider registrations,
        GitHubCredentialLease lease,
        CancellationToken token)
    {
        IGitHubApiClientFactory factory = registrations.GetRequiredService<IGitHubApiClientFactory>();
        factory.ShouldBeOfType<OctokitGitHubApiClientFactory>();
        return factory.CreateAsync(new(
            "Synthetic-Folders", "2022-11-28", ProviderCredentialMode.AppInstallationReference, "binding-a", "corr-a", "tenant-a"),
            lease, token);
    }
}

using Hexalith.Folders.Providers.Forgejo;
using Hexalith.Folders.Providers.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Hexalith.Folders.Tests.Providers.Forgejo;

internal static class ForgejoRegisteredDestinationFixture
{
    private static ProviderRepositoryResolvedTarget Target => new(
        "fixture", "repository", ProviderRepositoryVisibility.Private, "main", "main",
        RequireProtectedRef: false, RequireContentsPermission: true, RequireAdministrationPermission: false,
        ExpectedCanonicalRepositoryId: null, EquivalentExistingAuthorized: false);

    internal static async Task<string?> ExecuteAsync(IServiceProvider registrations, string credential, string host, bool mutation, CancellationToken token)
    {
        IForgejoApiClientFactory factory = registrations.GetRequiredService<IForgejoApiClientFactory>();
        factory.ShouldBeOfType<ForgejoHttpApiClientFactory>();
        ForgejoCredentialLease lease = ForgejoCredentialLease.CreateForTesting(credential);
        await using var leaseScope = lease.ConfigureAwait(false);
        IForgejoApiClient client = await factory.CreateAsync(
            new(ForgejoProviderConstants.ProductHeader, new Uri($"https://{host}/"),
                ForgejoProviderConstants.ApiSurfaceVersion, ProviderCredentialMode.UserDelegatedReference, "binding-a", "corr-a", "tenant-a"),
            lease, token).ConfigureAwait(false);
        await using var clientScope = client.ConfigureAwait(false);
        if (mutation)
        {
            ForgejoRepositoryCreationResult mutationResult = await client.CreateRepositoryAsync(
                new("tenant-a", "organization-a", "binding-a", "repository-binding-a", Target,
                    ProviderCredentialMode.UserDelegatedReference, ForgejoProviderConstants.ApiSurfaceVersion,
                    "16.0.3", "safe-target-fingerprint", "corr-a", "idem-a"), token).ConfigureAwait(false);
            return mutationResult.IsSuccess ? null : mutationResult.FailureCondition.ToString();
        }

        ForgejoReadinessResult result = await client.GetReadinessAsync(new(
            "tenant-a", "organization-a", "binding-a", ProviderCredentialMode.UserDelegatedReference,
            ForgejoProviderConstants.ApiSurfaceVersion, "16.0.3", "safe-target-fingerprint", "corr-a"), token).ConfigureAwait(false);
        return result.IsSuccess ? null : result.FailureCondition.ToString();
    }

}

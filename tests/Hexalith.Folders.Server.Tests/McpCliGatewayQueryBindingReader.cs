using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Queries.ProviderReadiness;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Supplies unusable binding authority to the production readiness service.</summary>
internal sealed class McpCliGatewayQueryBindingReader(string scenario) : IProviderReadinessBindingReader
{
    /// <inheritdoc/>
    public Task<OrganizationProviderBinding?> GetAsync(ProviderReadinessBindingReadRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (scenario == "profile-drift")
        {
            throw new ProviderBindingProfileDriftException();
        }

        return Task.FromResult<OrganizationProviderBinding?>(new(
            scenario == "tenant-mismatch" ? "other-tenant" : request.ManagedTenantId,
            request.ManagedTenantId,
            scenario == "reference-mismatch" ? "opaque_OtherProvider" : request.ProviderBindingRef,
            scenario == "prohibited-endpoint" ? "forgejo" : "github",
            McpCliGatewayQueryFixture.Credential,
            scenario == "prohibited-endpoint"
                ? new("fixture-policy", new Dictionary<string, string> { ["authorized_base_url"] = "https://127.0.0.1/" })
                : OrganizationProviderBindingPolicy.Empty,
            OrganizationProviderBindingPolicy.Empty,
            request.CorrelationId,
            McpCliGatewayQueryFixture.TaskId,
            "fixture-key",
            "fixture-fingerprint",
            "configured",
            DateTimeOffset.UtcNow));
    }
}

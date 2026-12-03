namespace Hexalith.Folders.Tests.Providers.Shared;

/// <summary>Fails if a provider registration inherits a host-wide outgoing handler.</summary>
internal sealed class ProviderEgressAmbientHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new InvalidOperationException("The provider request inherited a host-wide handler.");
}

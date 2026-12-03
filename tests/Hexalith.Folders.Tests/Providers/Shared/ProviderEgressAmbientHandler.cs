namespace Hexalith.Folders.Tests.Providers.Shared;

/// <summary>Fails if a provider registration inherits a host-wide outgoing handler.</summary>
internal sealed class ProviderEgressAmbientHandler : DelegatingHandler
{
    /// <summary>Gets whether the handler was disposed instead of added to the transport.</summary>
    internal bool IsDisposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            IsDisposed = true;
        }

        base.Dispose(disposing);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new InvalidOperationException("The provider request inherited a host-wide handler.");
}

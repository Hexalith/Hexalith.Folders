using System.Net;

namespace Hexalith.Folders.Providers.Shared;

/// <summary>Admits absolute requests and follows only bounded, same-authority read redirects.</summary>
internal sealed class ProviderDestinationHttpHandler(ProviderDestinationPolicy policy, Uri? expectedOrigin) : DelegatingHandler
{
    private const int MaximumRedirects = 3;

    /// <summary>Keeps the caller cancellation bound to the connection's DNS resolution.</summary>
    internal static readonly HttpRequestOptionsKey<CancellationToken> RequestCancellation = new("Folders.ProviderRequestCancellation");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!policy.TryCanonicalize(request.RequestUri, out Uri original)
            || request.Headers.Host is not null
            || (expectedOrigin is not null && !ProviderDestinationPolicy.IsSameAuthority(expectedOrigin, original)))
        {
            throw new ProviderDestinationProhibitedException();
        }

        request.Headers.Remove("Cookie");
        request.Headers.Remove("Proxy-Authorization");
        request.RequestUri = original;
        request.Options.Set(RequestCancellation, cancellationToken);
        // QUIC has a separate connection path that does not use SocketsHttpHandler.ConnectCallback.
        if (request.Version.Major >= 3)
        {
            request.Version = HttpVersion.Version20;
            request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        }
        else if (request.VersionPolicy == HttpVersionPolicy.RequestVersionOrHigher)
        {
            request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        }

        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        for (int followed = 0; IsRedirect(response.StatusCode) && response.Headers.Location is { } location; followed++)
        {
            // A mutation may already have reached the original server. Return the original
            // response to its adapter and never copy the mutation or its body to a redirect.
            if ((request.Method != HttpMethod.Get && request.Method != HttpMethod.Head) || request.Content is not null)
            {
                return response;
            }

            Uri current = response.RequestMessage?.RequestUri ?? original;
            response.Dispose();
            if (followed == MaximumRedirects || !Uri.TryCreate(current, location, out Uri? next)
                || !policy.TryCanonicalize(next, out Uri target)
                || !ProviderDestinationPolicy.IsSameAuthority(original, target))
            {
                throw new ProviderDestinationProhibitedException();
            }

            using HttpRequestMessage redirected = new(request.Method, target)
            {
                Version = request.Version,
                VersionPolicy = request.VersionPolicy,
            };
            redirected.Options.Set(RequestCancellation, cancellationToken);
            foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers)
            {
                redirected.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            response = await base.SendAsync(redirected, cancellationToken).ConfigureAwait(false);
            // Keep the effective URL for the next relative redirect even with a custom transport.
            response.RequestMessage ??= redirected;
        }

        return response;
    }

    private static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}

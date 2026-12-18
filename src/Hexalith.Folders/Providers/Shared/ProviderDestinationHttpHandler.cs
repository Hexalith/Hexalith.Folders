using System.Net;

using Hexalith.Folders.Providers.RateLimiting;

namespace Hexalith.Folders.Providers.Shared;

/// <summary>Admits absolute requests and follows only bounded, same-authority read redirects.</summary>
internal sealed class ProviderDestinationHttpHandler(
    ProviderDestinationPolicy policy,
    Uri? expectedOrigin,
    ProviderDestinationMeterFactory? meterFactory = null) : DelegatingHandler
{
    private const int MaximumRedirects = 3;

    /// <summary>Keeps the caller cancellation bound to the connection's DNS resolution.</summary>
    internal static readonly HttpRequestOptionsKey<CancellationToken> RequestCancellation = new("Folders.ProviderRequestCancellation");

    /// <summary>Binds a provider request to the authority admitted before credentials were obtained.</summary>
    internal static readonly HttpRequestOptionsKey<Uri> RequestOrigin = new("Folders.ProviderRequestOrigin");

    /// <inheritdoc />
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new ProviderDestinationProhibitedException();

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool hasRequestOrigin = request.Options.TryGetValue(RequestOrigin, out Uri? requestOrigin);
        if (!policy.TryCanonicalize(request.RequestUri, out Uri original)
            || request.Headers.Contains("Host")
            || (expectedOrigin is not null && !ProviderDestinationPolicy.IsSameAuthority(expectedOrigin, original))
            || (hasRequestOrigin
                && (requestOrigin is null || !ProviderDestinationPolicy.IsSameAuthority(requestOrigin, original))))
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
        HttpRequestMessage? redirected = null;
        try
        {
            for (int followed = 0; IsRedirect(response.StatusCode) && response.Headers.Location is { } location; followed++)
            {
                // A mutation may already have reached the original server. Never replay it.
                if ((request.Method != HttpMethod.Get && request.Method != HttpMethod.Head) || request.Content is not null)
                {
                    break;
                }

                Uri current = redirected?.RequestUri ?? original;
                redirected?.Dispose();
                redirected = null;
                Uri target;
                using (HttpResponseMessage redirect = response)
                {
                    if (followed == MaximumRedirects || !Uri.TryCreate(current, location, out Uri? next)
                        || !policy.TryCanonicalize(next, out target)
                        || !ProviderDestinationPolicy.IsSameAuthority(original, target))
                    {
                        throw new ProviderDestinationProhibitedException();
                    }

                    if (ProviderRateLimitingHandler.AdmitRedirect(request, redirect) is { } denied)
                    {
                        return denied;
                    }
                }

                redirected = new HttpRequestMessage(request.Method, target)
                {
                    Version = request.Version,
                    VersionPolicy = request.VersionPolicy,
                };
                redirected.Options.Set(RequestCancellation, cancellationToken);
                if (requestOrigin is not null)
                {
                    redirected.Options.Set(RequestOrigin, requestOrigin);
                }

                foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers)
                {
                    redirected.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }

                response = await base.SendAsync(redirected, cancellationToken).ConfigureAwait(false);
                response.RequestMessage ??= redirected;
            }

            // The final contentless request stays usable through response.RequestMessage.
            redirected = null;
            return response;
        }
        finally
        {
            redirected?.Dispose();
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                meterFactory?.Dispose();
            }
        }
    }

    private static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}

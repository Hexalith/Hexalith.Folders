using System.Net;

using Hexalith.Folders.Providers.RateLimiting;

namespace Hexalith.Folders.Providers.GitHub;

/// <summary>Reads Octokit response bodies while the HTTP request deadline is still active.</summary>
internal sealed class GitHubResponseBufferingHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            if (response.StatusCode is >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest)
            {
                // The guarded transport already handled permitted read redirects. Prevent Octokit
                // from interpreting a residual response as success or resending a dispatched write.
                throw new HttpRequestException("GitHub returned an unfollowed redirect.", null, response.StatusCode);
            }

            // A bare 429 after a write is ambiguous. Only a local rejection or an explicit
            // provider quota refusal carries evidence that a retry could be safe.
            if (request.Method == HttpMethod.Post && response.StatusCode == HttpStatusCode.TooManyRequests
                && !ProviderRateLimitingHandler.IsLocalDenial(response)
                && (!response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining)
                    || remaining.ToArray() is not ["0"]))
            {
                throw new HttpRequestException("GitHub mutation outcome unconfirmed.");
            }

            await response.Content.LoadIntoBufferAsync(1_048_576, cancellationToken).ConfigureAwait(false);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}

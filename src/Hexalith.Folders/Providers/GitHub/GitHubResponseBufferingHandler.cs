using System.Net;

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

            await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}

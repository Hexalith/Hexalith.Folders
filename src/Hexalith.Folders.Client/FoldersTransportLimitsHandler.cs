using Hexalith.Folders.Client.Convenience;

namespace Hexalith.Folders.Client;

/// <summary>Applies C4 while the HTTP timeout still covers the generated client's headers-only send.</summary>
internal sealed class FoldersTransportLimitsHandler : DelegatingHandler
{
    /// <summary>Checks request size before dispatch and bounds even chunked responses before NSwag reads them.</summary>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Content is { } content)
        {
            string? path = request.RequestUri?.AbsolutePath;
            bool upload = path?.EndsWith("/files/add", StringComparison.Ordinal) == true
                || path?.EndsWith("/files/change", StringComparison.Ordinal) == true;
            int limit = upload ? content is MultipartContent ? FileUpload.MaximumFileBytes : 524_288 : 65_536;
            await BufferRequestAsync(content, limit, cancellationToken).ConfigureAwait(false);
        }

        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            // Generated operations use ResponseHeadersRead, bypassing MaxResponseContentBufferSize.
            await BufferAsync(response.Content, FileUpload.MaximumFileBytes, isRequest: false, cancellationToken).ConfigureAwait(false);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>Checks the full serialized body, including multipart headers and delimiters.</summary>
    internal static Task BufferRequestAsync(HttpContent content, int limit, CancellationToken cancellationToken)
        => BufferAsync(content, limit, isRequest: true, cancellationToken);

    private static async Task BufferAsync(HttpContent content, int limit, bool isRequest, CancellationToken cancellationToken)
    {
        try
        {
            await content.LoadIntoBufferAsync(limit, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new FoldersTransportLimitException(isRequest);
        }
    }
}

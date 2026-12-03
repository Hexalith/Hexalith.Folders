using System.Net;
using System.Net.Http.Headers;

using Hexalith.Folders.Providers.Shared;
using LibGit2Sharp;

namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>Bridges one stateless smart-HTTP action without giving libgit2 a network socket.</summary>
internal sealed class ForgejoPinnedGitStream(
    SmartSubtransport subtransport,
    ForgejoPinnedGitSession session,
    GitSmartSubtransportAction action) : SmartSubtransportStream(subtransport)
{
    private const int ChunkSize = 8192;
    private const int NativeError = -1;
    private readonly MemoryStream _upload = new();
    private readonly byte[] _downloadBuffer = new byte[ChunkSize];
    private HttpResponseMessage? _response;
    private Stream? _download;
    private long _received;

    /// <inheritdoc />
    public override int Write(Stream dataStream, long length)
    {
        if (_download is not null || length < 0
            || action is GitSmartSubtransportAction.UploadPackList or GitSmartSubtransportAction.ReceivePackList)
        {
            return Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
        }

        if (length > session.State.MaximumTransferBytes - _upload.Length)
        {
            return Fail(ForgejoApiFailureCondition.TransferLimitExceeded);
        }

        try
        {
            session.TransportCancellation.ThrowIfCancellationRequested();
            long previous = _upload.Length;
            dataStream.CopyTo(_upload, ChunkSize);
            return _upload.Length - previous == length ? 0 : Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
        }
        catch (OperationCanceledException)
        {
            return Fail(CancellationFailure());
        }
        catch (IOException)
        {
            return Fail(ForgejoApiFailureCondition.ServerUnavailable);
        }
    }

    /// <inheritdoc />
    public override int Read(Stream dataStream, long length, out long bytesRead)
    {
        bytesRead = 0;
        try
        {
            session.TransportCancellation.ThrowIfCancellationRequested();
            if (_download is null && !OpenResponseAsync().GetAwaiter().GetResult())
            {
                return NativeError;
            }

            int count = _download!.ReadAsync(
                _downloadBuffer.AsMemory(0, (int)Math.Min(length, _downloadBuffer.Length)),
                session.TransportCancellation).AsTask().GetAwaiter().GetResult();
            _received += count;
            if (_received > session.State.MaximumTransferBytes)
            {
                return Fail(ForgejoApiFailureCondition.TransferLimitExceeded);
            }

            dataStream.Write(_downloadBuffer, 0, count);
            bytesRead = count;
            return 0;
        }
        catch (HttpRequestException exception) when (ProviderDestinationProhibitedException.IsDenial(exception))
        {
            return Fail(ForgejoApiFailureCondition.EndpointDestinationProhibited);
        }
        catch (OperationCanceledException)
        {
            return Fail(CancellationFailure());
        }
        catch (InvalidDataException)
        {
            return Fail(ForgejoApiFailureCondition.ResponseLimitExceeded);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            return Fail(ForgejoApiFailureCondition.ServerUnavailable);
        }
    }

    /// <inheritdoc />
    protected override void Free()
    {
        try
        {
            _download?.Dispose();
            _response?.Dispose();
            _upload.Dispose();
        }
        finally
        {
            base.Free();
        }
    }

    private async Task<bool> OpenResponseAsync()
    {
        if (!session.State.Check(0))
        {
            return false;
        }

        (string service, bool listing) = action switch
        {
            GitSmartSubtransportAction.UploadPackList => ("git-upload-pack", true),
            GitSmartSubtransportAction.UploadPack => ("git-upload-pack", false),
            GitSmartSubtransportAction.ReceivePackList => ("git-receive-pack", true),
            GitSmartSubtransportAction.ReceivePack => ("git-receive-pack", false),
            _ => throw new InvalidOperationException(),
        };
        bool receivePack = action == GitSmartSubtransportAction.ReceivePack;
        if (receivePack && session.MarkReceivePackDispatch is null)
        {
            return session.State.Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
        }

        UriBuilder uri = new(session.Remote);
        uri.Path = $"{uri.Path.TrimEnd('/')}/{(listing ? "info/refs" : service)}";
        uri.Query = listing ? $"service={service}" : string.Empty;
        using HttpRequestMessage request = new(listing ? HttpMethod.Get : HttpMethod.Post, uri.Uri);
        request.Headers.Authorization = session.Authorization;
        request.Headers.TryAddWithoutValidation("Git-Protocol", "version=0");
        string responseMediaType = $"application/x-{service}-{(listing ? "advertisement" : "result")}";
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(responseMediaType));
        if (!listing)
        {
            _upload.Position = 0;
            request.Content = receivePack
                ? new ForgejoReceivePackContent(_upload, session.MarkReceivePackDispatch!)
                : new StreamContent(_upload);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue($"application/x-{service}-request");
        }

        CancellationToken token = session.TransportCancellation;
        _response = await session.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (_response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return session.State.Fail(ForgejoApiFailureCondition.RateLimit, ForgejoSmartHttpGitTransport.RetryAfter(_response));
        }

        if (_response.StatusCode != HttpStatusCode.OK)
        {
            return session.State.Fail(_response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => ForgejoApiFailureCondition.AuthenticationRequired,
                HttpStatusCode.Forbidden => ForgejoApiFailureCondition.PermissionInsufficient,
                HttpStatusCode.NotFound => ForgejoApiFailureCondition.NotFoundOrHidden,
                >= HttpStatusCode.InternalServerError => ForgejoApiFailureCondition.ServerUnavailable,
                _ => ForgejoApiFailureCondition.SmartHttpUnsupported,
            });
        }

        if (!string.Equals(_response.Content.Headers.ContentType?.MediaType, responseMediaType, StringComparison.OrdinalIgnoreCase))
        {
            return session.State.Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
        }

        if (listing)
        {
            byte[] advertisement = await ForgejoSmartHttpGitTransport.ReadBoundedAsync(_response.Content, token).ConfigureAwait(false);
            if (!ForgejoSmartHttpGitTransport.TryValidateAdvertisement(
                advertisement, service, session.Target, requireReportStatus: action == GitSmartSubtransportAction.ReceivePackList,
                out ForgejoApiFailureCondition failure))
            {
                return session.State.Fail(failure);
            }

            _download = new MemoryStream(advertisement, writable: false);
        }
        else
        {
            if (_response.Content.Headers.ContentLength > session.State.MaximumTransferBytes)
            {
                return session.State.Fail(ForgejoApiFailureCondition.TransferLimitExceeded);
            }

            _download = await _response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        }

        return true;
    }

    private ForgejoApiFailureCondition CancellationFailure()
        => session.CallerCancellation.IsCancellationRequested
            ? ForgejoApiFailureCondition.ObservationCancelled
            : ForgejoApiFailureCondition.OperationTimedOut;

    private int Fail(ForgejoApiFailureCondition condition)
    {
        _ = session.State.Fail(condition);
        return NativeError;
    }
}

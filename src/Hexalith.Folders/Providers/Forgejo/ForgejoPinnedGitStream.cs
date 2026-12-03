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
    private readonly byte[] _uploadBuffer = new byte[ChunkSize];
    private readonly byte[] _downloadBuffer = new byte[ChunkSize];
    private HttpResponseMessage? _response;
    private Stream? _download;
    private long _received;
    private bool _openAttempted;

    /// <inheritdoc />
    public override int Write(Stream dataStream, long length)
    {
        if (_openAttempted || length < 0
            || action is not (GitSmartSubtransportAction.UploadPack or GitSmartSubtransportAction.ReceivePack))
        {
            return Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
        }

        if (length > session.State.MaximumTransferBytes - _upload.Length)
        {
            return Fail(ForgejoApiFailureCondition.TransferLimitExceeded);
        }

        BeginReceivePack();
        try
        {
            if (!session.State.Check(0, CallerCancellationCondition()))
            {
                return NativeError;
            }

            while (length > 0)
            {
                if (!session.State.CheckExecution(CallerCancellationCondition()))
                {
                    return NativeError;
                }

                session.TransportCancellation.ThrowIfCancellationRequested();
                int count = dataStream.Read(_uploadBuffer, 0, (int)Math.Min(length, _uploadBuffer.Length));
                if (count == 0)
                {
                    return Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
                }

                _upload.Write(_uploadBuffer, 0, count);
                length -= count;
            }

            return 0;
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
        if (length < 0)
        {
            return Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
        }

        BeginReceivePack();
        try
        {
            if (!session.State.Check(_received, CallerCancellationCondition()))
            {
                return Fail(session.State.FailureCondition);
            }

            if (length == 0)
            {
                return 0;
            }

            session.TransportCancellation.ThrowIfCancellationRequested();
            if (_download is null)
            {
                if (_openAttempted)
                {
                    return NativeError;
                }

                _openAttempted = true;
                if (!OpenResponseAsync().GetAwaiter().GetResult())
                {
                    return NativeError;
                }

                if (!session.State.CheckExecution(CallerCancellationCondition()))
                {
                    return Fail(session.State.FailureCondition);
                }
            }

            int readLength = (int)Math.Min(length, _downloadBuffer.Length);
            long remaining = session.State.MaximumTransferBytes - _received;
            if (remaining < 0)
            {
                return Fail(ForgejoApiFailureCondition.TransferLimitExceeded);
            }

            if (remaining < readLength)
            {
                // Look for one byte past the ceiling without passing it to the native stream.
                readLength = (int)remaining + 1;
            }

            int count = _download!.ReadAsync(
                _downloadBuffer.AsMemory(0, readLength),
                session.TransportCancellation).AsTask().GetAwaiter().GetResult();
            if (count > remaining)
            {
                return Fail(ForgejoApiFailureCondition.TransferLimitExceeded);
            }

            _received += count;
            if (!session.State.CheckExecution(CallerCancellationCondition()))
            {
                return Fail(session.State.FailureCondition);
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
            ReleaseResponse();
            _upload.Dispose();
        }
        finally
        {
            base.Free();
        }
    }

    private async Task<bool> OpenResponseAsync()
    {
        (string? service, bool listing) = action switch
        {
            GitSmartSubtransportAction.UploadPackList => ("git-upload-pack", true),
            GitSmartSubtransportAction.UploadPack => ("git-upload-pack", false),
            GitSmartSubtransportAction.ReceivePackList => ("git-receive-pack", true),
            GitSmartSubtransportAction.ReceivePack => ("git-receive-pack", false),
            _ => (null, false),
        };
        if (service is null)
        {
            return session.State.Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
        }

        bool receivePack = action == GitSmartSubtransportAction.ReceivePack;
        if (receivePack && session.MarkReceivePackDispatch is null)
        {
            return session.State.Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
        }

        UriBuilder uri = new(session.Remote);
        uri.Path = $"{uri.Path.TrimEnd('/')}/{(listing ? "info/refs" : service)}";
        uri.Query = listing ? $"service={service}" : string.Empty;
        using HttpRequestMessage request = new(listing ? HttpMethod.Get : HttpMethod.Post, uri.Uri);
        request.Options.Set(ProviderDestinationHttpHandler.RequestOrigin, session.AuthorizedBaseUri);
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
        HttpResponseMessage response = await session.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        try
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return session.State.Fail(ForgejoApiFailureCondition.RateLimit, ForgejoSmartHttpGitTransport.RetryAfter(response));
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return session.State.Fail(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => ForgejoApiFailureCondition.AuthenticationRequired,
                    HttpStatusCode.Forbidden => ForgejoApiFailureCondition.PermissionInsufficient,
                    HttpStatusCode.NotFound => ForgejoApiFailureCondition.NotFoundOrHidden,
                    >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest => ForgejoApiFailureCondition.RedirectCrossOrigin,
                    >= HttpStatusCode.InternalServerError => ForgejoApiFailureCondition.ServerUnavailable,
                    _ => ForgejoApiFailureCondition.SmartHttpUnsupported,
                });
            }

            if (!string.Equals(response.Content.Headers.ContentType?.MediaType, responseMediaType, StringComparison.OrdinalIgnoreCase))
            {
                return session.State.Fail(ForgejoApiFailureCondition.SmartHttpUnsupported);
            }

            if (listing)
            {
                byte[] advertisement = await ForgejoSmartHttpGitTransport.ReadBoundedAsync(response.Content, token).ConfigureAwait(false);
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
                if (response.Content.Headers.ContentLength > session.State.MaximumTransferBytes)
                {
                    return session.State.Fail(ForgejoApiFailureCondition.TransferLimitExceeded);
                }

                _download = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            }

            _response = response;
            return true;
        }
        finally
        {
            if (_response is null)
            {
                response.Dispose();
            }
        }
    }

    private ForgejoApiFailureCondition CancellationFailure()
        => session.CallerCancellation.IsCancellationRequested
            ? CallerCancellationCondition()
            : ForgejoApiFailureCondition.OperationTimedOut;

    private ForgejoApiFailureCondition CallerCancellationCondition()
        => action == GitSmartSubtransportAction.ReceivePack && session.DispatchState?.MutationDispatched != true
            ? ForgejoApiFailureCondition.CancellationBeforeDispatch
            : ForgejoApiFailureCondition.ObservationCancelled;

    private void BeginReceivePack()
    {
        if (action == GitSmartSubtransportAction.ReceivePack && !_openAttempted)
        {
            session.DispatchState?.BeginReceivePack();
        }
    }

    private int Fail(ForgejoApiFailureCondition condition)
    {
        _ = session.State.Fail(condition);
        ReleaseResponse();
        return NativeError;
    }

    private void ReleaseResponse()
    {
        _download?.Dispose();
        _download = null;
        _response?.Dispose();
        _response = null;
    }
}

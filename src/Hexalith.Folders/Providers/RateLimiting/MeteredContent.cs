using System.Net;

namespace Hexalith.Folders.Providers.RateLimiting;

/// <summary>Retains provider concurrency and the request deadline while callers consume a bounded response.</summary>
internal sealed class MeteredContent : HttpContent
{
    private readonly HttpContent _inner;
    private System.Threading.RateLimiting.RateLimitLease? _slot;
    private readonly CancellationTokenSource _deadline;

    /// <summary>Preserves the original content headers and assumes ownership of the lease and deadline.</summary>
    internal MeteredContent(HttpContent inner, ProviderRateLimitLease lease, CancellationTokenSource deadline)
    {
        _inner = inner;
        _slot = lease.Slot;
        _deadline = deadline;
        foreach (var header in inner.Headers.NonValidated)
        {
            Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _inner.Headers.ContentLength ?? -1;
        return length >= 0;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        => SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_deadline.Token, cancellationToken);
        try
        {
            await _inner.CopyToAsync(stream, context, linked.Token).ConfigureAwait(false);
        }
        finally
        {
            ReleaseSlot();
        }
    }

    protected override Task<Stream> CreateContentReadStreamAsync()
        => CreateContentReadStreamAsync(CancellationToken.None);

    protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_deadline.Token, cancellationToken);
        try
        {
            Stream stream = await _inner.ReadAsStreamAsync(linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);
            return new DeadlineStream(stream, _deadline.Token, ReleaseSlot);
        }
        catch
        {
            ReleaseSlot();
            throw;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleaseSlot();
            _deadline.Dispose();
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }

    private void ReleaseSlot() => Interlocked.Exchange(ref _slot, null)?.Dispose();
}

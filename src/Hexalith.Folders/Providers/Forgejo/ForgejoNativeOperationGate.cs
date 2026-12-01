namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>
/// Serializes native smart-Git operations for one <see cref="ForgejoHttpApiClient"/> instance
/// while deferring semaphore disposal until active waiters and transferred permits finish.
/// </summary>
internal sealed class ForgejoNativeOperationGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private int _activeReferences = 1;
    private int _disposed;

    /// <summary>
    /// Gets whether the underlying semaphore has been disposed after all permits and waiters drained.
    /// </summary>
    internal bool IsUnderlyingSemaphoreDisposed => Volatile.Read(ref _activeReferences) == 0;

    /// <summary>
    /// Acquires the single native-operation permit for this gate.
    /// </summary>
    /// <param name="cancellationToken">The bounded cancellation token for acquiring the permit.</param>
    /// <returns>A permit that must be released by the caller or transferred to a native worker.</returns>
    /// <exception cref="ObjectDisposedException">The gate has already been disposed.</exception>
    public async ValueTask<ForgejoNativeOperationPermit> AcquireAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(!TryAddReference(), this);

        try
        {
            await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new ForgejoNativeOperationPermit(this);
        }
        catch
        {
            ReleaseReference();
            throw;
        }
    }

    /// <summary>
    /// Releases a previously acquired permit and drops its gate reference.
    /// </summary>
    internal void ReleasePermit()
    {
        try
        {
            _semaphore.Release();
        }
        finally
        {
            ReleaseReference();
        }
    }

    /// <summary>
    /// Marks the gate as disposed and disposes the underlying semaphore once all active references drain.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            ReleaseReference();
        }
    }

    private bool TryAddReference()
    {
        while (true)
        {
            int current = Volatile.Read(ref _activeReferences);
            if (current <= 0 || Volatile.Read(ref _disposed) != 0)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _activeReferences, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    private void ReleaseReference()
    {
        if (Interlocked.Decrement(ref _activeReferences) == 0)
        {
            _semaphore.Dispose();
        }
    }
}

namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>
/// Serializes native smart-Git operations for one <see cref="ForgejoHttpApiClient"/> instance
/// while deferring semaphore and resource disposal until active waiters and transferred permits finish.
/// </summary>
/// <param name="onDrained">Optional callback invoked once when the gate is disposed and all active references drain.</param>
internal sealed class ForgejoNativeOperationGate(Action? onDrained = null) : IDisposable
{
    private const int DisposedFlag = unchecked((int)0x80000000);
    private const int ReferenceCountMask = ~DisposedFlag;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private int _state = 1;

    /// <summary>
    /// Gets whether the underlying semaphore has been disposed after all permits and waiters drained.
    /// </summary>
    internal bool IsUnderlyingSemaphoreDisposed => (Volatile.Read(ref _state) & ~DisposedFlag) == 0;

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
        while (true)
        {
            int current = Volatile.Read(ref _state);
            if ((current & DisposedFlag) != 0)
            {
                return;
            }

            int count = current & ReferenceCountMask;
            int next = DisposedFlag | (count - 1);
            if (Interlocked.CompareExchange(ref _state, next, current) == current)
            {
                if (count == 1)
                {
                    Drain();
                }

                return;
            }
        }
    }

    private bool TryAddReference()
    {
        while (true)
        {
            int current = Volatile.Read(ref _state);
            int count = current & ReferenceCountMask;
            if ((current & DisposedFlag) != 0 || count == 0)
            {
                return false;
            }

            if (count == ReferenceCountMask)
            {
                throw new InvalidOperationException("The native operation gate reference count exceeded its maximum capacity.");
            }

            int next = current + 1;
            if (Interlocked.CompareExchange(ref _state, next, current) == current)
            {
                return true;
            }
        }
    }

    private void ReleaseReference()
    {
        while (true)
        {
            int current = Volatile.Read(ref _state);
            int count = current & ReferenceCountMask;
            if (count == 0)
            {
                return;
            }

            int next = (current & DisposedFlag) | (count - 1);
            if (Interlocked.CompareExchange(ref _state, next, current) == current)
            {
                if (count == 1)
                {
                    Drain();
                }

                return;
            }
        }
    }

    private void Drain()
    {
        try
        {
            onDrained?.Invoke();
        }
        finally
        {
            _semaphore.Dispose();
        }
    }
}

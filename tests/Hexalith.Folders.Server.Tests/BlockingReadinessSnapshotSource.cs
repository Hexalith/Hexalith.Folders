using Hexalith.Folders.Readiness;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Holds observations in flight until the test cancels or releases the callers.</summary>
internal sealed class BlockingReadinessSnapshotSource(ReadinessSnapshotState snapshot) : IReadinessSnapshotSource
{
    private readonly TaskCompletionSource _full = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _replacement = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _calls;

    /// <summary>Gets the point where all eight permitted probes have reached the source.</summary>
    internal Task Full => _full.Task;

    /// <summary>Gets the first admission after the ninth caller was refused.</summary>
    internal Task Replacement => _replacement.Task;

    /// <summary>Gets the number of admitted probes.</summary>
    internal int Calls => Volatile.Read(ref _calls);

    /// <summary>Lets outstanding probes finish without further cancellation.</summary>
    internal void Release() => _released.TrySetResult();

    /// <inheritdoc />
    public async Task<ReadinessSnapshotState> CaptureAsync(CancellationToken cancellationToken)
    {
        int calls = Interlocked.Increment(ref _calls);
        if (calls == 8)
        {
            _full.TrySetResult();
        }
        else if (calls == 9)
        {
            _replacement.TrySetResult();
        }

        await _released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return snapshot;
    }
}

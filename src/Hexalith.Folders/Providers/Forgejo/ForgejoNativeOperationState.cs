using System.Diagnostics;

namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>
/// Tracks bounded native smart-Git execution without exposing native diagnostics.
/// </summary>
internal sealed class ForgejoNativeOperationState(
    string repositoryPath,
    CancellationToken cancellationToken,
    TimeSpan deadline,
    long maximumTransferBytes,
    long maximumDiskBytes)
{
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private Tuple<ForgejoApiFailureCondition, TimeSpan?>? _failure;
    private long _maximumObservedTransferBytes;

    public ForgejoApiFailureCondition FailureCondition => Volatile.Read(ref _failure)?.Item1 ?? ForgejoApiFailureCondition.None;

    /// <summary>Gets the bounded rate limit delay recorded with the first native failure.</summary>
    internal TimeSpan? RetryAfter => Volatile.Read(ref _failure)?.Item2;

    /// <summary>Gets the absolute transfer ceiling for the managed Git stream.</summary>
    internal long MaximumTransferBytes => maximumTransferBytes;

    /// <summary>Gets the original native operation cancellation signal.</summary>
    internal CancellationToken CancellationToken => cancellationToken;

    /// <summary>Checks sticky failure, cancellation, and the deadline without inspecting repository disk use.</summary>
    internal bool CheckExecution(ForgejoApiFailureCondition callerCancellation = ForgejoApiFailureCondition.ObservationCancelled)
    {
        if (FailureCondition != ForgejoApiFailureCondition.None)
        {
            return false;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Fail(callerCancellation);
        }

        if (_elapsed.Elapsed >= deadline)
        {
            return Fail(ForgejoApiFailureCondition.OperationTimedOut);
        }

        return true;
    }

    public bool Check(long receivedBytes, ForgejoApiFailureCondition callerCancellation = ForgejoApiFailureCondition.ObservationCancelled)
    {
        if (!CheckExecution(callerCancellation))
        {
            return false;
        }

        _maximumObservedTransferBytes = Math.Max(_maximumObservedTransferBytes, receivedBytes);
        if (_maximumObservedTransferBytes > maximumTransferBytes)
        {
            return Fail(ForgejoApiFailureCondition.TransferLimitExceeded);
        }

        try
        {
            long size = 0;
            foreach (string file in Directory.EnumerateFiles(repositoryPath, "*", SearchOption.AllDirectories))
            {
                size += new FileInfo(file).Length;
                if (size > maximumDiskBytes)
                {
                    return Fail(ForgejoApiFailureCondition.TemporaryDiskLimitExceeded);
                }
            }
        }
        catch (IOException)
        {
            return Fail(ForgejoApiFailureCondition.ServerUnavailable);
        }
        catch (UnauthorizedAccessException)
        {
            return Fail(ForgejoApiFailureCondition.ServerUnavailable);
        }

        return true;
    }

    /// <summary>Records the first metadata-only failure across native callbacks.</summary>
    internal bool Fail(ForgejoApiFailureCondition condition, TimeSpan? retryAfter = null)
    {
        _ = Interlocked.CompareExchange(ref _failure, Tuple.Create(condition, retryAfter), null);
        return false;
    }
}

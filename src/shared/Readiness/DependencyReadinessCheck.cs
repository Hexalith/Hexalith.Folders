using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Hexalith.Folders.Readiness;

/// <summary>Reduces SDK store and catalog checks to bounded outcomes before the host logs their results.</summary>
/// <param name="check">The original SDK check, with its configured registration timeout.</param>
internal sealed class DependencyReadinessCheck(IHealthCheck check) : IHealthCheck
{
    /// <summary>Identifies an expired SDK deadline without exposing response data or exceptions.</summary>
    internal const string TimedOut = "dependency_timeout";

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            HealthCheckResult result = await check.CheckHealthAsync(context, cancellationToken).ConfigureAwait(false);
            // The SDK store check translates cancellation to Unhealthy. The catalog check
            // throws instead. Neither case should lose the reason or log a transport exception.
            if (cancellationToken.IsCancellationRequested)
            {
                return HealthCheckResult.Unhealthy(TimedOut);
            }

            return result.Status == HealthStatus.Healthy ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (Exception exception) when (exception is OperationCanceledException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy(TimedOut);
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}

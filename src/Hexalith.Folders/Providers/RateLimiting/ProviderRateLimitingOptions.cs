namespace Hexalith.Folders.Providers.RateLimiting;

/// <summary>Controls the shared outbound budget for the Folders host.</summary>
internal sealed class ProviderRateLimitingOptions
{
    /// <summary>Gets or sets the per-tenant burst and refill per minute.</summary>
    public int TenantLimit { get; set; } = 30;

    /// <summary>Gets or sets the host burst, refill per minute and concurrency bound.</summary>
    public int GlobalLimit { get; set; } = 60;

    /// <summary>Gets or sets the retry ceiling for bodyless reads.</summary>
    public int MaximumRetries { get; set; } = 3;

    /// <summary>Gets or sets the maximum cumulative inline wait for one read.</summary>
    public TimeSpan MaximumWait { get; set; } = TimeSpan.FromSeconds(10);
}

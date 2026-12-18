namespace Hexalith.Folders.Ingress;

/// <summary>Startup-bound request limits shared by the four HTTP hosts.</summary>
internal sealed class FoldersServerIngressOptions
{
    /// <summary>Maximum accepted requests from one verified identity per window.</summary>
    public int PermitLimit { get; set; } = 1_000;

    /// <summary>Duration of the sliding quota window.</summary>
    public int WindowSeconds { get; set; } = 60;

    /// <summary>Maximum active ordinary requests across all identities. No waiting queue is used.</summary>
    public int ConcurrencyLimit { get; set; } = 100;

    /// <summary>Maximum simultaneous SignalR transport requests, independent of ordinary HTTP work.</summary>
    public int InteractiveConcurrencyLimit { get; set; } = 100;

    /// <summary>Cooperative request deadline.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Deadline for receiving complete headers.</summary>
    public int RequestHeadersTimeoutSeconds { get; set; } = 10;

    /// <summary>Default body budget before route-specific overrides.</summary>
    public int MaxRequestBodySize { get; set; } = 65_536;
}

using System.Diagnostics.Metrics;

namespace Hexalith.Folders.Providers.Shared;

/// <summary>Keeps destination-bearing built-in HTTP measurements outside the production exporter.</summary>
internal sealed class ProviderDestinationMeterFactory : IMeterFactory
{
    private readonly Meter _meter = new("Hexalith.Folders.ProviderEgress.Unexported");

    /// <inheritdoc />
    public Meter Create(MeterOptions options) => _meter;

    /// <inheritdoc />
    public void Dispose() => _meter.Dispose();
}

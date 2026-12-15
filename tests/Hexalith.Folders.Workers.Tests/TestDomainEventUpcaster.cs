using System.Text.Json.Nodes;

using Hexalith.EventStore.Client.Events;

namespace Hexalith.Folders.Workers.Tests;

/// <summary>Minimal test upcaster for verifying processor evolution registry scoping.</summary>
internal sealed class TestDomainEventUpcaster(string eventTypeName, int fromVersion, string? targetEventTypeName = null)
    : IEventPayloadUpcaster
{
    /// <inheritdoc/>
    public string EventTypeName { get; } = eventTypeName;

    /// <inheritdoc/>
    public int FromVersion { get; } = fromVersion;

    /// <inheritdoc/>
    public string? TargetEventTypeName { get; } = targetEventTypeName;

    /// <inheritdoc/>
    public JsonObject Upcast(JsonObject payload) => payload;
}

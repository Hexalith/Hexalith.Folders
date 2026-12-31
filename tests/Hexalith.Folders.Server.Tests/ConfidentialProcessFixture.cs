using System.Text;

using Hexalith.Folders.Testing;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Collects accepted event payloads in memory for confidential-field leakage assertions.</summary>
internal sealed class ConfidentialProcessFixture
{
    private Func<HttpClient>? _clientFactory;

    /// <summary>Creates a callback for the fixture's authenticated principal and transport causation.</summary>
    /// <param name="isolateCallback">Suppress the caller context for isolated event-write tests.</param>
    public ConfidentialProcessFixture(bool isolateCallback = true)
    {
        Gateway = new(
            () => _clientFactory?.Invoke() ?? throw new InvalidOperationException("Test client not attached."),
            () => "user-a",
            FolderCanonicalErrorMapper.ForDomain,
            useMessageIdAsCausation: true,
            isolateCallback: isolateCallback,
            observeAcceptedEvent: item => DecodedEventPayloads.Add(Encoding.UTF8.GetString(item.Payload)));
    }

    /// <summary>Gets the canonical gateway registered on this host.</summary>
    public InProcessRejectionPropagatingGatewayClient Gateway { get; }

    /// <summary>Gets accepted payloads for in-memory checks only.</summary>
    public List<string> DecodedEventPayloads { get; } = [];

    /// <summary>Attaches the host after startup.</summary>
    /// <param name="clientFactory">Creates a callback client for this host.</param>
    public void Attach(Func<HttpClient> clientFactory) => _clientFactory = clientFactory;
}

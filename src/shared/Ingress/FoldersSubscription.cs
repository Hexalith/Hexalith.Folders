namespace Hexalith.Folders.Ingress;

/// <summary>Identifies the sidecar's server-configured subscription, never a request-supplied topic.</summary>
/// <param name="Name">The subscription selected at endpoint registration.</param>
internal sealed record FoldersSubscription(string Name);

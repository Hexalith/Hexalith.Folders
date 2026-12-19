using Hexalith.Folders.CredentialFiles;

namespace Hexalith.Folders.CredentialFileConfiguration;

/// <summary>Identifies one rejection delivery, with value equality for suppressing duplicate observations.</summary>
/// <param name="Reason">The metadata-only failure category.</param>
/// <param name="Digest">A private digest for distinguishing rejected payloads, when available.</param>
internal sealed record CredentialRejection(CredentialFileFailureReason Reason, string? Digest)
{
    /// <inheritdoc />
    public override string ToString() => Reason.ToString();
}

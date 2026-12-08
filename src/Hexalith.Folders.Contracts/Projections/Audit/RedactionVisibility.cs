using System.Runtime.Serialization;

namespace Hexalith.Folders.Contracts.Projections.Audit;

/// <summary>
/// Wire visibility classification for metadata-only, policy-redacted, and PD8 withheld audit fields.
/// </summary>
public enum RedactionVisibility
{
    /// <summary>
    /// Metadata-only value disclosed to authorized callers.
    /// </summary>
    [EnumMember(Value = "metadata_only")]
    MetadataOnly,

    /// <summary>
    /// An existing durable value is hidden by tenant or audience policy.
    /// </summary>
    [EnumMember(Value = "redacted")]
    Redacted,

    /// <summary>
    /// A confidential operational value has no durable cleartext; only its canonical correlation token exists.
    /// </summary>
    [EnumMember(Value = "withheld")]
    Withheld,
}

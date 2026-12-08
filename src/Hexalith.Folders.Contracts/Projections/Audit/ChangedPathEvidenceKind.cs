using System.Runtime.Serialization;

namespace Hexalith.Folders.Contracts.Projections.Audit;

/// <summary>
/// Wire kind describing how changed-path evidence is represented in audit and diagnostic projections.
/// </summary>
public enum ChangedPathEvidenceKind
{
    /// <summary>
    /// A non-confidential metadata digest.
    /// </summary>
    [EnumMember(Value = "digest")]
    Digest,

    /// <summary>
    /// An opaque non-confidential reference.
    /// </summary>
    [EnumMember(Value = "reference")]
    Reference,

    /// <summary>
    /// Evidence hidden by tenant or audience redaction policy.
    /// </summary>
    [EnumMember(Value = "redacted")]
    Redacted,

    /// <summary>
    /// Evidence is currently unavailable from the read model.
    /// </summary>
    [EnumMember(Value = "unavailable")]
    Unavailable,

    /// <summary>
    /// Confidential path evidence withheld behind its immutable canonical <c>pd8_v1_</c> correlation token.
    /// </summary>
    [EnumMember(Value = "withheld")]
    Withheld,
}

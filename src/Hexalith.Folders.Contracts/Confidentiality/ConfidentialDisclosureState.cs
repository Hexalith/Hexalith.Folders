namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Describes how a confidential or sensitive operational field is disclosed on surfaces.
/// </summary>
public enum ConfidentialDisclosureState
{
    /// <summary>
    /// A confidential value exists and is withheld behind its immutable canonical correlation token.
    /// </summary>
    Withheld = 0,

    /// <summary>
    /// A value was redacted by diagnostic or authorization policy rather than tokenized as confidential.
    /// </summary>
    Redacted = 1,

    /// <summary>
    /// A value could not be resolved because an upstream dependency or state source is unavailable.
    /// </summary>
    Unavailable = 2,

    /// <summary>
    /// No value exists for the field; structurally distinct from <see cref="Withheld"/> and <see cref="Redacted"/>.
    /// </summary>
    Absent = 3,
}

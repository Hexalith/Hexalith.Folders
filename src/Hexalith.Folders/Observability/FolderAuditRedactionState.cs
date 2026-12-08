namespace Hexalith.Folders.Observability;

/// <summary>
/// Redaction and confidentiality visibility state carried on audit observations.
/// </summary>
public enum FolderAuditRedactionState
{
    /// <summary>
    /// Standard metadata-only observation with no policy redaction or confidential withholding.
    /// </summary>
    MetadataOnly = 0,

    /// <summary>
    /// Observation redacted by tenant or diagnostic policy.
    /// </summary>
    Redacted = 1,

    /// <summary>
    /// Confidential operational observation whose sensitive values are withheld behind canonical <c>pd8_v1_</c> tokens.
    /// </summary>
    Withheld = 2,
}

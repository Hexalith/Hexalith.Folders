namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Represents a single normalized Windows DACL access control entry for credential-file evaluation.
/// </summary>
/// <param name="IdentitySid">The canonical security identifier (SID) string the rule applies to.</param>
/// <param name="IsDeny">Whether this rule is a Deny ACE rather than an Allow ACE.</param>
/// <param name="AllowsRead">Whether an Allow rule grants read access.</param>
/// <param name="AllowsWrite">Whether an Allow rule grants write access.</param>
/// <param name="DeniesReadOrWrite">Whether a Deny rule denies read or write access.</param>
/// <param name="IsInherited">Whether the rule was inherited from a parent container.</param>
internal sealed record WindowsAclRule(
    string IdentitySid,
    bool IsDeny,
    bool AllowsRead,
    bool AllowsWrite,
    bool DeniesReadOrWrite,
    bool IsInherited);

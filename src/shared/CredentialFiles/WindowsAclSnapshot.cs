using System.Collections.Generic;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Represents a handle- or path-inspected Windows file and ACL security snapshot.
/// </summary>
/// <param name="Exists">Whether the target entry exists.</param>
/// <param name="IsRegularFile">Whether the target is a regular file (not a directory or device).</param>
/// <param name="IsReparsePoint">Whether the target or any ancestor is a symlink/reparse point (including dangling).</param>
/// <param name="OwnerSid">The file owner's SID, if available.</param>
/// <param name="CurrentUserSid">The current process user's SID.</param>
/// <param name="AreAccessRulesProtected">Whether DACL inheritance is disabled (protected).</param>
/// <param name="Rules">The normalized DACL rules on the file.</param>
internal sealed record WindowsAclSnapshot(
    bool Exists,
    bool IsRegularFile,
    bool IsReparsePoint,
    string? OwnerSid,
    string CurrentUserSid,
    bool AreAccessRulesProtected,
    IReadOnlyList<WindowsAclRule> Rules);

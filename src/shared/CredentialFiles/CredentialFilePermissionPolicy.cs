namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Governs how credential-file reads handle unsafe permissions on an existing owner-owned regular file.
/// </summary>
internal enum CredentialFilePermissionPolicy
{
    /// <summary>
    /// Default fail-closed policy: reject any file that does not already satisfy owner-only permissions.
    /// </summary>
    FailClosed = 0,

    /// <summary>
    /// Explicit opt-in policy: repair unsafe group/world/inherited permissions on an already-verified
    /// owner-owned regular file with owner read/write access, then re-verify before reading.
    /// </summary>
    RepairUnsafePermissions = 1,
}

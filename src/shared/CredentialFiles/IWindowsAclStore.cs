using System.IO;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>
/// Injectable seam for handle-verified Windows ACL inspection, DACL-only repair, and owner-only atomic writes.
/// </summary>
internal interface IWindowsAclStore
{
    /// <summary>
    /// Checks whether the target path or any ancestor directory is a reparse point (including dangling symlinks)
    /// without calling <c>GetAccessControl</c>.
    /// </summary>
    /// <param name="fullPath">The full target path.</param>
    /// <returns><see langword="true"/> if any path component is a reparse point; otherwise <see langword="false"/>.</returns>
    bool HasReparsePointInPath(string fullPath);

    /// <summary>
    /// Inspects file existence, regular-file status, reparse-point status, and ACL metadata for a path.
    /// </summary>
    /// <param name="fullPath">The full target path.</param>
    /// <returns>The security snapshot.</returns>
    WindowsAclSnapshot GetSnapshot(string fullPath);

    /// <summary>
    /// Inspects handle-verified ACL metadata directly from an open <see cref="FileStream"/>.
    /// </summary>
    /// <param name="openStream">The open credential-file stream.</param>
    /// <param name="fullPath">The full target path.</param>
    /// <returns>The handle-verified security snapshot.</returns>
    WindowsAclSnapshot GetSnapshot(FileStream openStream, string fullPath);

    /// <summary>
    /// Opens an existing credential file for reading without following reparse points.
    /// </summary>
    /// <param name="fullPath">The full target path.</param>
    /// <param name="requestWriteDac">
    /// Whether to request <c>WRITE_DAC</c> access on the handle so explicit DACL-only repair can update permissions.
    /// </param>
    /// <returns>An open read-only <see cref="FileStream"/>.</returns>
    FileStream OpenReadNoFollow(string fullPath, bool requestWriteDac);

    /// <summary>
    /// Applies a protected owner-only DACL directly to an open handle without modifying file ownership (<c>SetOwner</c>).
    /// </summary>
    /// <param name="openStream">The open credential-file stream.</param>
    /// <param name="ownerSid">The already-verified owner SID.</param>
    void ApplyOwnerOnlyDacl(FileStream openStream, string ownerSid);

    /// <summary>
    /// Ensures any missing private parent directories are created with a protected owner-only ACL.
    /// </summary>
    /// <param name="directoryPath">The parent directory path.</param>
    void EnsureOwnerOnlyDirectory(string directoryPath);

    /// <summary>
    /// Creates a new temporary sibling file with a protected owner-only ACL before any secret byte is written.
    /// </summary>
    /// <param name="tempPath">The sibling temporary file path.</param>
    /// <returns>An open write-only <see cref="FileStream"/>.</returns>
    FileStream CreateOwnerOnlyTempFile(string tempPath);

    /// <summary>
    /// Atomically replaces the target file with the verified temporary file.
    /// </summary>
    /// <param name="tempPath">The verified temporary file path.</param>
    /// <param name="targetPath">The destination credential-file path.</param>
    void ReplaceAtomic(string tempPath, string targetPath);

    /// <summary>
    /// Deletes a temporary sibling file on error without throwing.
    /// </summary>
    /// <param name="tempPath">The temporary file path.</param>
    void DeleteTempQuietly(string tempPath);
}

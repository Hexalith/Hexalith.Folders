using System.IO;

using Microsoft.Win32.SafeHandles;

namespace Hexalith.Folders.CredentialFiles;

/// <summary>Windows operations relative to a verified directory handle.</summary>
internal interface IWindowsAclStore
{
    /// <summary>Traverses directory components without following reparse points.</summary>
    SafeFileHandle OpenParent(string directory, bool createMissing);

    /// <summary>Reads security information from the open file only.</summary>
    WindowsAclSnapshot GetSnapshot(FileStream openStream);

    /// <summary>Opens a single child, requesting effective write and DACL rights for repair.</summary>
    FileStream OpenReadNoFollow(SafeFileHandle parent, string name, bool requestWriteDac);

    /// <summary>Protects the DACL without changing the owner.</summary>
    void ApplyOwnerOnlyDacl(FileStream openStream, string ownerSid);

    /// <summary>Creates a protected sibling with exclusive access.</summary>
    FileStream CreateOwnerOnlyTempFile(SafeFileHandle parent, string name);

    /// <summary>Renames the open temporary file relative to the same parent.</summary>
    void ReplaceAtomic(FileStream temp, SafeFileHandle parent, string name);

    /// <summary>Marks an unpublished file for deletion by handle.</summary>
    void DeleteTemporary(FileStream temp);
}

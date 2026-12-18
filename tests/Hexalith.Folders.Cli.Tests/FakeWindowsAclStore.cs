using Hexalith.Folders.CredentialFiles;

using Microsoft.Win32.SafeHandles;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>Credential I/O test double for native ACL decisions.</summary>
internal sealed class FakeWindowsAclStore : IWindowsAclStore
{
    private readonly string _backingFile;
    private WindowsAclSnapshot _snapshot;

    /// <summary>Creates a simulated ACL view of a backing file.</summary>
    public FakeWindowsAclStore(string backingFile, WindowsAclSnapshot snapshot)
    {
        _backingFile = backingFile;
        _snapshot = snapshot;
    }

    /// <summary>Gets or sets the simulated reparse state.</summary>
    public bool HasReparsePoint { get; set; }

    /// <summary>Gets or sets whether to fail post-repair inspection.</summary>
    public bool ThrowOnPostRepairVerify { get; set; }

    /// <summary>Gets or sets whether publication fails.</summary>
    public bool ThrowOnReplace { get; set; }

    /// <summary>Gets the number of attempted repairs.</summary>
    public int DaclRepairCalls { get; private set; }

    /// <summary>Gets the number of file opens.</summary>
    public int OpenCalls { get; private set; }

    /// <summary>Gets whether the last open requested permission to repair.</summary>
    public bool LastRequestWriteDac { get; private set; }

    /// <summary>Gets the staging entries selected for cleanup.</summary>
    public List<string> DeletedTempPaths { get; } = [];

    /// <inheritdoc />
    public SafeFileHandle OpenParent(string directory, bool createMissing)
        => HasReparsePoint
            ? throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint)
            : new SafeFileHandle();

    /// <inheritdoc />
    public WindowsAclSnapshot GetSnapshot(FileStream openStream)
    {
        if (DaclRepairCalls > 0 && ThrowOnPostRepairVerify)
        {
            throw new IOException("Simulated post-repair ACL read error");
        }

        return _snapshot;
    }

    /// <inheritdoc />
    public FileStream OpenReadNoFollow(SafeFileHandle parent, string name, bool requestWriteDac)
    {
        OpenCalls++;
        LastRequestWriteDac = requestWriteDac;
        return new FileStream(_backingFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }

    /// <inheritdoc />
    public void ApplyOwnerOnlyDacl(FileStream openStream, string ownerSid)
    {
        DaclRepairCalls++;
        _snapshot = new WindowsAclSnapshot(
            Exists: true,
            IsRegularFile: true,
            IsReparsePoint: false,
            OwnerSid: ownerSid,
            CurrentUserSid: _snapshot.CurrentUserSid,
            AreAccessRulesProtected: true,
            Rules:
            [
                new WindowsAclRule(ownerSid, IsDeny: false, AllowsRead: true, AllowsWrite: true, DeniesReadOrWrite: false, IsInherited: false),
            ]);
    }

    /// <inheritdoc />
    public FileStream CreateOwnerOnlyTempFile(SafeFileHandle parent, string name)
        => new(Path.Combine(Path.GetDirectoryName(_backingFile)!, name), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose);

    /// <inheritdoc />
    public void ReplaceAtomic(FileStream temp, SafeFileHandle parent, string name)
    {
        if (ThrowOnReplace)
        {
            throw new IOException("Simulated atomic replace fault");
        }

        throw new NotSupportedException();
    }

    /// <inheritdoc />
    public void DeleteTemporary(FileStream temp) => DeletedTempPaths.Add(temp.Name);
}

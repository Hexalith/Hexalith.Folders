using Hexalith.Folders.CredentialFiles;

using Microsoft.Win32.SafeHandles;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>Credential I/O test double for native ACL decisions.</summary>
internal sealed class FakeWindowsAclStore : IWindowsAclStore
{
    private readonly string _backingFile;
    private WindowsAclSnapshot _snapshot;
    private SafeFileHandle? _parent;
    private FileStream? _temporary;
    private FileStream? _lastOpen;

    /// <summary>Gets or sets the target ACL observed on the pre-publication check.</summary>
    internal WindowsAclSnapshot? ReplacementSnapshot { get; init; }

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

    /// <summary>Gets or sets the exception raised by directory traversal.</summary>
    public Exception? ParentError { get; set; }

    /// <summary>Gets or sets the exception raised by a child open.</summary>
    public Exception? ChildError { get; set; }

    /// <summary>Gets or sets the staging file's alternate ACL.</summary>
    public WindowsAclSnapshot? TemporarySnapshot { get; set; }

    /// <summary>Gets or sets the directory inspection to reject.</summary>
    public int RejectDirectoryAt { get; set; }

    /// <summary>Gets or sets whether to signal a cleanup failure after deletion.</summary>
    public bool ThrowOnDelete { get; set; }

    /// <summary>Gets the staging directory check count.</summary>
    public int DirectoryChecks { get; private set; }

    /// <summary>Gets whether directory creation was allowed.</summary>
    public bool? CreateMissing { get; private set; }

    /// <summary>Gets whether the open temporary file was successfully published.</summary>
    public bool Replaced { get; private set; }

    /// <summary>Checks the bytes selected for publication once the platform closes the staging handle.</summary>
    public bool PublishedContentMatches(string expected)
        => Replaced && _temporary is { CanWrite: false }
            && File.Exists(_temporary.Name)
            && string.Equals(File.ReadAllText(_temporary.Name), expected, StringComparison.Ordinal);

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
    {
        CreateMissing = createMissing;
        if (ParentError is not null)
        {
            throw ParentError;
        }

        if (HasReparsePoint)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.SymlinkOrReparsePoint);
        }

        return _parent = new SafeFileHandle();
    }

    /// <inheritdoc />
    public void VerifyStagingDirectory(SafeFileHandle parent)
    {
        if (parent != _parent || parent.IsClosed || ++DirectoryChecks == RejectDirectoryAt)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.UnsafeAcl);
        }
    }

    /// <inheritdoc />
    public WindowsAclSnapshot GetSnapshot(FileStream openStream)
    {
        if (DaclRepairCalls > 0 && ThrowOnPostRepairVerify)
        {
            throw new IOException("Simulated post-repair ACL read error");
        }

        return openStream == _temporary && TemporarySnapshot is not null ? TemporarySnapshot : _snapshot;
    }

    /// <inheritdoc />
    public FileStream OpenReadNoFollow(SafeFileHandle parent, string name, bool requestWriteDac)
    {
        OpenCalls++;
        LastRequestWriteDac = requestWriteDac;
        if (ChildError is not null)
        {
            throw ChildError;
        }

        if (OpenCalls == 2 && ReplacementSnapshot is not null)
        {
            _snapshot = ReplacementSnapshot;
        }

        return _lastOpen = new FileStream(_backingFile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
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
    {
        if (_lastOpen?.CanRead == true)
        {
            throw new IOException("Previous destination still held.");
        }

        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.Delete };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = CredentialFileConstants.RequiredFileMode;
        }

        return _temporary = new FileStream(Path.Combine(Path.GetDirectoryName(_backingFile)!, name), options);
    }

    /// <inheritdoc />
    public void ReplaceAtomic(FileStream temp, SafeFileHandle parent, string name, FileStream? destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ThrowOnReplace || destination != _lastOpen || destination is { CanRead: false } || temp != _temporary || !temp.CanWrite || parent != _parent || parent.IsClosed
            || !string.Equals(name, Path.GetFileName(_backingFile), StringComparison.Ordinal))
        {
            throw new IOException("Simulated atomic replace fault");
        }

        // Model the handle-based rename without invoking a pathname-based replacement
        // that cannot replace an open destination on Windows. The sandbox owns the entry.
        Replaced = true;
    }

    /// <inheritdoc />
    public void DeleteTemporary(FileStream temp)
    {
        DeletedTempPaths.Add(temp.Name);
        File.Delete(temp.Name);
        if (ThrowOnDelete)
        {
            throw new IOException("Simulated cleanup fault");
        }
    }
}

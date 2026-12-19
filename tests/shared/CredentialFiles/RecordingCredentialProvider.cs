using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace Hexalith.Folders.Tests.Shared.Credentials;

/// <summary>Exposes a controlled physical path and controlled one-shot change registrations.</summary>
internal sealed class RecordingCredentialProvider(string expected, string path, params CancellationToken[] changes)
    : IFileProvider, IFileInfo, IDisposable
{
    private int _calls;

    /// <summary>Gets or sets the action run before returning a one-shot token.</summary>
    internal Action<int>? BeforeRegistration { get; init; }

    /// <summary>Gets or sets the change token used for disposal tests.</summary>
    internal IChangeToken? Registration { get; init; }

    /// <summary>Gets whether this provider was disposed by its owner.</summary>
    internal bool Disposed { get; private set; }

    /// <inheritdoc />
    public void Dispose() => Disposed = true;

    /// <summary>Gets the number of attempted subscriptions.</summary>
    internal int Calls => Volatile.Read(ref _calls);

    /// <inheritdoc />
    public IChangeToken Watch(string filter)
    {
        int index = Interlocked.Increment(ref _calls) - 1;
        BeforeRegistration?.Invoke(index + 1);
        if (Registration is not null)
        {
            return Registration;
        }

        if (index >= changes.Length || !string.Equals(expected, filter, StringComparison.Ordinal))
        {
            throw new IOException(path);
        }

        return new CancellationChangeToken(changes[index]);
    }

    /// <inheritdoc />
    public IFileInfo GetFileInfo(string subpath) => string.Equals(expected, subpath, StringComparison.Ordinal)
        ? this : throw new IOException(path);

    /// <inheritdoc />
    public IDirectoryContents GetDirectoryContents(string subpath) => throw new NotSupportedException();

    /// <inheritdoc />
    public string PhysicalPath => path;

    /// <inheritdoc />
    public string Name => expected;

    /// <inheritdoc />
    public bool Exists => true;

    /// <inheritdoc />
    public long Length => throw new NotSupportedException();

    /// <inheritdoc />
    public DateTimeOffset LastModified => throw new NotSupportedException();

    /// <inheritdoc />
    public bool IsDirectory => false;

    /// <inheritdoc />
    public Stream CreateReadStream() => throw new NotSupportedException();
}

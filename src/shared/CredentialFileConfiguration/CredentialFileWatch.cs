using Microsoft.Extensions.FileProviders;

namespace Hexalith.Folders.CredentialFileConfiguration;

/// <summary>Owns one change subscription and only the physical provider created for an absolute file.</summary>
internal sealed class CredentialFileWatch : IDisposable
{
    private readonly PhysicalFileProvider? _owned;
    private readonly IDisposable? _registration;

    /// <summary>Subscribes before the corresponding verified read.</summary>
    internal CredentialFileWatch(IFileProvider? host, string sourcePath, string fullPath, Action<object?> callback)
    {
        string directory = Path.GetDirectoryName(fullPath)!;
        if (host is null)
        {
            if (!Directory.Exists(directory))
            {
                // The verified read distinguishes absence from permission and I/O errors.
                return;
            }

            _owned = new PhysicalFileProvider(directory);
        }

        try
        {
            IFileProvider provider = host ?? _owned!;
            string filter = host is null ? Path.GetFileName(fullPath) : sourcePath;
            _registration = provider.Watch(filter).RegisterChangeCallback(callback, null);
        }
        catch
        {
            _owned?.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            _registration?.Dispose();
        }
        finally
        {
            _owned?.Dispose();
        }
    }
}

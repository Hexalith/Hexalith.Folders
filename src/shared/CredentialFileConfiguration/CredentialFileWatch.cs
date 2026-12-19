using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;

namespace Hexalith.Folders.CredentialFileConfiguration;

/// <summary>Owns one change subscription. Host providers remain owned by the caller.</summary>
internal sealed class CredentialFileWatch : IDisposable
{
    private readonly IDisposable? _owned;
    private readonly IDisposable? _registration;

    /// <summary>Subscribes after the first verified read. A second read closes the startup race.</summary>
    internal CredentialFileWatch(IFileProvider? host, string sourcePath, string fullPath, Action<bool> changed, bool usePolling)
    {
        try
        {
            if (host is null)
            {
                string directory = Path.GetDirectoryName(fullPath)!;
                sourcePath = Path.GetFileName(fullPath);
                string? polling = Environment.GetEnvironmentVariable("DOTNET_USE_POLLING_FILE_WATCHER");
                if (!usePolling && polling != "1" && !string.Equals(polling, "true", StringComparison.OrdinalIgnoreCase))
                {
                    FileSystemWatcher watcher = new(directory, sourcePath);
                    _owned = watcher;
                    watcher.IncludeSubdirectories = false;
                    watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
                        | NotifyFilters.Security | NotifyFilters.Attributes;
                    watcher.Changed += (_, _) => changed(false);
                    watcher.Created += (_, _) => changed(false);
                    watcher.Deleted += (_, _) => changed(true);
                    watcher.Renamed += (_, _) => changed(false);
                    watcher.Error += (_, _) => changed(true);
                    watcher.EnableRaisingEvents = true;
                    IsArmed = true;
                    return;
                }

                PhysicalFileProvider physical = new(directory, ExclusionFilters.None)
                {
                    UsePollingFileWatcher = true,
                    UseActivePolling = true,
                };
                _owned = physical;
                host = physical;
            }

            _registration = host.Watch(sourcePath).RegisterChangeCallback(_ => changed(true), null);
            IsArmed = true;
        }
        catch (Exception error) when (error is DirectoryNotFoundException
            || (error is FileNotFoundException or (ArgumentException and not ArgumentNullException)
                && !Directory.Exists(Path.GetDirectoryName(fullPath))))
        {
            Dispose();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Gets whether the directory was available at registration.</summary>
    internal bool IsArmed { get; }

    /// <summary>Gets whether the registered watch uses active polling instead of native notifications.</summary>
    internal bool UsesPolling => IsArmed && _owned is PhysicalFileProvider { UseActivePolling: true };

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

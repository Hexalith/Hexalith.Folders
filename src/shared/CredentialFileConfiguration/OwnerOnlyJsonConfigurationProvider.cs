using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

using Hexalith.Folders.CredentialFiles;

using Microsoft.Extensions.Configuration;

namespace Hexalith.Folders.CredentialFileConfiguration;

/// <summary>
/// Handle-verified reloadable JSON <see cref="ConfigurationProvider"/> backed exclusively by
/// <see cref="OwnerOnlyCredentialFile.ReadBytes"/>. Startup load fails closed by throwing
/// <see cref="UnsafeCredentialFileException"/>; subsequent live reloads re-validate the file on
/// its open handle, apply valid atomic <c>0600</c> rotations, and fail closed (retaining the prior
/// valid configuration) when a reloaded file is unsafe or malformed.
/// </summary>
internal sealed class OwnerOnlyJsonConfigurationProvider : ConfigurationProvider, IDisposable
{
    private static readonly JsonDocumentOptions ParserOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly OwnerOnlyJsonConfigurationSource _source;
    private readonly Lock _syncLock = new();
    private FileSystemWatcher? _watcher;
    private Timer? _debounceTimer;
    private string? _watchedFileName;
    private bool _hasLoadedOnce;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="OwnerOnlyJsonConfigurationProvider"/> class.
    /// </summary>
    /// <param name="source">The configuration source.</param>
    public OwnerOnlyJsonConfigurationProvider(OwnerOnlyJsonConfigurationSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
    }

    /// <inheritdoc />
    public override void Load()
    {
        CredentialFileFailureReason? rejectedReason = null;

        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            if (!_hasLoadedOnce)
            {
                Dictionary<string, string?> initialData = ReadAndParseVerifiedJson();
                Data = initialData;
                _hasLoadedOnce = true;

                if (_source.ReloadOnChange)
                {
                    StartWatcherLocked();
                }

                return;
            }

            // Explicit IConfigurationRoot.Reload(): re-verify handle; retain prior valid configuration on rejection.
            (_, rejectedReason) = TryReloadLocked();
        }

        if (rejectedReason.HasValue)
        {
            InvokeReloadRejectedSafely(rejectedReason.Value);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _debounceTimer?.Dispose();
            _debounceTimer = null;

            if (_watcher is not null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Changed -= OnFileSystemChanged;
                _watcher.Created -= OnFileSystemChanged;
                _watcher.Renamed -= OnFileSystemRenamed;
                _watcher.Error -= OnWatcherError;
                _watcher.Dispose();
                _watcher = null;
            }
        }
    }

    private void StartWatcherLocked()
    {
        Timer? timer = null;
        FileSystemWatcher? watcher = null;
        try
        {
            string fullPath = Path.GetFullPath(_source.FilePath);
            string? directory = Path.GetDirectoryName(fullPath);
            string fileName = Path.GetFileName(fullPath);
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName) || !Directory.Exists(directory))
            {
                return;
            }

            _watchedFileName = fileName;
            timer = new Timer(OnDebounceElapsed, state: null, Timeout.Infinite, Timeout.Infinite);

            watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.LastWrite
                    | NotifyFilters.Size
                    | NotifyFilters.FileName
                    | NotifyFilters.Security
                    | NotifyFilters.Attributes,
            };

            watcher.Changed += OnFileSystemChanged;
            watcher.Created += OnFileSystemChanged;
            watcher.Renamed += OnFileSystemRenamed;
            watcher.Error += OnWatcherError;
            watcher.EnableRaisingEvents = true;

            _debounceTimer = timer;
            _watcher = watcher;
        }
        catch (Exception)
        {
            if (watcher is not null)
            {
                try
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.Changed -= OnFileSystemChanged;
                    watcher.Created -= OnFileSystemChanged;
                    watcher.Renamed -= OnFileSystemRenamed;
                    watcher.Error -= OnWatcherError;
                    watcher.Dispose();
                }
                catch (Exception)
                {
                    // Best-effort cleanup of partially initialized watcher.
                }
            }

            timer?.Dispose();
            _watcher = null;
            _debounceTimer = null;
            _watchedFileName = null;
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }
    }

    private void OnFileSystemChanged(object sender, FileSystemEventArgs e)
    {
        if (MatchesWatchedFile(e.Name))
        {
            ScheduleDebouncedReload();
        }
    }

    private void OnFileSystemRenamed(object sender, RenamedEventArgs e)
    {
        if (MatchesWatchedFile(e.Name) || MatchesWatchedFile(e.OldName))
        {
            ScheduleDebouncedReload();
        }
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        // Trigger a re-verification on watcher buffer overflow; unsafe state still fails closed.
        ScheduleDebouncedReload();
    }

    private bool MatchesWatchedFile(string? candidateName)
    {
        string? target = _watchedFileName;
        if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(candidateName))
        {
            return false;
        }

        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(candidateName, target, comparison);
    }

    private void ScheduleDebouncedReload()
    {
        lock (_syncLock)
        {
            if (_disposed || _debounceTimer is null)
            {
                return;
            }

            _ = _debounceTimer.Change(_source.ReloadDelayMilliseconds, Timeout.Infinite);
        }
    }

    private void OnDebounceElapsed(object? state)
    {
        bool reloaded = false;
        CredentialFileFailureReason? rejectedReason = null;

        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            (reloaded, rejectedReason) = TryReloadLocked();
        }

        if (reloaded)
        {
            OnReload();
        }
        else if (rejectedReason.HasValue)
        {
            InvokeReloadRejectedSafely(rejectedReason.Value);
        }
    }

    private (bool Reloaded, CredentialFileFailureReason? RejectedReason) TryReloadLocked()
    {
        try
        {
            Dictionary<string, string?> nextData = ReadAndParseVerifiedJson();
            Data = nextData;
            return (true, null);
        }
        catch (UnsafeCredentialFileException ex)
        {
            // Fail closed: keep the prior valid Data intact and report only the bounded failure reason.
            return (false, ex.Reason);
        }
        catch (Exception)
        {
            return (false, CredentialFileFailureReason.IoFailure);
        }
    }

    private void InvokeReloadRejectedSafely(CredentialFileFailureReason reason)
    {
        try
        {
            _source.OnReloadRejected?.Invoke(reason);
        }
        catch (Exception)
        {
            // Never allow observer errors to destabilize configuration reload handling.
        }
    }

    private Dictionary<string, string?> ReadAndParseVerifiedJson()
    {
        byte[] bytes = OwnerOnlyCredentialFile.ReadBytes(
            _source.FilePath,
            _source.Policy,
            _source.MaxBytes,
            platform: _source.Platform);

        try
        {
            ReadOnlyMemory<byte> payload = StripUtf8Bom(bytes);
            using JsonDocument document = JsonDocument.Parse(payload, ParserOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
            }

            Dictionary<string, string?> data = new(StringComparer.OrdinalIgnoreCase);
            VisitObject(document.RootElement, prefix: null, data);
            return data;
        }
        catch (UnsafeCredentialFileException)
        {
            throw;
        }
        catch (JsonException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }
        catch (FormatException)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.IoFailure);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static ReadOnlyMemory<byte> StripUtf8Bom(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return bytes.AsMemory(3);
        }

        return bytes.AsMemory();
    }

    private static void VisitObject(
        JsonElement element,
        string? prefix,
        Dictionary<string, string?> data)
    {
        bool isEmpty = true;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            isEmpty = false;
            string key = prefix is null
                ? property.Name
                : ConfigurationPath.Combine(prefix, property.Name);
            VisitValue(property.Value, key, data);
        }

        if (isEmpty && prefix is not null)
        {
            AddKey(data, prefix, null);
        }
    }

    private static void VisitArray(
        JsonElement element,
        string prefix,
        Dictionary<string, string?> data)
    {
        int index = 0;
        foreach (JsonElement item in element.EnumerateArray())
        {
            string key = ConfigurationPath.Combine(prefix, index.ToString(CultureInfo.InvariantCulture));
            VisitValue(item, key, data);
            index++;
        }

        if (index == 0)
        {
            AddKey(data, prefix, null);
        }
    }

    private static void VisitValue(
        JsonElement value,
        string key,
        Dictionary<string, string?> data)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                VisitObject(value, key, data);
                break;

            case JsonValueKind.Array:
                VisitArray(value, key, data);
                break;

            case JsonValueKind.String:
                AddKey(data, key, value.GetString());
                break;

            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                AddKey(data, key, value.GetRawText());
                break;

            case JsonValueKind.Null:
                AddKey(data, key, null);
                break;

            default:
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }
    }

    private static void AddKey(Dictionary<string, string?> data, string key, string? value)
    {
        if (!data.TryAdd(key, value))
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
        }
    }
}

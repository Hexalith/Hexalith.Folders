using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

using Hexalith.Folders.CredentialFiles;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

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
    private readonly string _fullPath;
    private readonly IFileProvider? _hostProvider;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly IDisposable? _ownedProvider;
    private CredentialFileWatch? _watch;
    private IDisposable? _validationState;
    private byte[]? _acceptedDigest;
    private Timer? _recoveryTimer;
    private Timer? _debounceTimer;
    private CredentialFileFailureReason? _lastRejection;
    private bool _hasLoadedOnce;
    private int _stopped;
    private int _rearm;

    /// <summary>Creates a provider bound to a single resolved path and optional host notification service.</summary>
    internal OwnerOnlyJsonConfigurationProvider(OwnerOnlyJsonConfigurationSource source, string fullPath,
        IFileProvider? hostProvider, bool ownsProvider = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _fullPath = fullPath;
        _hostProvider = hostProvider;
        _ownedProvider = ownsProvider ? hostProvider as IDisposable : null;
    }

    /// <inheritdoc />
    public override void Load()
    {
        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_stopped != 0, this);
            if (_hasLoadedOnce)
            {
                TryReloadLocked(notify: false);
                return;
            }

            try
            {
                ReadAndPublishLocked();
                if (_source.ReloadOnChange)
                {
                    _debounceTimer = new Timer(OnDebounceElapsed);
                    TryArmWatcherLocked();

                    _recoveryTimer = new Timer(OnDebounceElapsed, true, _source.RecoveryInterval, _source.RecoveryInterval);
                    TryReloadLocked(notify: false);
                }

                _hasLoadedOnce = true;
            }
            catch (Exception error)
            {
                Dispose();
                throw new UnsafeCredentialFileException(error is UnsafeCredentialFileException rejected
                    ? rejected.Reason : CredentialFileFailureReason.IoFailure);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        try
        {
            _shutdown.Cancel();
        }
        catch (AggregateException)
        {
            // Cancellation callbacks cannot replace the original diagnostic.
        }

        lock (_syncLock)
        {
            try
            {
                _debounceTimer?.Dispose();
                _recoveryTimer?.Dispose();
                _shutdown.Dispose();
                _validationState?.Dispose();
            }
            finally
            {
                _validationState = null;
                DisposeBounded(_watch);
                DisposeBounded(_ownedProvider);
            }
        }
    }

    private static void DisposeBounded(IDisposable? resource)
    {
        if (resource is null)
        {
            return;
        }

        try
        {
            OwnerOnlyCredentialFile.WithIoDeadline(_ =>
            {
                resource.Dispose();
                return true;
            });
        }
        catch (UnsafeCredentialFileException)
        {
            // Shutdown must not mask a load failure or expose provider diagnostics.
        }
    }

    private bool TryArmWatcherLocked()
    {
        Interlocked.Exchange(ref _rearm, 0);
        CredentialFileWatch? previous = _watch;
        try
        {
            // Keep the old registration owned until the bounded operation hands back its replacement.
            _watch = OwnerOnlyCredentialFile.WithIoDeadline(token =>
            {
                token.ThrowIfCancellationRequested();
                return new CredentialFileWatch(_hostProvider, _source.FilePath, _fullPath, ScheduleReload);
            }, cancellationToken: _shutdown.Token);
        }
        catch (UnsafeCredentialFileException)
        {
            // Retry on a subsequent signal or recovery tick, never in a tight debounce loop.
            Interlocked.Exchange(ref _rearm, 1);
            return false;
        }

        DisposeBounded(previous);
        return _watch.IsArmed;
    }

    private void ScheduleReload(bool rearm)
    {
        if (rearm)
        {
            Interlocked.Exchange(ref _rearm, 1);
        }

        try
        {
            _debounceTimer?.Change(_source.ReloadDelayMilliseconds, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // A notification raced shutdown.
        }
    }

    private void OnDebounceElapsed(object? state)
    {
        if (!_syncLock.TryEnter())
        {
            if (state is not true && Volatile.Read(ref _stopped) == 0)
            {
                ScheduleReload(false);
            }

            return;
        }

        try
        {
            if (_stopped == 0)
            {
                TryReloadLocked(notify: true, recovery: state is true);
            }
        }
        finally
        {
            _syncLock.Exit();
        }
    }

    private void TryReloadLocked(bool notify, bool recovery = false)
    {
        bool changed;
        try
        {
            changed = ReadAndPublishLocked();
            _lastRejection = null;
        }
        catch (Exception error)
        {
            CredentialFileFailureReason reason = error is UnsafeCredentialFileException rejection
                ? rejection.Reason : CredentialFileFailureReason.IoFailure;
            if (_watch is not null && reason == CredentialFileFailureReason.NotFound)
            {
                DisposeBounded(_watch);
                _watch = null;
            }

            // Host and polling tokens are single-use even when their candidate was rejected.
            if (_stopped == 0 && Volatile.Read(ref _rearm) != 0
                && reason != CredentialFileFailureReason.SymlinkOrReparsePoint)
            {
                TryArmWatcherLocked();
            }

            if (_lastRejection != reason && _stopped == 0)
            {
                _lastRejection = reason;
                try
                {
                    _source.OnReloadRejected?.Invoke(reason);
                }
                catch (Exception)
                {
                    // Observer failures cannot terminate the host.
                }
            }

            return;
        }

        if (_source.ReloadOnChange && (_watch?.IsArmed != true || Volatile.Read(ref _rearm) != 0 || (recovery && changed))
            && TryArmWatcherLocked())
        {
            // Pick up rotations that occurred between reading the file and rearming the watch.
            ScheduleReload(false);
        }

        if (notify && changed && _stopped == 0)
        {
            try
            {
                OnReload();
            }
            catch (Exception error)
            {
                if (_stopped != 0)
                {
                    return;
                }

                try
                {
                    _source.OnNotificationFailed?.Invoke(error.GetType().Name);
                }
                catch (Exception)
                {
                    // The configuration is already published.
                }
            }
        }
    }

    private bool ReadAndPublishLocked()
    {
        byte[] bytes = OwnerOnlyCredentialFile.ReadBytes(
            _fullPath, _source.Policy, _source.MaxBytes, cancellationToken: _shutdown.Token, platform: _source.Platform);

        try
        {
            byte[] digest = SHA256.HashData(bytes);
            if (_acceptedDigest is not null && CryptographicOperations.FixedTimeEquals(_acceptedDigest, digest))
            {
                return false;
            }

            ReadOnlyMemory<byte> payload = StripUtf8Bom(bytes);
            using JsonDocument document = JsonDocument.Parse(payload, ParserOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
            }

            Dictionary<string, string?> data = new(StringComparer.OrdinalIgnoreCase);
            VisitObject(document.RootElement, prefix: null, data);
            if (_acceptedDigest is not null && new HashSet<KeyValuePair<string, string?>>(Data).SetEquals(data))
            {
                _acceptedDigest = digest;
                return false;
            }

            if (_source.Validate is { } validate)
            {
                using ConfigurationManager candidate = new();
                candidate.AddInMemoryCollection(data);
                IDisposable next = validate(_validationState, candidate, _source.Clock.GetUtcNow());
                _validationState?.Dispose();
                _validationState = next;
            }

            Data = data;
            _acceptedDigest = digest;
            return true;
        }
        catch (UnsafeCredentialFileException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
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

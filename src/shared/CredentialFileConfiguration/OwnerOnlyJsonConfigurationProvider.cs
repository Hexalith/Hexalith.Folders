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
    private CredentialFileWatch? _watch;
    private IDisposable? _validationState;
    private byte[]? _acceptedDigest;
    private Timer? _recoveryTimer;
    private Timer? _debounceTimer;
    private readonly bool _usePolling;
    private CredentialRejection? _lastRejection;
    private CredentialRejection? _pendingRejection;
    private bool _hasLoadedOnce;
    private bool _watchingForCreation;
    private int _stopped;
    private int _rearm;

    /// <summary>Creates a provider bound to a single resolved path and optional host notification service.</summary>
    internal OwnerOnlyJsonConfigurationProvider(OwnerOnlyJsonConfigurationSource source, string fullPath,
        IFileProvider? hostProvider, bool usePolling = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _fullPath = fullPath;
        _hostProvider = hostProvider;
        _usePolling = usePolling;
    }

    /// <summary>Gets whether the current watch uses active physical file polling.</summary>
    internal bool UsesPolling
    {
        get
        {
            lock (_syncLock)
            {
                return _watch?.UsesPolling == true;
            }
        }
    }

    /// <inheritdoc />
    public override void Load()
    {
        Action? deliver;
        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_stopped != 0, this);
            if (!_hasLoadedOnce)
            {
                try
                {
                    ReadAndPublishLocked(out _);
                    _hasLoadedOnce = true;
                    if (!_source.ReloadOnChange)
                    {
                        return;
                    }

                    _debounceTimer = new Timer(OnDebounceElapsed);
                    TryArmWatcherLocked();
                    _recoveryTimer = new Timer(OnDebounceElapsed, true, _source.RecoveryInterval, _source.RecoveryInterval);
                }
                catch (Exception error)
                {
                    Dispose();
                    throw new UnsafeCredentialFileException(error is UnsafeCredentialFileException rejected
                        ? rejected.Reason : CredentialFileFailureReason.IoFailure);
                }
            }

            // Close the registration race on startup. Explicit Load also leaves notification to the caller.
            deliver = TryReloadLocked(notify: false);
        }

        deliver?.Invoke();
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

        CredentialFileWatch? watch;
        lock (_syncLock)
        {
            watch = _watch;
            _watch = null;
            _debounceTimer?.Dispose();
            _recoveryTimer?.Dispose();
            _shutdown.Dispose();
            DisposeQuietly(_validationState);
            _validationState = null;
        }

        DisposeBounded(watch);
    }

    private static void DisposeQuietly(IDisposable? resource)
    {
        try
        {
            resource?.Dispose();
        }
        catch (Exception)
        {
            // Cleanup cannot undo publication or replace a startup rejection.
        }
    }

    private static void DisposeBounded(CredentialFileWatch? watch, CancellationToken cancellationToken = default)
    {
        if (watch is null)
        {
            return;
        }

        // Cancellation ends only the wait. Cleanup still runs, even with no free I/O slots.
        Task cleanup = Task.Run(() => DisposeQuietly(watch));
        try
        {
            _ = cleanup.Wait(CredentialFileConstants.DefaultTimeout, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown must not wait for a stalled registration under the reload lock.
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
                return new CredentialFileWatch(_hostProvider, _source.FilePath, _fullPath, ScheduleReload, _usePolling);
            }, cancellationToken: _shutdown.Token);
        }
        catch (UnsafeCredentialFileException)
        {
            // Retry on a subsequent signal or recovery tick, never in a tight debounce loop.
            Interlocked.Exchange(ref _rearm, 1);
            return false;
        }

        DisposeBounded(previous, _shutdown.Token);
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

        Action? deliver;
        try
        {
            deliver = _stopped == 0 ? TryReloadLocked(notify: true, recovery: state is true) : null;
        }
        finally
        {
            _syncLock.Exit();
        }

        deliver?.Invoke();
    }

    private Action? TryReloadLocked(bool notify, bool recovery = false)
    {
        bool changed;
        byte[]? digest = null;
        try
        {
            changed = ReadAndPublishLocked(out digest);
            _watchingForCreation = false;
            _lastRejection = _pendingRejection = null;
        }
        catch (Exception error)
        {
            CredentialFileFailureReason reason = error is UnsafeCredentialFileException rejection
                ? rejection.Reason : CredentialFileFailureReason.IoFailure;
            bool missing = reason == CredentialFileFailureReason.NotFound;
            if (_source.ReloadOnChange && missing && !_watchingForCreation)
            {
                DisposeBounded(_watch, _shutdown.Token);
                _watch = null;
                Interlocked.Exchange(ref _rearm, 1);
            }

            // A directory can disappear during registration and return with a malformed file.
            // Renew disarmed watches as well as consumed tokens, then catch up exactly once.
            if (_source.ReloadOnChange && _stopped == 0 && (_watch?.IsArmed != true || Volatile.Read(ref _rearm) != 0)
                && reason != CredentialFileFailureReason.SymlinkOrReparsePoint && TryArmWatcherLocked())
            {
                ScheduleReload(false);
            }

            _watchingForCreation = missing && _watch?.IsArmed == true;
            CredentialRejection failure = new(reason, digest is null ? null : Convert.ToHexString(digest));
            if (_stopped != 0 || _source.OnReloadRejected is null || _lastRejection == failure || _pendingRejection == failure)
            {
                return null;
            }

            _pendingRejection = failure;
            return () => ReportRejection(failure);
        }

        if (_source.ReloadOnChange && (_watch?.IsArmed != true || Volatile.Read(ref _rearm) != 0 || (recovery && changed))
            && TryArmWatcherLocked())
        {
            // Pick up rotations that occurred between reading the file and rearming the watch.
            ScheduleReload(false);
        }

        return notify && changed ? NotifySubscribers : null;
    }

    private void ReportRejection(CredentialRejection failure)
    {
        bool delivered = false;
        try
        {
            if (Volatile.Read(ref _stopped) == 0)
            {
                _source.OnReloadRejected!(failure.Reason);
                delivered = true;
            }
        }
        catch (Exception)
        {
            // Retry on a subsequent observation if delivery failed.
        }
        finally
        {
            lock (_syncLock)
            {
                // A valid rotation can separate two equal failures while the first observer is still running.
                if (ReferenceEquals(_pendingRejection, failure))
                {
                    _pendingRejection = null;
                    if (delivered)
                    {
                        _lastRejection = failure;
                    }
                }
            }
        }
    }

    private void NotifySubscribers()
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            return;
        }

        try
        {
            OnReload();
        }
        catch (Exception error)
        {
            if (Volatile.Read(ref _stopped) != 0)
            {
                return;
            }

            try
            {
                Exception cause = error is AggregateException aggregate
                    ? aggregate.Flatten().InnerExceptions.FirstOrDefault() ?? error : error;
                _source.OnNotificationFailed?.Invoke(cause.GetType().Name);
            }
            catch (Exception)
            {
                // The configuration is already published.
            }
        }
    }

    private bool ReadAndPublishLocked(out byte[]? digest)
    {
        digest = null;
        byte[] bytes = OwnerOnlyCredentialFile.ReadBytes(
            _fullPath, _source.Policy, _source.MaxBytes, cancellationToken: _shutdown.Token, platform: _source.Platform);

        try
        {
            digest = SHA256.HashData(bytes);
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

            IDisposable? old = _validationState;
            IDisposable? next = old;
            if (_source.Validate is { } validate)
            {
                next = validate(_validationState, data, _source.Clock.GetUtcNow());
            }

            _validationState = next;
            Data = data;
            _acceptedDigest = digest;
            if (!ReferenceEquals(old, next))
            {
                DisposeQuietly(old);
            }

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

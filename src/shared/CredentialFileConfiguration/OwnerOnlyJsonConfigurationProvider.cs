using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;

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
    private CredentialFileWatch? _watch;
    private DateTimeOffset _publishedAt;
    private Timer? _recoveryTimer;
    private Timer? _debounceTimer;
    private bool _hasLoadedOnce;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="OwnerOnlyJsonConfigurationProvider"/> class.
    /// </summary>
    /// <param name="source">The configuration source.</param>
    /// <param name="fullPath">Resolved physical path for every verified read.</param>
    /// <param name="hostProvider">Host notification provider for a relative path.</param>
    public OwnerOnlyJsonConfigurationProvider(OwnerOnlyJsonConfigurationSource source, string fullPath, IFileProvider? hostProvider)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _fullPath = fullPath;
        _hostProvider = hostProvider;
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
                try
                {
                    if (_source.ReloadOnChange)
                    {
                        _debounceTimer = new Timer(OnDebounceElapsed);
                        ArmWatcherLocked();
                        // Recover even when a mount silently loses its directory watch.
                        _recoveryTimer = new Timer(OnDebounceElapsed, null, 4000, 4000);
                    }

                    Data = ReadAndParseVerifiedJson();
                    _hasLoadedOnce = true;
                }
                catch (Exception error)
                {
                    Dispose();
                    throw new UnsafeCredentialFileException(error is UnsafeCredentialFileException rejected
                        ? rejected.Reason : CredentialFileFailureReason.IoFailure);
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
            _recoveryTimer?.Dispose();
            _watch?.Dispose();
        }
    }

    private void ArmWatcherLocked()
    {
        CredentialFileWatch? previous = _watch;
        _watch = null;
        _watch = OwnerOnlyCredentialFile.WithIoDeadline(token =>
        {
            previous?.Dispose();
            token.ThrowIfCancellationRequested();
            return new CredentialFileWatch(_hostProvider, _source.FilePath, _fullPath, ScheduleReload);
        });
    }

    private void ScheduleReload(object? state)
    {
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
        try
        {
            bool reloaded;
            CredentialFileFailureReason? rejectedReason;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                try
                {
                    ArmWatcherLocked();
                }
                catch (UnsafeCredentialFileException)
                {
                    // A broken notification service must not prevent periodic verified reads.
                }

                (reloaded, rejectedReason) = TryReloadLocked();
            }

            if (reloaded)
            {
                try
                {
                    OnReload();
                }
                catch (Exception)
                {
                    InvokeReloadRejectedSafely(CredentialFileFailureReason.NotificationFailed);
                }
            }
            else if (rejectedReason.HasValue)
            {
                InvokeReloadRejectedSafely(rejectedReason.Value);
            }
        }
        catch (Exception)
        {
            InvokeReloadRejectedSafely(CredentialFileFailureReason.IoFailure);
        }
    }

    private (bool Reloaded, CredentialFileFailureReason? RejectedReason) TryReloadLocked()
    {
        try
        {
            Dictionary<string, string?> nextData = ReadAndParseVerifiedJson();
            if (nextData.Count == Data.Count && nextData.SequenceEqual(Data))
            {
                return (false, null);
            }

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
            _fullPath,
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
            ValidateKeys(data);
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

    private void ValidateKeys(Dictionary<string, string?> data)
    {
        try
        {
            using ConfigurationManager candidate = new();
            candidate.AddInMemoryCollection(data);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            using ConfidentialTenantKeyRing keys = ConfigurationConfidentialTenantKeyLoader.LoadKeyRing(candidate, now);
            IConfigurationSection[] tenants = candidate.GetSection("Folders:Confidentiality:Tenants").GetChildren().ToArray();
            if (tenants.Length == 0 || tenants.Any(tenant => keys.GetActiveKeyAliasId(tenant.Key, now) is null))
            {
                throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
            }

            if (_hasLoadedOnce)
            {
                // Simulate the real transition on a disposable ring. In particular a new alias
                // cannot reuse the previous active material, even if it is valid in isolation.
                using ConfigurationManager previous = new();
                previous.AddInMemoryCollection(Data);
                using ConfidentialTenantKeyRing preview = ConfigurationConfidentialTenantKeyLoader.LoadKeyRing(previous, _publishedAt);
                foreach (IConfigurationSection tenant in tenants)
                {
                    if (!ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(candidate, preview, tenant.Key, now))
                    {
                        throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
                    }
                }
            }

            _publishedAt = now;
        }
        catch (Exception)
        {
            throw new UnsafeCredentialFileException(CredentialFileFailureReason.InvalidFormat);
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

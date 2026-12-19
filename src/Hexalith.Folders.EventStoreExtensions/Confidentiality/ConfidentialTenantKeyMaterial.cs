using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>
/// Owns a tenant-scoped 256-bit HMAC key buffer and enforces fail-closed lifecycle transitions and zeroization.
/// </summary>
internal sealed class ConfidentialTenantKeyMaterial : IDisposable
{
    private const string KeyFingerprintTag = "hexalith.folders:c9:key-fingerprint:v1";
    private static readonly UTF8Encoding _strictUtf8 = new(false, true);

    private readonly Lock _sync = new();
    private readonly byte[] _keyBytes = new byte[SHA256.HashSizeInBytes];
    private readonly byte[] _keyFingerprint = new byte[SHA256.HashSizeInBytes];

    private ConfidentialKeyAliasState _state;
    private DateTimeOffset? _expiresAt;
    private DateTimeOffset? _closedAt;
    private bool _isZeroized;
    private bool _disposed;

    /// <summary>
    /// Initializes a new active key material instance by copying the caller's 256-bit key bytes.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="keyAliasId">The tenant-unique key alias identifier.</param>
    /// <param name="keyBytes">The 256-bit HMAC key material to copy into an owned buffer.</param>
    /// <param name="activatedAt">The UTC timestamp when the key became active.</param>
    /// <param name="expiresAt">Optional expiration timestamp; when set, must be strictly later than <paramref name="activatedAt"/>.</param>
    internal ConfidentialTenantKeyMaterial(
        string tenantId,
        string keyAliasId,
        ReadOnlySpan<byte> keyBytes,
        DateTimeOffset activatedAt,
        DateTimeOffset? expiresAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyAliasId);
        if (keyBytes.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("A 256-bit tenant key is required.", nameof(keyBytes));
        }

        if (expiresAt.HasValue && expiresAt.Value <= activatedAt)
        {
            throw new ArgumentException("Key expiration must be later than activation time.", nameof(expiresAt));
        }

        TenantId = tenantId;
        KeyAliasId = keyAliasId;
        ActivatedAt = activatedAt;
        _expiresAt = expiresAt;
        _state = ConfidentialKeyAliasState.Active;

        ComputeKeyFingerprint(tenantId, keyBytes, _keyFingerprint);
        keyBytes.CopyTo(_keyBytes);
    }

    private ConfidentialTenantKeyMaterial(ConfidentialTenantKeyMaterial existing)
    {
        TenantId = existing.TenantId;
        KeyAliasId = existing.KeyAliasId;
        ActivatedAt = existing.ActivatedAt;
        _expiresAt = existing._expiresAt;
        _closedAt = existing._closedAt;
        _state = existing._state;
        _isZeroized = existing._isZeroized;
        existing._keyFingerprint.CopyTo(_keyFingerprint, 0);
        existing._keyBytes.CopyTo(_keyBytes, 0);
    }

    /// <summary>Copies an accepted alias into an independently disposable validation transaction.</summary>
    internal ConfidentialTenantKeyMaterial CopyForValidation()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return new ConfidentialTenantKeyMaterial(this);
        }
    }

    /// <summary>Compares a candidate's decoded material to a previously accepted tenant fingerprint.</summary>
    internal bool MatchesMaterial(ConfidentialTenantKeyMaterial previous) => previous.MatchesKeyFingerprint(_keyFingerprint);

    /// <summary>
    /// Gets the authoritative canonical tenant identifier owning this key.
    /// </summary>
    internal string TenantId { get; }

    /// <summary>
    /// Gets the tenant-scoped key alias identifier.
    /// </summary>
    internal string KeyAliasId { get; }

    /// <summary>
    /// Gets the timestamp when this key alias was activated.
    /// </summary>
    internal DateTimeOffset ActivatedAt { get; }

    /// <summary>
    /// Gets the optional expiration timestamp for this key alias.
    /// </summary>
    internal DateTimeOffset? ExpiresAt
    {
        get
        {
            lock (_sync)
            {
                return _expiresAt;
            }
        }
    }

    /// <summary>
    /// Gets the timestamp when this key alias transitioned to a closed state, if any.
    /// </summary>
    internal DateTimeOffset? ClosedAt
    {
        get
        {
            lock (_sync)
            {
                return _closedAt;
            }
        }
    }

    /// <summary>
    /// Computes a one-way, tenant-scoped SHA-256 fingerprint for duplicate-key detection without retaining raw key bytes.
    /// </summary>
    /// <param name="tenantId">The canonical tenant identifier.</param>
    /// <param name="keyBytes">The 256-bit key material.</param>
    /// <param name="destination">The 32-byte destination buffer receiving the fingerprint.</param>
    internal static void ComputeKeyFingerprint(string tenantId, ReadOnlySpan<byte> keyBytes, Span<byte> destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (keyBytes.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("A 256-bit tenant key is required.", nameof(keyBytes));
        }

        if (destination.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("A 32-byte fingerprint destination buffer is required.", nameof(destination));
        }

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendLengthPrefixedUtf8(hash, KeyFingerprintTag, nameof(KeyFingerprintTag));
        AppendLengthPrefixedUtf8(hash, tenantId, nameof(tenantId));

        Span<byte> keyLength = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(keyLength, keyBytes.Length);
        hash.AppendData(keyLength);
        hash.AppendData(keyBytes);

        _ = hash.GetHashAndReset(destination);
    }

    /// <summary>
    /// Checks whether a candidate one-way key fingerprint matches this key material in constant time.
    /// </summary>
    /// <param name="candidateFingerprint">The 32-byte fingerprint to compare.</param>
    /// <returns><see langword="true"/> if the fingerprints match; otherwise <see langword="false"/>.</returns>
    internal bool MatchesKeyFingerprint(ReadOnlySpan<byte> candidateFingerprint)
    {
        if (candidateFingerprint.Length != SHA256.HashSizeInBytes)
        {
            return false;
        }

        lock (_sync)
        {
            return !_disposed && CryptographicOperations.FixedTimeEquals(_keyFingerprint, candidateFingerprint);
        }
    }

    /// <summary>
    /// Evaluates TTL expiration against <paramref name="asOf"/>, zeroizing key bytes if expired, and returns the current state.
    /// </summary>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns>The current lifecycle state of this key alias.</returns>
    internal ConfidentialKeyAliasState RefreshAndGetState(DateTimeOffset asOf)
    {
        lock (_sync)
        {
            RefreshExpirationLocked(asOf);
            return _state;
        }
    }

    /// <summary>
    /// Attempts to derive a v1 correlation token using this key if it is live at <paramref name="asOf"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative canonical tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical field identifier.</param>
    /// <param name="value">The transient confidential value to tokenize.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <param name="token">The derived token when this key is usable; otherwise <see langword="null"/>.</param>
    /// <param name="observedState">The key alias state observed under lock.</param>
    /// <returns><see langword="true"/> if tokenization succeeded; <see langword="false"/> if the key is closed or expired.</returns>
    internal bool TryTokenize(
        string tenantId,
        string canonicalFieldId,
        string value,
        DateTimeOffset asOf,
        out ConfidentialCorrelationToken? token,
        out ConfidentialKeyAliasState observedState)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(value);

        if (!string.Equals(tenantId, TenantId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Tenant key material cannot be evaluated across tenant boundaries.");
        }

        lock (_sync)
        {
            RefreshExpirationLocked(asOf);
            observedState = _state;
            if (_disposed || _isZeroized || _state is not (ConfidentialKeyAliasState.Active or ConfidentialKeyAliasState.Overlap))
            {
                token = null;
                return false;
            }

            token = ConfidentialValueTokenizer.Tokenize(tenantId, canonicalFieldId, value, _keyBytes);
            return true;
        }
    }

    /// <summary>
    /// Transitions an active key alias into the overlap state during atomic active-key rotation.
    /// </summary>
    internal void TransitionToOverlap()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state != ConfidentialKeyAliasState.Active)
            {
                throw new InvalidOperationException("Only an active key alias can transition to overlap.");
            }

            _state = ConfidentialKeyAliasState.Overlap;
        }
    }

    /// <summary>
    /// Marks this key alias retired after governed retirement checks succeed and zeroes its key buffer.
    /// Only keys currently in <see cref="ConfidentialKeyAliasState.Overlap"/> may transition to <see cref="ConfidentialKeyAliasState.Retired"/>.
    /// </summary>
    /// <param name="retiredAt">The retirement timestamp.</param>
    /// <returns><see langword="true"/> if the key transitioned from <see cref="ConfidentialKeyAliasState.Overlap"/> to <see cref="ConfidentialKeyAliasState.Retired"/>; otherwise <see langword="false"/>.</returns>
    internal bool MarkRetired(DateTimeOffset retiredAt)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            RefreshExpirationLocked(retiredAt);
            if (_state != ConfidentialKeyAliasState.Overlap)
            {
                return false;
            }

            _state = ConfidentialKeyAliasState.Retired;
            _closedAt ??= retiredAt;
            ZeroKeyBytesLocked();
            return true;
        }
    }

    /// <summary>
    /// Marks this key alias expired and immediately zeroes its key buffer when transitioning from a live state.
    /// </summary>
    /// <param name="expiredAt">The expiration timestamp.</param>
    /// <returns><see langword="true"/> if the key transitioned to <see cref="ConfidentialKeyAliasState.Expired"/>; otherwise <see langword="false"/>.</returns>
    internal bool MarkExpired(DateTimeOffset expiredAt)
    {
        lock (_sync)
        {
            if (_disposed || _state is not (ConfidentialKeyAliasState.Active or ConfidentialKeyAliasState.Overlap))
            {
                ZeroKeyBytesLocked();
                return false;
            }

            _state = ConfidentialKeyAliasState.Expired;
            _closedAt ??= expiredAt;
            ZeroKeyBytesLocked();
            return true;
        }
    }

    /// <summary>
    /// Updates the optional expiration timestamp for a live key alias and immediately evaluates expiration against <paramref name="asOf"/>.
    /// </summary>
    /// <param name="expiresAt">The updated optional expiration timestamp; when set, must be later than <see cref="ActivatedAt"/> or already at/before <paramref name="asOf"/>.</param>
    /// <param name="asOf">The deterministic evaluation timestamp.</param>
    /// <returns><see langword="true"/> if the key alias is live or transitioned to <see cref="ConfidentialKeyAliasState.Expired"/>; otherwise <see langword="false"/>.</returns>
    internal bool UpdateExpiresAt(DateTimeOffset? expiresAt, DateTimeOffset asOf)
    {
        lock (_sync)
        {
            if (_disposed || _state is not (ConfidentialKeyAliasState.Active or ConfidentialKeyAliasState.Overlap))
            {
                return false;
            }

            if (expiresAt.HasValue && expiresAt.Value <= ActivatedAt && expiresAt.Value > asOf)
            {
                throw new ArgumentException("Key expiration must be later than activation time.", nameof(expiresAt));
            }

            _expiresAt = expiresAt;
            RefreshExpirationLocked(asOf);
            return true;
        }
    }

    /// <summary>
    /// Marks this key alias explicitly removed and immediately zeroes its key buffer when transitioning from a live state.
    /// </summary>
    /// <param name="removedAt">The removal timestamp.</param>
    /// <returns><see langword="true"/> if the key transitioned to <see cref="ConfidentialKeyAliasState.Removed"/>; otherwise <see langword="false"/>.</returns>
    internal bool MarkRemoved(DateTimeOffset removedAt)
    {
        lock (_sync)
        {
            if (_disposed || _state is not (ConfidentialKeyAliasState.Active or ConfidentialKeyAliasState.Overlap))
            {
                ZeroKeyBytesLocked();
                return false;
            }

            _state = ConfidentialKeyAliasState.Removed;
            _closedAt ??= removedAt;
            ZeroKeyBytesLocked();
            return true;
        }
    }

    /// <summary>
    /// Returns a value indicating whether the owned 256-bit key buffer has been explicitly zeroized.
    /// </summary>
    /// <returns><see langword="true"/> if the buffer is marked zeroized and contains only zero bytes.</returns>
    internal bool IsKeyMaterialZeroed()
    {
        lock (_sync)
        {
            return _isZeroized && _keyBytes.AsSpan().IndexOfAnyExcept((byte)0) < 0;
        }
    }

    /// <summary>
    /// Disposes this key material and zeroes both key bytes and key fingerprint buffers.
    /// </summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_state is ConfidentialKeyAliasState.Active or ConfidentialKeyAliasState.Overlap)
            {
                _state = ConfidentialKeyAliasState.Removed;
            }

            ZeroKeyBytesLocked();
            CryptographicOperations.ZeroMemory(_keyFingerprint);
            _disposed = true;
        }
    }

    /// <summary>
    /// Returns a metadata-only diagnostic label without key material or identifiers.
    /// </summary>
    /// <returns>A non-disclosing summary string.</returns>
    public override string ToString()
    {
        lock (_sync)
        {
            return $"{nameof(ConfidentialTenantKeyMaterial)} {{ State = {_state}, IsZeroized = {_isZeroized} }}";
        }
    }

    private static void AppendLengthPrefixedUtf8(IncrementalHash hash, string value, string parameterName)
    {
        byte[]? utf8 = null;
        try
        {
            utf8 = _strictUtf8.GetBytes(value);
            Span<byte> length = stackalloc byte[sizeof(int)];
            BinaryPrimitives.WriteInt32BigEndian(length, utf8.Length);
            hash.AppendData(length);
            hash.AppendData(utf8);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("Identifier is not valid Unicode text.", parameterName);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf8);
        }
    }

    private void RefreshExpirationLocked(DateTimeOffset asOf)
    {
        if (!_disposed
            && _state is ConfidentialKeyAliasState.Active or ConfidentialKeyAliasState.Overlap
            && _expiresAt.HasValue
            && asOf >= _expiresAt.Value)
        {
            _state = ConfidentialKeyAliasState.Expired;
            _closedAt ??= _expiresAt.Value;
            ZeroKeyBytesLocked();
        }
    }

    private void ZeroKeyBytesLocked()
    {
        CryptographicOperations.ZeroMemory(_keyBytes);
        _isZeroized = true;
    }
}

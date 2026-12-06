using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

using Hexalith.Folders.Contracts.Confidentiality;

namespace Hexalith.Folders.EventStoreExtensions.Confidentiality;

/// <summary>Derives a PD8 v1 token from an already classified confidential value without retaining it.</summary>
internal static class ConfidentialValueTokenizer
{
    private const string ClassificationTag = "hexalith.folders:c9:confidential:v1";
    private const int MaxInputChars = 16_384;
    private static readonly UTF8Encoding _strictUtf8 = new(false, true);
    private static readonly bool _supportsNfc = string.Equals("e\u0301".Normalize(NormalizationForm.FormC), "\u00e9", StringComparison.Ordinal);

    /// <summary>Returns the v1 HMAC-SHA-256 correlation token. Key selection and authorization belong to the caller.</summary>
    /// <param name="tenantId">The authoritative canonical tenant ID, compared ordinally.</param>
    /// <param name="canonicalFieldId">The trusted canonical field identity, compared ordinally.</param>
    /// <param name="value">The confidential value, normalized to NFC without trimming or case folding.</param>
    /// <param name="tenantKey">The caller-owned, dedicated 256-bit tenant key.</param>
    /// <returns>The immutable correlation token.</returns>
    internal static ConfidentialCorrelationToken Tokenize(string tenantId, string canonicalFieldId, string value, ReadOnlySpan<byte> tenantKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalFieldId);
        ArgumentNullException.ThrowIfNull(value);
        if (tenantKey.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("A 256-bit tenant key is required.", nameof(tenantKey));
        }

        using IncrementalHash hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, tenantKey);
        AppendField(hmac, ClassificationTag, nameof(ClassificationTag));
        AppendField(hmac, tenantId, nameof(tenantId));
        AppendField(hmac, canonicalFieldId, nameof(canonicalFieldId));
        AppendField(hmac, value, nameof(value), normalize: true);
        return ConfidentialCorrelationToken.FromDigest(hmac.GetHashAndReset());
    }

    private static void AppendField(IncrementalHash hmac, string value, string parameterName, bool normalize = false)
    {
        if (value.Length > MaxInputChars)
        {
            throw new ArgumentException("Tokenization input exceeds the supported size.", parameterName);
        }

        char[]? normalized = null;
        byte[]? bytes = null;
        try
        {
            ReadOnlySpan<char> canonical = value;
            if (normalize && !Ascii.IsValid(canonical))
            {
                // Invariant globalization silently skips NFC. ASCII is already normalized.
                if (!_supportsNfc)
                {
                    throw new InvalidOperationException("Unicode normalization is unavailable for tokenization.");
                }

                // Keep bounded scratch for NFC expansion in a buffer we can clear.
                normalized = new char[value.Length * 4];
                if (!canonical.TryNormalize(normalized, out int charsWritten, NormalizationForm.FormC))
                {
                    throw new InvalidOperationException("Unicode normalization exceeded the tokenization buffer.");
                }

                canonical = normalized.AsSpan(0, charsWritten);
            }

            bytes = new byte[_strictUtf8.GetByteCount(canonical)];
            _ = _strictUtf8.GetBytes(canonical, bytes);
            Span<byte> length = stackalloc byte[sizeof(int)];
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            hmac.AppendData(length);
            hmac.AppendData(bytes);
        }
        catch (ArgumentException)
        {
            // Normalization and encoder exceptions can contain details of the supplied text.
            throw new ArgumentException("Tokenization input is not supported Unicode text.", parameterName);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(normalized.AsSpan()));
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}

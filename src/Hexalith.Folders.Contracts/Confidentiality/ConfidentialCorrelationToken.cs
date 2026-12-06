using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>An immutable PD8 correlation token. A token is not proof of tenant authority.</summary>
public sealed record ConfidentialCorrelationToken
{
    private const string Prefix = "pd8_v1_";
    private const string LowerHex = "0123456789abcdef";

    private ConfidentialCorrelationToken(string value) => Value = value;

    /// <summary>Gets the canonical v1 scalar: the version prefix and 64 lowercase hexadecimal digits.</summary>
    public string Value { get; }

    /// <summary>Reads the exact v1 schema without access to the original value or the key.</summary>
    /// <param name="value">The encoded token.</param>
    /// <param name="token">The parsed token on success.</param>
    /// <returns>Whether the value has the supported canonical encoding.</returns>
    public static bool TryParse(string? value, [NotNullWhen(true)] out ConfidentialCorrelationToken? token)
    {
        token = value is not null
            && value.Length == Prefix.Length + (SHA256.HashSizeInBytes * 2)
            && value.StartsWith(Prefix, StringComparison.Ordinal)
            && value.AsSpan(Prefix.Length).IndexOfAnyExcept(LowerHex) < 0
            ? new(value)
            : null;
        return token is not null;
    }

    /// <summary>Returns a diagnostic label without the correlation value.</summary>
    /// <returns>A fixed label.</returns>
    public override string ToString() => nameof(ConfidentialCorrelationToken);

    /// <summary>Encodes one full SHA-256 digest, without carrying the input or key forward.</summary>
    /// <param name="digest">The raw HMAC digest.</param>
    /// <returns>The canonical token.</returns>
    internal static ConfidentialCorrelationToken FromDigest(ReadOnlySpan<byte> digest)
        => digest.Length == SHA256.HashSizeInBytes
            ? new(Prefix + Convert.ToHexStringLower(digest))
            : throw new ArgumentException("A full SHA-256 digest is required.", nameof(digest));
}

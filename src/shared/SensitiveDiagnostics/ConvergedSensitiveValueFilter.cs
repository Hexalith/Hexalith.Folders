using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

#if FOLDERS_EVENTSTORE_FILTER
namespace Hexalith.Folders.EventStore.SensitiveDiagnostics;
#elif FOLDERS_CONTRACTS_FILTER
namespace Hexalith.Folders.Contracts.SensitiveDiagnostics;
#elif FOLDERS_DOMAIN_FILTER
namespace Hexalith.Folders.Domain.SensitiveDiagnostics;
#elif FOLDERS_CLIENT_FILTER
namespace Hexalith.Folders.Client.SensitiveDiagnostics;
#else
namespace Hexalith.Folders.SensitiveDiagnostics;
#endif

/// <summary>Single source for secret detection and stricter metadata-only output screening.</summary>
internal static partial class ConvergedSensitiveValueFilter
{
    // A cold generated regex can take more than 100ms to scan a full 1 MiB opaque C4 value.
    // Keep an independent upper bound for malformed inputs and fail closed on timeout.
    private const int MatchTimeoutMilliseconds = 1_000;
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Checks ordinary authorized values without discarding benign URLs or branch names.</summary>
    internal static bool ContainsSecret(string? value) => Inspect(value, Secret);

    /// <summary>Provider binding policies also exclude opaque three-part credentials.</summary>
    internal static bool ContainsForbiddenBinding(string? value) => Inspect(value,
        static text => Secret(text) || OpaqueCredential().IsMatch(text));

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}", RegexOptions.CultureInvariant, MatchTimeoutMilliseconds)]
    private static partial Regex OpaqueCredential();

    /// <summary>Checks metadata that must not describe a resource, account or local path.</summary>
    internal static bool ContainsDiagnosticLeak(string? value) => Inspect(
        value,
        static text => Secret(text) || Diagnostic().IsMatch(text),
        static text => Secret(text) || DecodedDiagnostic().IsMatch(text));

    /// <summary>Checks authorized disclosure fields where repository paths can be visible.</summary>
    internal static bool ContainsDisclosureLeak(string? value) => Inspect(
        value,
        static text => Secret(text) || Disclosure().IsMatch(text),
        static text => Secret(text) || DecodedDisclosure().IsMatch(text));

    /// <summary>Checks provider metadata that may legitimately name repository capabilities.</summary>
    internal static bool ContainsUnsafeProviderMetadata(string? value) => Inspect(
        value,
        static text => Secret(text) || ProviderMetadata().IsMatch(text),
        static text => Secret(text) || DecodedProviderMetadata().IsMatch(text));

    /// <summary>Checks field names independently of punctuation and case conventions.</summary>
    internal static bool IsSensitiveKey(string? value) => Inspect(value,
        static text => SensitiveKey().IsMatch(text.Replace("_", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal)));

    private static bool Inspect(string? value, Func<string, bool> matches, Func<string, bool>? decodedMatches = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Length > 1_048_576) return true;
        try
        {
            if (MatchesVariants(value, matches, out string text)) return true;

            // Inspect overlapping, quartet-aligned windows once. An opaque identifier may be as
            // large as a C4 response and must not be redacted merely for resembling Base64.
            Func<string, bool> base64Matcher = decodedMatches ?? matches;
            Span<byte> bytes = stackalloc byte[3072];
            foreach (ValueMatch match in Base64Token().EnumerateMatches(text))
            {
                for (int offset = 0; offset < match.Length; offset += 3840)
                {
                    int length = Math.Min(4096, match.Length - offset);
                    if (length % 4 == 1) break;
                    string token = text.Substring(match.Index + offset, length).Replace('-', '+').Replace('_', '/');
                    if (Convert.TryFromBase64String(token.PadRight((length + 3) / 4 * 4, '='), bytes, out int count)
                        // Opaque identifiers can decode to binary padding, not diagnostic text.
                        && bytes[..count].ContainsAnyExcept((byte)0)
                        && MatchesDecoded(bytes[..count], offset > 0, offset + length < match.Length, base64Matcher)) return true;

                    if (length < 4096) break;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException or UriFormatException)
        {
            return true;
        }
    }

    private static bool MatchesDecoded(ReadOnlySpan<byte> bytes, bool hasPrevious, bool hasNext, Func<string, bool> matches)
    {
        // Only the overlapping edges may be incomplete. Never treat arbitrary binary as text.
        if (hasPrevious)
        {
            for (int i = 0; i < 3 && !bytes.IsEmpty && (bytes[0] & 0xC0) == 0x80; i++) bytes = bytes[1..];
        }

        if (hasNext)
        {
            for (int i = 1; i <= 3 && i <= bytes.Length; i++)
            {
                if (Rune.DecodeFromUtf8(bytes[^i..], out _, out _) == System.Buffers.OperationStatus.NeedMoreData)
                {
                    bytes = bytes[..^i];
                    break;
                }
            }
        }

        if (!System.Text.Unicode.Utf8.IsValid(bytes) || ContainsBinaryControl(bytes)) return false;
        string decoded = Encoding.UTF8.GetString(bytes);
        return MatchesVariants(decoded, matches, out _);
    }

    private static bool ContainsBinaryControl(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            if ((value < 0x20 && value is not (0x00 or 0x09 or 0x0A or 0x0D)) || value == 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesVariants(string value, Func<string, bool> matches, out string normalized)
    {
        normalized = Normalize(value);
        if (matches(normalized) || (!string.Equals(value, normalized, StringComparison.Ordinal) && matches(value)))
        {
            return true;
        }

        if (value.Contains('%') && (value.Contains('\\') || !System.Text.Ascii.IsValid(value)))
        {
            string unescaped = NormalizeJsonAndUnicode(value);
            if (!string.Equals(unescaped, value, StringComparison.Ordinal)
                && !string.Equals(unescaped, normalized, StringComparison.Ordinal)
                && matches(unescaped))
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string value)
    {
        string text = value.Contains('%') ? Uri.UnescapeDataString(value) : value;
        return NormalizeJsonAndUnicode(text);
    }

    private static string NormalizeJsonAndUnicode(string value)
    {
        string text = value;
        if (text.Contains('\\'))
        {
            text = JsonEscape().Replace(text, static match => match.Length == 2 ? "/" :
                ((char)int.Parse(match.ValueSpan[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
        }

        return System.Text.Ascii.IsValid(text) ? text : Invisible().Replace(text, "").Normalize(NormalizationForm.FormKC);
    }

    private static bool Secret(string value)
        => Credentials().IsMatch(value) || Authorization().IsMatch(value) || CredentialUrl().IsMatch(value);

    [GeneratedRegex(@"\\(?:u[0-9a-f]{4}|/)", Options)]
    private static partial Regex JsonEscape();

    [GeneratedRegex(@"[\p{Cf}\u034F\uFE00-\uFE0F]")]
    private static partial Regex Invisible();

    [GeneratedRegex(@"[A-Za-z0-9+/_-]{7,}={0,2}")]
    private static partial Regex Base64Token();

    [GeneratedRegex(@"(?:AKIA|ASIA)[A-Z0-9]{15,}|(?:gh[pousr]_|_pat_|glpat-)[a-z0-9_-]{20,}|eyJ[a-z0-9_-]+\.[a-z0-9_-]+\.[a-z0-9_-]+|-----BEGIN [A-Z ]*PRIVATE KEY(?: BLOCK)?-----|(?:AccountKey|SharedAccessKey|Password|Pwd|ClientSecret)\s*=|diff\s+--git|""(?:password|secret|token|clientSecret)""\s*:|generated[-_ ]context[-_ ]payload|(?:file_content|generated_context|provider_payload|tenant_data|unauthorized_resource|local_path|diff|diagnostic_echo)_synthetic", Options, MatchTimeoutMilliseconds)]
    private static partial Regex Credentials();

    [GeneratedRegex(@"\b(?:proxy-)?authorization[ \t]*:[ \t]*\S|\b(?:bearer|basic)[ \t]+(?!authentication required\b|transport requires\b)[a-z0-9._~+/:%-]+=*", Options | RegexOptions.Multiline, MatchTimeoutMilliseconds)]
    private static partial Regex Authorization();

    [GeneratedRegex(@"://[^/\s?#]*@|[?&#;](?:(?:access|auth|id|job|private|refresh|session)[_-]?token|api[_-]?key|aws[_-]?access[_-]?key[_-]?id|client[_-]?secret|credential|password|secret|signature|sig|token|googleaccessid|x-(?:amz|goog)-(?:credential|security-token|signature))=[^\s&;#]", Options, MatchTimeoutMilliseconds)]
    private static partial Regex CredentialUrl();

    [GeneratedRegex("password|secret|token|privatekey|credential|connectionstring", Options)]
    private static partial Regex SensitiveKey();

    [GeneratedRegex(@"token|secret|password|credential_url|://|@|provider[ _-]?payload|private[ _-]?key", Options)]
    private static partial Regex ProviderMetadata();

    [GeneratedRegex(@"token|secret|password|credential_url|://|@[^\s/]+\.[a-z]{2,}|provider[ _-]?payload|private[ _-]?key", Options, MatchTimeoutMilliseconds)]
    private static partial Regex DecodedProviderMetadata();

    [GeneratedRegex(@"(?:^|[\s(=""']|:(?!//))(?:[a-z]:[\\/]|/|\\\\)|@[^\s/]+\.[a-z]{2,}|synthetic[._/-]|commit title|(?:file[ _-]?content|provider[ _-]?payload|generated[ _-]?context|tenant[ _-]?data|local[ _-]?path|diagnostic[ _-]?echo|unauthorized[ _-]?resource)(?:[:= ]|$)", Options, MatchTimeoutMilliseconds)]
    private static partial Regex Disclosure();

    [GeneratedRegex(@"(?:^|[\s(=""']|:(?!//))(?:[a-z]:[\\/]|/[a-z0-9_.-]{2,}|\\\\[a-z0-9_.-]{2,})|@[^\s/]+\.[a-z]{2,}|synthetic[._/-]|commit title|(?:file[ _-]?content|provider[ _-]?payload|generated[ _-]?context|tenant[ _-]?data|local[ _-]?path|diagnostic[ _-]?echo|unauthorized[ _-]?resource)(?:[:= ]|$)", Options, MatchTimeoutMilliseconds)]
    private static partial Regex DecodedDisclosure();

    [GeneratedRegex(@"synthetic[-_/]|commit title|token(?!-file\b)|secret|password|credential|repository|repo[_-]|[/\\@]|diff(?!er)|payload|private[ _-]?key|installation|raw file|file content|generated context|unauthorized|\||apikey|bearer[-_]|;[a-z]|\$[({]|\{\{|<script|javascript:|onload\s*=|\x00|:\$DATA", Options)]
    private static partial Regex Diagnostic();

    [GeneratedRegex(@"synthetic[-_/]|commit title|token(?!-file\b)|secret|password|credential|repository|repo[_-]|diff(?!er)|payload|private[ _-]?key|installation|raw file|file content|generated context|unauthorized|apikey|bearer[-_]|;[a-z]{2,}|\$[({]|\{\{|@\(|<script|javascript:|onload\s*=|:\$DATA|://|\.\.[/\\]|(?:^|[\s(=""']|:(?!//))(?:[a-z]:[\\/]|/[a-z0-9_.-]+|\\\\[a-z0-9_.-]+)|@[^\s/]+\.[a-z]{2,}|[a-z0-9_]{2,}\|[a-z]{2,}|[a-z]{2,}\x00[a-z]{2,}", Options, MatchTimeoutMilliseconds)]
    private static partial Regex DecodedDiagnostic();
}

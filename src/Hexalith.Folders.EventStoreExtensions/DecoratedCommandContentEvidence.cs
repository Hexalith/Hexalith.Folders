using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using Hexalith.Folders.Aggregates;
using Hexalith.Folders.Contracts.Commands.Models;
using Hexalith.Folders.Contracts.Projections.Audit;

namespace Hexalith.Folders.EventStore;

/// <summary>Checks file-content and identifier evidence shared by Gateway admission and the Folders callback.</summary>
internal static partial class DecoratedCommandContentEvidence
{
    internal const int InlineByteLimit = 262_144;
    internal const int MaximumFileBytes = 1_048_576;
    internal const long MaximumBatchBytes = 10_485_760;
    internal const int MaximumBatchItems = 100;
    private const string ContentHashPrefix = "hashref_";
    private const int MaximumInlineBase64Length = 349_528;
    private const int MaxNormalizedPathLength = 500;
    private const int MaxDisplayNameLength = 128;

    private static readonly char[] IdentifierWordSeparators = ['-', '_', '.'];

    private static readonly string[] ForbiddenMetadataSubstrings =
    [
        "credential",
        "token",
        "secret",
        "repository",
        "repo-",
        "repo_",
        "raw file",
        "file content",
        "diff --git",
        "generated context",
        "provider payload",
        "synthetic",
        "unauthorized",
        "@",
        "://",
        "\\",
        "/",
        "|",
    ];

    private static readonly string[] ForbiddenMetadataWordTerms =
    [
        "branch",
        "email",
        "auth",
        "display",
    ];

    /// <summary>Checks whether an identifier satisfies process segment grammar and evidence-safety screening.</summary>
    internal static bool IsSafeEvidenceIdentifier(string? value)
    {
        if (value is null
            || value.Length > 128
            || !StreamNameSegment.IsValid(value)
            || ProviderCredentialShape.IsPresent(value))
        {
            return false;
        }

        string canonical = value.ToLower(CultureInfo.InvariantCulture);
        if (ForbiddenMetadataSubstrings.Any(term => canonical.Contains(term, StringComparison.Ordinal)))
        {
            return false;
        }

        foreach (string segment in canonical.Split(IdentifierWordSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Array.IndexOf(ForbiddenMetadataWordTerms, segment) >= 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks an explicit native owner file identifier matching <c>FolderFileIdentityState.IsCanonical</c>.</summary>
    internal static bool IsCanonicalOwnerFileId(string? value)
        => !string.IsNullOrWhiteSpace(value)
            && string.Equals(value, value.Trim(), StringComparison.Ordinal)
            && value.Length <= 128
            && value.All(static character => character is >= '!' and <= '~');

    /// <summary>Validates normalized path and display name rules matching workspace path policy.</summary>
    internal static bool IsValidPathMetadata(PathMetadata? metadata)
        => metadata is not null
            && IsValidDisplayName(metadata.DisplayName)
            && IsValidNormalizedPath(metadata.NormalizedPath);

    /// <summary>Returns whether <paramref name="path"/> conflicts with any prior path in the same batch.</summary>
    internal static bool HasConflictingPath(IReadOnlyList<string> existingPaths, string path)
    {
        foreach (string existing in existingPaths)
        {
            if (existing.Equals(path, StringComparison.OrdinalIgnoreCase)
                || existing.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(existing + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string[] left = existing.Split('/');
            string[] right = path.Split('/');
            for (int index = 0; index < Math.Min(left.Length, right.Length); index++)
            {
                if (!left[index].Equals(right[index], StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Decodes and authenticates the declared inline length and SHA-256.</summary>
    internal static bool TryDecodeInline(string? encoded, long byteLength, string? hash, out byte[]? decoded)
    {
        decoded = null;
        if (encoded is null || encoded.Length > MaximumInlineBase64Length || encoded.Any(char.IsWhiteSpace)
            || byteLength is < 0 or > InlineByteLimit)
        {
            return false;
        }

        byte[] bytes = new byte[byteLength];
        if (!Convert.TryFromBase64String(encoded, bytes, out int written) || written != byteLength
            || !string.Equals(hash, ContentHashPrefix + Convert.ToHexStringLower(SHA256.HashData(bytes)), StringComparison.Ordinal))
        {
            CryptographicOperations.ZeroMemory(bytes);
            return false;
        }

        decoded = bytes;
        return true;
    }

    /// <summary>Checks the bounded transport media-type token grammar.</summary>
    internal static bool IsValidMediaType(string? value)
        => value is { Length: <= 128 } && MediaTypePattern().IsMatch(value);

    /// <summary>Checks the content hash reference grammar for staged evidence.</summary>
    internal static bool IsValidHashReference(string? value)
        => value is not null && ContentHashReferencePattern().IsMatch(value);

    private static bool IsValidNormalizedPath(string? normalizedPath)
    {
        if (string.IsNullOrWhiteSpace(normalizedPath) || normalizedPath.Length > MaxNormalizedPathLength)
        {
            return false;
        }

        if (!string.Equals(normalizedPath, normalizedPath.Normalize(NormalizationForm.FormC), StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in normalizedPath)
        {
            if (char.IsControl(c) || IsInvisibleFormatChar(c) || c > 0x7F)
            {
                return false;
            }
        }

        if (normalizedPath.Contains('\\', StringComparison.Ordinal)
            || normalizedPath.StartsWith("/", StringComparison.Ordinal)
            || DriveRootPattern().IsMatch(normalizedPath)
            || DevicePathPattern().IsMatch(normalizedPath)
            || PercentEncodedDotPattern().IsMatch(normalizedPath))
        {
            return false;
        }

        foreach (string segment in normalizedPath.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or ".." || segment.Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string platformBaseName = segment;
            int extensionSeparator = segment.IndexOf('.', StringComparison.Ordinal);
            if (extensionSeparator > 0)
            {
                platformBaseName = segment[..extensionSeparator];
            }

            if (segment.EndsWith(' ') || segment.EndsWith('.')
                || platformBaseName.EndsWith(' ') || platformBaseName.EndsWith('.')
                || ReservedWindowsBaseNamePattern().IsMatch(segment))
            {
                return false;
            }
        }

        return AllowedPathPattern().IsMatch(normalizedPath);
    }

    private static bool IsValidDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > MaxDisplayNameLength)
        {
            return false;
        }

        if (!string.Equals(displayName, displayName.Normalize(NormalizationForm.FormC), StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in displayName)
        {
            if (char.IsControl(c) || IsInvisibleFormatChar(c))
            {
                return false;
            }
        }

        return !displayName.Contains('/', StringComparison.Ordinal)
            && !displayName.Contains('\\', StringComparison.Ordinal);
    }

    private static bool IsInvisibleFormatChar(char c)
        => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format
            || c == '\u200B'
            || c == '\u200C'
            || c == '\u200D'
            || c == '\uFEFF';

    [GeneratedRegex("\\A[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*/[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex MediaTypePattern();

    [GeneratedRegex("\\Ahashref_[A-Za-z0-9]{32,96}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ContentHashReferencePattern();

    [GeneratedRegex("\\A[A-Za-z0-9._/-]+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedPathPattern();

    [GeneratedRegex("^[A-Za-z]:/", RegexOptions.CultureInvariant)]
    private static partial Regex DriveRootPattern();

    [GeneratedRegex("^(?://|/\\\\|\\\\\\\\|\\\\\\?|\\\\\\.)", RegexOptions.CultureInvariant)]
    private static partial Regex DevicePathPattern();

    [GeneratedRegex(@"\A(?:CON|NUL|PRN|AUX|COM[1-9]|LPT[1-9])(?:\..*)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedWindowsBaseNamePattern();

    [GeneratedRegex("%(?:2e|2E)(?:%(?:2e|2E))?", RegexOptions.CultureInvariant)]
    private static partial Regex PercentEncodedDotPattern();
}

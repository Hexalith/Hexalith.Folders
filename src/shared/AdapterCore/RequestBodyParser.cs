using System.Text;

using Hexalith.Folders.Client;

using Newtonsoft.Json;

namespace Hexalith.Folders.AdapterCore;

/// <summary>Deserializes adapter request bodies with the SDK serializer's defaults.</summary>
internal static class RequestBodyParser
{
    /// <summary>Reads JSON, default-constructing omitted or JSON-null bodies.</summary>
    public static T Read<T>(string? json)
        where T : new()
    {
        ValidateSize(json);
        return string.IsNullOrWhiteSpace(json) ? new T() : JsonConvert.DeserializeObject<T>(json) ?? new T();
    }

    /// <summary>Rejects oversized JSON before trimming, parsing, or allocating its UTF-8 bytes.</summary>
    internal static void ValidateSize(string? value)
    {
        if (value is not null && (value.Length > MaximumBytes || Encoding.UTF8.GetByteCount(value) > MaximumBytes))
        {
            throw new FoldersTransportLimitException(isRequest: true);
        }
    }

    /// <summary>Maximum UTF-8 bytes in a metadata request.</summary>
    internal const int MaximumBytes = 65_536;
}

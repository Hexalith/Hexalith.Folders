using System.Text.Json;

using Hexalith.Folders.Domain.SensitiveDiagnostics;

namespace Hexalith.Folders.Queries.OpsConsole;

/// <summary>
/// Explicit count and serialized payload-size bounds for metadata-only ops-console diagnostic reads.
/// Mirrors the OpenAPI <c>maxItems: 32</c> limit on <c>fieldClassifications</c> and prevents
/// unbounded diagnostic views from crossing the query boundary.
/// </summary>
public static class OpsConsoleDiagnosticBounds
{
    /// <summary>Maximum number of field classification entries permitted on a diagnostic view.</summary>
    public const int MaxFieldClassifications = 32;

    /// <summary>Maximum serialized UTF-8 payload size in bytes permitted for a single diagnostic view.</summary>
    public const int MaxSerializedPayloadBytes = 16 * 1024;

    private static readonly JsonSerializerOptions SizingJsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Checks whether a diagnostic view satisfies the metadata-only classification count and payload-size bounds.
    /// </summary>
    /// <typeparam name="TView">The diagnostic view type.</typeparam>
    /// <param name="view">The view returned by the read model.</param>
    /// <param name="fieldClassifications">The field classifications carried by the view.</param>
    /// <returns><see langword="true"/> when within bounds; otherwise <see langword="false"/>.</returns>
    public static bool IsWithinBounds<TView>(
        TView view,
        IReadOnlyList<DiagnosticFieldClassificationView>? fieldClassifications)
        where TView : class
    {
        ArgumentNullException.ThrowIfNull(view);

        if (fieldClassifications is null
            || fieldClassifications.Count < 1
            || fieldClassifications.Count > MaxFieldClassifications)
        {
            return false;
        }

        byte[] serialized = JsonSerializer.SerializeToUtf8Bytes(view, SizingJsonOptions);
        if (serialized.Length > MaxSerializedPayloadBytes) return false;

        // Inspect values after JSON unescaping, without treating schema names as credentials.
        Utf8JsonReader reader = new(serialized);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.String
                && ConvergedSensitiveValueFilter.ContainsDisclosureLeak(reader.GetString()))
            {
                return false;
            }
        }

        return true;
    }
}

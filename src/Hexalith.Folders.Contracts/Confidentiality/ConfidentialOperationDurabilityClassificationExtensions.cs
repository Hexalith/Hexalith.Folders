namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Maps <see cref="ConfidentialOperationDurabilityClassification"/> values to and from their
/// canonical PD8 wire tokens using ordinal comparisons.
/// </summary>
public static class ConfidentialOperationDurabilityClassificationExtensions
{
    /// <summary>
    /// Canonical PD8 wire token for <see cref="ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable"/>.
    /// </summary>
    public const string OpaqueHandleRestartableWireValue = "opaque-handle-restartable";

    /// <summary>
    /// Canonical PD8 wire token for <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/>.
    /// </summary>
    public const string CleartextRequiredWireValue = "cleartext-required";

    /// <summary>
    /// Converts a durability classification to its canonical PD8 wire token.
    /// </summary>
    /// <param name="classification">The durability classification to convert.</param>
    /// <returns>The canonical PD8 wire token.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="classification"/> is not a defined enum member.
    /// </exception>
    public static string ToWireValue(this ConfidentialOperationDurabilityClassification classification)
        => classification switch
        {
            ConfidentialOperationDurabilityClassification.CleartextRequired => CleartextRequiredWireValue,
            ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable => OpaqueHandleRestartableWireValue,
            _ => throw new ArgumentOutOfRangeException(
                nameof(classification),
                classification,
                "Unknown confidential operation durability classification."),
        };

    /// <summary>
    /// Parses a canonical PD8 durability classification wire token using exact ordinal matching.
    /// </summary>
    /// <param name="value">The wire token to parse.</param>
    /// <param name="classification">
    /// The parsed classification on success; defaults fail-closed to
    /// <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/> on failure.
    /// </param>
    /// <returns><see langword="true"/> when <paramref name="value"/> matches a canonical wire token; otherwise <see langword="false"/>.</returns>
    public static bool TryParseWireValue(
        string? value,
        out ConfidentialOperationDurabilityClassification classification)
    {
        if (string.Equals(value, OpaqueHandleRestartableWireValue, StringComparison.Ordinal))
        {
            classification = ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable;
            return true;
        }

        if (string.Equals(value, CleartextRequiredWireValue, StringComparison.Ordinal))
        {
            classification = ConfidentialOperationDurabilityClassification.CleartextRequired;
            return true;
        }

        classification = ConfidentialOperationDurabilityClassification.CleartextRequired;
        return false;
    }
}

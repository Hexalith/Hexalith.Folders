using System.Collections.Frozen;

namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Immutable tenant-scoped snapshot of configured confidential operational field policy.
/// Missing or invalid configuration fails closed without echoing raw configuration values.
/// </summary>
public sealed record ConfidentialOperationPolicySnapshot
{
    /// <summary>
    /// Canonical protection mode indicating no deployment-wide confidential override is active.
    /// </summary>
    public const string NonConfidentialProtectionMode = "non_confidential";

    /// <summary>
    /// Canonical protection mode indicating confidential cleartext protection is active.
    /// </summary>
    public const string ConfidentialCleartextRequiredProtectionMode = "confidential_cleartext_required";

    /// <summary>
    /// Metadata-only protection mode token assigned when configuration fails validation.
    /// </summary>
    public const string InvalidConfigurationProtectionMode = "invalid_configuration";

    private static readonly FrozenSet<string> EmptyFields = FrozenSet<string>.Empty;
    private static readonly FrozenSet<string> AllCanonicalFields =
        ConfidentialOperationalFieldCatalog.CanonicalFieldIds.ToFrozenSet(StringComparer.Ordinal);

    private ConfidentialOperationPolicySnapshot(
        string tenantId,
        bool isPolicyValid,
        string protectionMode,
        FrozenSet<string> confidentialFields,
        string? defaultProviderFamily,
        string? failureReasonCode)
    {
        TenantId = tenantId;
        IsPolicyValid = isPolicyValid;
        ProtectionMode = protectionMode;
        ConfidentialFields = confidentialFields;
        DefaultProviderFamily = defaultProviderFamily;
        FailureReasonCode = failureReasonCode;
    }

    /// <summary>Gets the authoritative managed tenant identifier for this snapshot.</summary>
    public string TenantId { get; }

    /// <summary>Gets a value indicating whether the configured policy parsed and validated cleanly.</summary>
    public bool IsPolicyValid { get; }

    /// <summary>Gets the resolved protection mode token.</summary>
    public string ProtectionMode { get; }

    /// <summary>Gets the ordinal set of canonical operational field identifiers classified confidential for this tenant.</summary>
    public IReadOnlySet<string> ConfidentialFields { get; }

    /// <summary>Gets the optional normalized default provider family configured for capability evaluation.</summary>
    public string? DefaultProviderFamily { get; }

    /// <summary>Gets the metadata-only failure reason code when <see cref="IsPolicyValid"/> is <see langword="false"/>.</summary>
    public string? FailureReasonCode { get; }

    /// <summary>
    /// Gets a value indicating whether confidential capability enforcement is active for this tenant.
    /// Invalid configuration always fails closed as active.
    /// </summary>
    public bool IsConfidentialModeActive
        => !IsPolicyValid
            || ConfidentialFields.Count > 0
            || !string.Equals(ProtectionMode, NonConfidentialProtectionMode, StringComparison.Ordinal);

    /// <summary>
    /// Determines whether the specified canonical operational field is confidential under this snapshot.
    /// Invalid policy snapshots fail closed and treat every field as confidential.
    /// </summary>
    /// <param name="fieldId">The canonical field identifier to test.</param>
    /// <returns><see langword="true"/> when confidential enforcement applies to <paramref name="fieldId"/>; otherwise <see langword="false"/>.</returns>
    public bool IsFieldConfidential(string fieldId)
        => !IsPolicyValid || (!string.IsNullOrEmpty(fieldId) && ConfidentialFields.Contains(fieldId));

    /// <summary>
    /// Creates a valid non-confidential policy snapshot with no confidential operational fields active.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="defaultProviderFamily">Optional normalized provider family identifier.</param>
    /// <returns>A valid non-confidential policy snapshot.</returns>
    public static ConfidentialOperationPolicySnapshot NonConfidential(
        string tenantId,
        string? defaultProviderFamily = null)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            throw new ArgumentException("Authoritative tenant identifier is required.", nameof(tenantId));
        }

        return new(
            tenantId,
            isPolicyValid: true,
            NonConfidentialProtectionMode,
            EmptyFields,
            defaultProviderFamily,
            failureReasonCode: null);
    }

    /// <summary>
    /// Creates a valid policy snapshot marking all four canonical C9 operational fields as confidential.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="defaultProviderFamily">Optional normalized provider family identifier.</param>
    /// <returns>A policy snapshot with all canonical operational fields classified confidential.</returns>
    public static ConfidentialOperationPolicySnapshot AllFieldsConfidential(
        string tenantId,
        string? defaultProviderFamily = null)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            throw new ArgumentException("Authoritative tenant identifier is required.", nameof(tenantId));
        }

        return new(
            tenantId,
            isPolicyValid: true,
            ConfidentialCleartextRequiredProtectionMode,
            AllCanonicalFields,
            defaultProviderFamily,
            failureReasonCode: null);
    }

    /// <summary>
    /// Creates a valid policy snapshot with an explicit set of canonical confidential operational fields.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="confidentialFields">The canonical field identifiers classified confidential for the tenant.</param>
    /// <param name="defaultProviderFamily">Optional normalized provider family identifier.</param>
    /// <returns>A validated tenant policy snapshot.</returns>
    /// <exception cref="ArgumentException">Thrown when any supplied field identifier is not in <see cref="ConfidentialOperationalFieldCatalog"/>.</exception>
    public static ConfidentialOperationPolicySnapshot WithConfidentialFields(
        string tenantId,
        IEnumerable<string> confidentialFields,
        string? defaultProviderFamily = null)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            throw new ArgumentException("Authoritative tenant identifier is required.", nameof(tenantId));
        }

        ArgumentNullException.ThrowIfNull(confidentialFields);

        HashSet<string> validated = new(StringComparer.Ordinal);
        foreach (string fieldId in confidentialFields)
        {
            if (!ConfidentialOperationalFieldCatalog.IsCanonicalFieldId(fieldId))
            {
                throw new ArgumentException(
                    "Confidential field list contains an unrecognized operational field identifier.",
                    nameof(confidentialFields));
            }

            _ = validated.Add(fieldId);
        }

        if (validated.Count == 0)
        {
            return NonConfidential(tenantId, defaultProviderFamily);
        }

        return new(
            tenantId,
            isPolicyValid: true,
            ConfidentialCleartextRequiredProtectionMode,
            validated.ToFrozenSet(StringComparer.Ordinal),
            defaultProviderFamily,
            failureReasonCode: null);
    }

    /// <summary>
    /// Creates a fail-closed policy snapshot for invalid or malformed confidential policy configuration.
    /// </summary>
    /// <param name="tenantId">The tenant identifier (or safe placeholder when unavailable).</param>
    /// <param name="failureReasonCode">The metadata-only failure reason code.</param>
    /// <returns>A fail-closed invalid policy snapshot.</returns>
    public static ConfidentialOperationPolicySnapshot InvalidConfiguration(
        string? tenantId,
        string failureReasonCode = "invalid_confidential_policy_configuration")
    {
        string safeTenant = string.IsNullOrWhiteSpace(tenantId) ? "unknown_tenant" : tenantId;
        string safeReason = string.IsNullOrWhiteSpace(failureReasonCode)
            ? "invalid_confidential_policy_configuration"
            : failureReasonCode;

        return new(
            safeTenant,
            isPolicyValid: false,
            InvalidConfigurationProtectionMode,
            AllCanonicalFields,
            defaultProviderFamily: null,
            failureReasonCode: safeReason);
    }

    /// <summary>
    /// Returns a metadata-only diagnostic representation without exposing raw configuration values.
    /// </summary>
    /// <returns>A safe metadata-only label.</returns>
    public override string ToString()
        => $"{nameof(ConfidentialOperationPolicySnapshot)}(Valid={IsPolicyValid}, Mode={ProtectionMode}, FieldCount={ConfidentialFields.Count})";
}

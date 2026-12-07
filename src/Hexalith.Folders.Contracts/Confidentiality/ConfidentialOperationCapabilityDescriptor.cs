namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Describes the PD8 durability classification for one <c>(providerFamily, operationId, fieldId)</c>
/// tuple together with remote opaque-handle proof and D-8 local persistence evidence.
/// </summary>
public sealed record ConfidentialOperationCapabilityDescriptor
{
    /// <summary>
    /// Reason code emitted when both remote opaque-handle proof and zero local cleartext persistence are verified.
    /// </summary>
    public const string ProvenOpaqueHandleReasonCode = "proven_opaque_handle_zero_local_persistence";

    /// <summary>
    /// Reason code emitted when any local D-8 persistence surface requires cleartext.
    /// </summary>
    public const string LocalCleartextPersistenceReasonCode = "local_cleartext_persistence_required";

    /// <summary>
    /// Reason code emitted when no proven opaque provider handle exists for the operation and field.
    /// </summary>
    public const string UnprovenOpaqueHandleReasonCode = "unproven_opaque_provider_handle";

    /// <summary>
    /// Reason code emitted when the provider family, operation, or field is unrecognized and fails closed.
    /// </summary>
    public const string UnknownTupleReasonCode = "unknown_provider_operation_or_field";

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfidentialOperationCapabilityDescriptor"/> record.
    /// </summary>
    /// <param name="providerFamily">The canonical provider family identifier.</param>
    /// <param name="operationId">The canonical provider operation identifier.</param>
    /// <param name="fieldId">The canonical C9 operational field identifier.</param>
    /// <param name="classification">The PD8 durability classification.</param>
    /// <param name="hasProvenOpaqueProviderHandle">Whether the provider supplies a proven opaque restartable handle.</param>
    /// <param name="localPersistenceCheck">The D-8 local persistence check evidence.</param>
    /// <param name="reasonCode">The metadata-only classification reason code.</param>
    /// <exception cref="ArgumentException">
    /// Thrown when an identifier is null or whitespace, or when
    /// <see cref="ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable"/> is requested
    /// without both a proven opaque provider handle and zero local cleartext persistence.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="classification"/> is not a defined enum value.
    /// </exception>
    public ConfidentialOperationCapabilityDescriptor(
        string providerFamily,
        string operationId,
        string fieldId,
        ConfidentialOperationDurabilityClassification classification,
        bool hasProvenOpaqueProviderHandle,
        ConfidentialOperationLocalPersistenceCheck localPersistenceCheck,
        string reasonCode)
    {
        if (string.IsNullOrWhiteSpace(providerFamily))
        {
            throw new ArgumentException("Provider family identifier is required.", nameof(providerFamily));
        }

        if (string.IsNullOrWhiteSpace(operationId))
        {
            throw new ArgumentException("Provider operation identifier is required.", nameof(operationId));
        }

        if (string.IsNullOrWhiteSpace(fieldId))
        {
            throw new ArgumentException("Confidential operational field identifier is required.", nameof(fieldId));
        }

        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            throw new ArgumentException("Classification reason code is required.", nameof(reasonCode));
        }

        ArgumentNullException.ThrowIfNull(localPersistenceCheck);

        if (!Enum.IsDefined(classification))
        {
            throw new ArgumentOutOfRangeException(
                nameof(classification),
                classification,
                "Unknown confidential operation durability classification.");
        }

        if (classification == ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable)
        {
            if (!hasProvenOpaqueProviderHandle)
            {
                throw new ArgumentException(
                    "Opaque-handle-restartable classification requires a proven opaque provider handle.",
                    nameof(hasProvenOpaqueProviderHandle));
            }

            if (localPersistenceCheck.RequiresLocalCleartextPersistence)
            {
                throw new ArgumentException(
                    "Opaque-handle-restartable classification requires zero local cleartext persistence.",
                    nameof(localPersistenceCheck));
            }
        }

        ProviderFamily = providerFamily;
        OperationId = operationId;
        FieldId = fieldId;
        Classification = classification;
        HasProvenOpaqueProviderHandle = hasProvenOpaqueProviderHandle;
        LocalPersistenceCheck = localPersistenceCheck;
        ReasonCode = reasonCode;
    }

    /// <summary>Gets the canonical provider family identifier.</summary>
    public string ProviderFamily { get; }

    /// <summary>Gets the canonical provider operation identifier.</summary>
    public string OperationId { get; }

    /// <summary>Gets the canonical C9 operational field identifier.</summary>
    public string FieldId { get; }

    /// <summary>Gets the PD8 durability classification.</summary>
    public ConfidentialOperationDurabilityClassification Classification { get; }

    /// <summary>Gets a value indicating whether the provider supplies a proven opaque restartable handle.</summary>
    public bool HasProvenOpaqueProviderHandle { get; }

    /// <summary>Gets the D-8 local persistence check evidence.</summary>
    public ConfidentialOperationLocalPersistenceCheck LocalPersistenceCheck { get; }

    /// <summary>Gets the metadata-only classification reason code.</summary>
    public string ReasonCode { get; }

    /// <summary>
    /// Creates a fail-closed capability descriptor from remote opaque-handle proof and local persistence evidence.
    /// </summary>
    /// <param name="providerFamily">The canonical provider family identifier.</param>
    /// <param name="operationId">The canonical provider operation identifier.</param>
    /// <param name="fieldId">The canonical C9 operational field identifier.</param>
    /// <param name="hasProvenOpaqueProviderHandle">Whether the provider supplies a proven opaque restartable handle.</param>
    /// <param name="localPersistenceCheck">The D-8 local persistence check evidence.</param>
    /// <param name="reasonCode">Optional metadata-only reason code override.</param>
    /// <returns>
    /// A descriptor classified as <see cref="ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable"/>
    /// only when both <paramref name="hasProvenOpaqueProviderHandle"/> is <see langword="true"/> and
    /// <paramref name="localPersistenceCheck"/> verifies zero local cleartext persistence; otherwise
    /// <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/>.
    /// </returns>
    public static ConfidentialOperationCapabilityDescriptor Create(
        string providerFamily,
        string operationId,
        string fieldId,
        bool hasProvenOpaqueProviderHandle,
        ConfidentialOperationLocalPersistenceCheck localPersistenceCheck,
        string? reasonCode = null)
    {
        ArgumentNullException.ThrowIfNull(localPersistenceCheck);

        bool restartable = hasProvenOpaqueProviderHandle && localPersistenceCheck.HasZeroLocalCleartextPersistence;
        ConfidentialOperationDurabilityClassification classification = restartable
            ? ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable
            : ConfidentialOperationDurabilityClassification.CleartextRequired;

        string effectiveReason = !string.IsNullOrWhiteSpace(reasonCode)
            ? reasonCode
            : restartable
                ? ProvenOpaqueHandleReasonCode
                : localPersistenceCheck.RequiresLocalCleartextPersistence
                    ? LocalCleartextPersistenceReasonCode
                    : UnprovenOpaqueHandleReasonCode;

        return new(
            providerFamily,
            operationId,
            fieldId,
            classification,
            hasProvenOpaqueProviderHandle,
            localPersistenceCheck,
            effectiveReason);
    }

    /// <summary>
    /// Constructs a proven <see cref="ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable"/>
    /// descriptor, throwing <see cref="ArgumentException"/> if any local persistence surface is enabled.
    /// </summary>
    /// <param name="providerFamily">The canonical provider family identifier.</param>
    /// <param name="operationId">The canonical provider operation identifier.</param>
    /// <param name="fieldId">The canonical C9 operational field identifier.</param>
    /// <param name="localPersistenceCheck">The verified D-8 local persistence check (all flags must be <see langword="false"/>).</param>
    /// <param name="reasonCode">Optional metadata-only reason code.</param>
    /// <returns>An <see cref="ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable"/> descriptor.</returns>
    public static ConfidentialOperationCapabilityDescriptor OpaqueHandleRestartable(
        string providerFamily,
        string operationId,
        string fieldId,
        ConfidentialOperationLocalPersistenceCheck localPersistenceCheck,
        string reasonCode = ProvenOpaqueHandleReasonCode)
        => new(
            providerFamily,
            operationId,
            fieldId,
            ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable,
            hasProvenOpaqueProviderHandle: true,
            localPersistenceCheck,
            reasonCode);

    /// <summary>
    /// Constructs a <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/> descriptor.
    /// </summary>
    /// <param name="providerFamily">The canonical provider family identifier.</param>
    /// <param name="operationId">The canonical provider operation identifier.</param>
    /// <param name="fieldId">The canonical C9 operational field identifier.</param>
    /// <param name="hasProvenOpaqueProviderHandle">Whether a remote opaque handle was proven despite local persistence.</param>
    /// <param name="localPersistenceCheck">The D-8 local persistence check evidence.</param>
    /// <param name="reasonCode">Optional metadata-only reason code.</param>
    /// <returns>A <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/> descriptor.</returns>
    public static ConfidentialOperationCapabilityDescriptor CleartextRequired(
        string providerFamily,
        string operationId,
        string fieldId,
        bool hasProvenOpaqueProviderHandle,
        ConfidentialOperationLocalPersistenceCheck localPersistenceCheck,
        string? reasonCode = null)
    {
        ArgumentNullException.ThrowIfNull(localPersistenceCheck);

        string effectiveReason = !string.IsNullOrWhiteSpace(reasonCode)
            ? reasonCode
            : localPersistenceCheck.RequiresLocalCleartextPersistence
                ? LocalCleartextPersistenceReasonCode
                : UnprovenOpaqueHandleReasonCode;

        return new(
            providerFamily,
            operationId,
            fieldId,
            ConfidentialOperationDurabilityClassification.CleartextRequired,
            hasProvenOpaqueProviderHandle,
            localPersistenceCheck,
            effectiveReason);
    }

    /// <summary>
    /// Returns a metadata-only diagnostic label.
    /// </summary>
    /// <returns>A safe label containing only canonical classification tokens.</returns>
    public override string ToString()
        => $"{nameof(ConfidentialOperationCapabilityDescriptor)}({ProviderFamily}/{OperationId}/{FieldId}={Classification.ToWireValue()})";
}

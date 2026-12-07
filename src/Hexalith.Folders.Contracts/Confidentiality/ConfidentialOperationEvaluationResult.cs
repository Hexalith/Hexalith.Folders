namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Captures the pre-admission capability evaluation decision for a mutating command under a tenant's
/// confidential operational policy.
/// </summary>
public sealed record ConfidentialOperationEvaluationResult
{
    /// <summary>Reason code emitted when no confidential fields apply to the evaluated command.</summary>
    public const string NonConfidentialOperationReasonCode = "non_confidential_operation";

    /// <summary>Reason code emitted when all confidential fields are proven opaque-handle-restartable.</summary>
    public const string OpaqueHandleRestartableReasonCode = "opaque_handle_restartable";

    /// <summary>Reason code emitted when one or more confidential fields require recoverable cleartext.</summary>
    public const string ConfidentialOperationNotDurableReasonCode = "confidential_operation_not_durable";

    private ConfidentialOperationEvaluationResult(
        bool isAdmitted,
        bool requiresConfidentialEnforcement,
        ConfidentialOperationDurabilityClassification effectiveClassification,
        string reasonCode,
        IReadOnlyList<ConfidentialOperationCapabilityDescriptor> evaluatedDescriptors,
        IReadOnlyList<ConfidentialOperationCapabilityDescriptor> blockingDescriptors)
    {
        IsAdmitted = isAdmitted;
        RequiresConfidentialEnforcement = requiresConfidentialEnforcement;
        EffectiveClassification = effectiveClassification;
        ReasonCode = reasonCode;
        EvaluatedDescriptors = evaluatedDescriptors;
        BlockingDescriptors = blockingDescriptors;
    }

    /// <summary>Gets a value indicating whether the operation may proceed to EventStore admission.</summary>
    public bool IsAdmitted { get; }

    /// <summary>Gets a value indicating whether confidential capability enforcement applied to the command.</summary>
    public bool RequiresConfidentialEnforcement { get; }

    /// <summary>Gets the effective PD8 durability classification for the evaluated command.</summary>
    public ConfidentialOperationDurabilityClassification EffectiveClassification { get; }

    /// <summary>Gets the metadata-only evaluation reason code.</summary>
    public string ReasonCode { get; }

    /// <summary>Gets all evaluated capability descriptors for the command's confidential fields.</summary>
    public IReadOnlyList<ConfidentialOperationCapabilityDescriptor> EvaluatedDescriptors { get; }

    /// <summary>Gets the subset of capability descriptors classified as <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/>.</summary>
    public IReadOnlyList<ConfidentialOperationCapabilityDescriptor> BlockingDescriptors { get; }

    /// <summary>
    /// Creates an admitted result for an operation unaffected by confidential overrides.
    /// </summary>
    /// <returns>An admitted non-confidential evaluation result.</returns>
    public static ConfidentialOperationEvaluationResult AdmittedNonConfidential()
        => new(
            isAdmitted: true,
            requiresConfidentialEnforcement: false,
            ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable,
            NonConfidentialOperationReasonCode,
            [],
            []);

    /// <summary>
    /// Creates an admitted result for a confidential operation whose evaluated fields are all
    /// proven <see cref="ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable"/>.
    /// </summary>
    /// <param name="evaluatedDescriptors">The verified opaque-handle-restartable descriptors.</param>
    /// <returns>An admitted confidential evaluation result.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="evaluatedDescriptors"/> is empty or contains any non-restartable descriptor.
    /// </exception>
    public static ConfidentialOperationEvaluationResult AdmittedOpaqueHandle(
        IReadOnlyList<ConfidentialOperationCapabilityDescriptor> evaluatedDescriptors)
    {
        ArgumentNullException.ThrowIfNull(evaluatedDescriptors);
        if (evaluatedDescriptors.Count == 0)
        {
            throw new ArgumentException(
                "At least one verified capability descriptor is required for confidential admission.",
                nameof(evaluatedDescriptors));
        }

        foreach (ConfidentialOperationCapabilityDescriptor descriptor in evaluatedDescriptors)
        {
            if (descriptor is null
                || descriptor.Classification != ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable
                || !descriptor.HasProvenOpaqueProviderHandle
                || descriptor.LocalPersistenceCheck.RequiresLocalCleartextPersistence)
            {
                throw new ArgumentException(
                    "All evaluated descriptors must be proven opaque-handle-restartable with zero local persistence.",
                    nameof(evaluatedDescriptors));
            }
        }

        return new(
            isAdmitted: true,
            requiresConfidentialEnforcement: true,
            ConfidentialOperationDurabilityClassification.OpaqueHandleRestartable,
            OpaqueHandleRestartableReasonCode,
            evaluatedDescriptors.ToArray(),
            []);
    }

    /// <summary>
    /// Creates a fail-closed rejected result for an operation that cannot execute durably under PD8.
    /// </summary>
    /// <param name="reasonCode">The metadata-only rejection reason code.</param>
    /// <param name="evaluatedDescriptors">All evaluated capability descriptors.</param>
    /// <param name="blockingDescriptors">The blocking <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/> descriptors.</param>
    /// <returns>A rejected evaluation result.</returns>
    public static ConfidentialOperationEvaluationResult Rejected(
        string reasonCode,
        IReadOnlyList<ConfidentialOperationCapabilityDescriptor> evaluatedDescriptors,
        IReadOnlyList<ConfidentialOperationCapabilityDescriptor> blockingDescriptors)
    {
        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            throw new ArgumentException("Rejection reason code is required.", nameof(reasonCode));
        }

        ArgumentNullException.ThrowIfNull(evaluatedDescriptors);
        ArgumentNullException.ThrowIfNull(blockingDescriptors);

        return new(
            isAdmitted: false,
            requiresConfidentialEnforcement: true,
            ConfidentialOperationDurabilityClassification.CleartextRequired,
            reasonCode,
            evaluatedDescriptors.ToArray(),
            blockingDescriptors.ToArray());
    }

    /// <summary>
    /// Returns a metadata-only diagnostic representation.
    /// </summary>
    /// <returns>A safe summary of the evaluation decision.</returns>
    public override string ToString()
        => $"{nameof(ConfidentialOperationEvaluationResult)}(Admitted={IsAdmitted}, Reason={ReasonCode}, Blocking={BlockingDescriptors.Count})";
}

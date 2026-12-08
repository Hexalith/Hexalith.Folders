namespace Hexalith.Folders.Contracts.Confidentiality;

/// <summary>
/// Classifies provider operations and mutating commands against PD8 durability requirements,
/// combining remote opaque-handle proof with D-8 local persistence checks and failing closed to
/// <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/>.
/// </summary>
public interface IConfidentialOperationCapabilityClassifier
{
    /// <summary>
    /// Classifies a single <c>(providerFamily, operationId, fieldId)</c> tuple, failing closed to
    /// <see cref="ConfidentialOperationDurabilityClassification.CleartextRequired"/> on any unknown,
    /// unverified, or locally-persisted combination.
    /// </summary>
    /// <param name="providerFamily">The provider family identifier (for example <c>github</c> or <c>forgejo</c>).</param>
    /// <param name="operationId">The provider operation identifier.</param>
    /// <param name="fieldId">The C9 confidential operational field identifier.</param>
    /// <returns>The fail-closed capability descriptor.</returns>
    ConfidentialOperationCapabilityDescriptor Classify(
        string? providerFamily,
        string? operationId,
        string? fieldId);

    /// <summary>
    /// Classifies every supplied field for a provider operation in deterministic ordinal order.
    /// </summary>
    /// <param name="providerFamily">The provider family identifier.</param>
    /// <param name="operationId">The provider operation identifier.</param>
    /// <param name="fieldIds">The confidential operational field identifiers to evaluate.</param>
    /// <returns>The ordered list of capability descriptors.</returns>
    IReadOnlyList<ConfidentialOperationCapabilityDescriptor> ClassifyOperation(
        string? providerFamily,
        string? operationId,
        IEnumerable<string> fieldIds);

    /// <summary>
    /// Resolves the provider operation and operational fields required by a mutating command type.
    /// </summary>
    /// <param name="commandType">The canonical command type or endpoint operation name.</param>
    /// <param name="operationId">The canonical provider operation identifier when provider-backed.</param>
    /// <param name="operationalFieldIds">The C9 operational field identifiers touched by the command.</param>
    /// <returns><see langword="true"/> when <paramref name="commandType"/> is a provider-backed operation; otherwise <see langword="false"/>.</returns>
    bool TryGetCommandRequirements(
        string commandType,
        out string operationId,
        out IReadOnlyList<string> operationalFieldIds);

    /// <summary>
    /// Evaluates whether a mutating command may proceed to EventStore admission under the supplied
    /// tenant confidential policy snapshot.
    /// </summary>
    /// <param name="commandType">The canonical command type or endpoint operation name.</param>
    /// <param name="policy">The tenant-scoped confidential operational policy snapshot.</param>
    /// <param name="providerFamily">Optional provider family override; falls back to <see cref="ConfidentialOperationPolicySnapshot.DefaultProviderFamily"/>.</param>
    /// <returns>The pre-admission evaluation decision.</returns>
    ConfidentialOperationEvaluationResult EvaluateCommand(
        string commandType,
        ConfidentialOperationPolicySnapshot policy,
        string? providerFamily = null);
}

using Hexalith.EventStore.Contracts.Events;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Contracts.Confidentiality;
using Hexalith.Folders.EventStoreExtensions.Confidentiality;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Hexalith.Folders.Server.Confidentiality;

/// <summary>
/// Single EventStore event-write boundary coordinator enforced after authorization completes and before
/// EventStore command admission and inside <c>/process</c>. Evaluates PD8 capability classification,
/// replaces C9 confidential operational fields with immutable canonical <c>pd8_v1_</c> correlation tokens
/// (verifying already-tokenized inputs without double-tokenization), tracks lock/retry operational windows
/// in durable token-only alias storage, and guards emitted events before persistence.
/// </summary>
public sealed partial class ConfidentialEventWriteBoundary
{
    private readonly IConfidentialOperationPolicySource _policySource;
    private readonly ConfidentialOperationPreAdmissionGate _preAdmissionGate;
    private readonly ConfidentialTenantKeyRing _keyRing;
    private readonly IConfidentialAliasStore _aliasStore;
    private readonly ConfidentialAliasCorrelationService _correlationService;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ConfidentialEventWriteBoundary>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfidentialEventWriteBoundary"/> class.
    /// </summary>
    /// <param name="policySource">The tenant-scoped confidential policy source.</param>
    /// <param name="preAdmissionGate">The PD8 pre-admission capability gate.</param>
    /// <param name="keyRing">The isolated tenant-scoped 256-bit HMAC key ring.</param>
    /// <param name="aliasStore">The durable token-only alias and window store.</param>
    /// <param name="correlationService">The alias-safe correlation and promotion coordinator.</param>
    /// <param name="configuration">Configuration source used to lazily load configured tenant keys.</param>
    /// <param name="timeProvider">Deterministic UTC time provider.</param>
    /// <param name="logger">Optional metadata-only logger.</param>
    internal ConfidentialEventWriteBoundary(
        IConfidentialOperationPolicySource policySource,
        ConfidentialOperationPreAdmissionGate preAdmissionGate,
        ConfidentialTenantKeyRing keyRing,
        IConfidentialAliasStore aliasStore,
        ConfidentialAliasCorrelationService correlationService,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ILogger<ConfidentialEventWriteBoundary>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(policySource);
        ArgumentNullException.ThrowIfNull(preAdmissionGate);
        ArgumentNullException.ThrowIfNull(keyRing);
        ArgumentNullException.ThrowIfNull(aliasStore);
        ArgumentNullException.ThrowIfNull(correlationService);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _policySource = policySource;
        _preAdmissionGate = preAdmissionGate;
        _keyRing = keyRing;
        _aliasStore = aliasStore;
        _correlationService = correlationService;
        _configuration = configuration;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Resolves the authoritative confidential policy snapshot for <paramref name="tenantId"/>.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <returns>The resolved tenant policy snapshot.</returns>
    public ConfidentialOperationPolicySnapshot ResolvePolicy(string tenantId)
        => _policySource.ResolveForTenant(tenantId);

    /// <summary>
    /// Evaluates PD8 capability admission for a direct or gateway-routed <c>/process</c> command.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="commandType">The canonical Folders command type.</param>
    /// <param name="folderId">Optional target folder identifier.</param>
    /// <param name="providerBindingRef">Optional explicit provider binding reference.</param>
    /// <param name="correlationId">Optional correlation identifier.</param>
    /// <param name="workspaceFilePolicyProtectionMode">Optional OQ2 workspace file policy protection mode.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The capability evaluation result.</returns>
    public Task<ConfidentialOperationEvaluationResult> EvaluateProcessAdmissionAsync(
        string tenantId,
        string commandType,
        string? folderId,
        string? providerBindingRef,
        string? correlationId,
        string? workspaceFilePolicyProtectionMode = null,
        CancellationToken cancellationToken = default)
        => _preAdmissionGate.EvaluateForFolderAsync(
            tenantId,
            commandType,
            folderId,
            correlationId,
            providerBindingRef,
            workspaceFilePolicyProtectionMode,
            cancellationToken);

    /// <summary>
    /// Tokenizes a transient cleartext confidential field or verifies an already-tokenized canonical
    /// <c>pd8_v1_</c> token via <see cref="ConfidentialAliasCorrelationService.EvaluateCanonicalToken"/>
    /// to prevent double-tokenization. Fails closed with <see cref="ConfidentialDisclosureState.Withheld"/>
    /// on missing/expired/removed keys, ambiguity, collision, or invalid inputs.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical C9 field identifier.</param>
    /// <param name="inputValue">The transient cleartext value or existing canonical <c>pd8_v1_</c> token.</param>
    /// <param name="canonicalTokenValue">The canonical <c>pd8_v1_</c> token scalar on success.</param>
    /// <param name="outcome">The non-disclosing boundary outcome.</param>
    /// <returns><see langword="true"/> when a canonical token was safely resolved; otherwise <see langword="false"/>.</returns>
    public bool TryTokenizeOrVerifyField(
        string tenantId,
        string canonicalFieldId,
        string? inputValue,
        out string canonicalTokenValue,
        out ConfidentialEventWriteOutcome outcome)
    {
        canonicalTokenValue = string.Empty;

        if (string.IsNullOrWhiteSpace(tenantId)
            || string.Equals(tenantId.Trim(), "system", StringComparison.OrdinalIgnoreCase)
            || !ConfidentialOperationalFieldCatalog.IsCanonicalFieldId(canonicalFieldId)
            || string.IsNullOrWhiteSpace(inputValue))
        {
            outcome = FailClosed("confidential_input_invalid", canonicalFieldId);
            return false;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (!ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(_configuration, _keyRing, tenantId, now))
        {
            outcome = FailClosed("confidential_key_unavailable", canonicalFieldId);
            return false;
        }

        ConfidentialCorrelationResult correlationResult;
        try
        {
            if (ConfidentialCorrelationToken.TryParse(inputValue, out ConfidentialCorrelationToken? existingToken))
            {
                correlationResult = _correlationService.EvaluateCanonicalToken(
                    tenantId,
                    canonicalFieldId,
                    existingToken,
                    now);
            }
            else
            {
                correlationResult = _correlationService.CorrelateOrMint(
                    tenantId,
                    canonicalFieldId,
                    inputValue,
                    now);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger is not null)
            {
                LogBoundaryException(_logger, ex.GetType().FullName ?? ex.GetType().Name, canonicalFieldId);
            }

            outcome = FailClosed("confidential_tokenization_failed", canonicalFieldId);
            return false;
        }

        if (correlationResult.IsSuccess && correlationResult.CanonicalToken is not null)
        {
            canonicalTokenValue = correlationResult.CanonicalToken.Value;
            outcome = ConfidentialEventWriteOutcome.Tokenized(correlationResult.ActiveKeyAliasId);
            return true;
        }

        string reasonCode = MapCorrelationFailure(correlationResult.Status);
        outcome = FailClosed(reasonCode, canonicalFieldId);
        return false;
    }

    /// <summary>
    /// Tokenizes a list of confidential field values (for example branch-ref patterns), failing closed
    /// on the first invalid, expired, colliding, or ambiguous entry.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="canonicalFieldId">The canonical C9 field identifier.</param>
    /// <param name="values">The optional sequence of values to tokenize or verify.</param>
    /// <param name="tokenizedValues">The tokenized list on success.</param>
    /// <param name="outcome">The non-disclosing boundary outcome.</param>
    /// <returns><see langword="true"/> when all entries resolved safely; otherwise <see langword="false"/>.</returns>
    public bool TryTokenizeOrVerifyList(
        string tenantId,
        string canonicalFieldId,
        IReadOnlyList<string>? values,
        out IReadOnlyList<string>? tokenizedValues,
        out ConfidentialEventWriteOutcome outcome)
    {
        if (values is null)
        {
            tokenizedValues = null;
            outcome = ConfidentialEventWriteOutcome.PassThrough();
            return true;
        }

        List<string> results = new(values.Count);
        string? activeKeyAliasId = null;

        foreach (string item in values)
        {
            if (!TryTokenizeOrVerifyField(tenantId, canonicalFieldId, item, out string token, out ConfidentialEventWriteOutcome itemOutcome))
            {
                tokenizedValues = null;
                outcome = itemOutcome;
                return false;
            }

            activeKeyAliasId ??= itemOutcome.ActiveKeyAliasId;
            results.Add(token);
        }

        tokenizedValues = results;
        outcome = ConfidentialEventWriteOutcome.Tokenized(activeKeyAliasId);
        return true;
    }

    /// <summary>
    /// Guards all emitted domain events at the <c>/process</c> boundary before EventStore append.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="events">The candidate events emitted by the domain processor.</param>
    /// <param name="workspaceFilePolicyProtectionMode">Optional OQ2 workspace file policy protection mode to merge with tenant policy.</param>
    /// <returns>The fail-closed guard outcome.</returns>
    public ConfidentialEventWriteOutcome GuardEmittedEvents(
        string tenantId,
        IReadOnlyList<IEventPayload> events,
        string? workspaceFilePolicyProtectionMode = null)
    {
        ConfidentialOperationPolicySnapshot policy = ConfidentialOperationPreAdmissionGate.MergeWorkspaceFilePolicyProtectionMode(
            _policySource.ResolveForTenant(tenantId),
            workspaceFilePolicyProtectionMode);
        ConfidentialEventWriteOutcome outcome = ConfidentialEventWriteGuard.ValidateEmittedEvents(policy, events);
        if (!outcome.IsAllowed && _logger is not null)
        {
            LogBoundaryFailure(_logger, outcome.ReasonCode, "emitted_events", outcome.DisclosureState.ToWireValue());
        }

        return outcome;
    }

    /// <summary>
    /// Registers or closes operational lease and retry windows in the durable token-only alias store
    /// based on emitted lifecycle events for a confidential tenant.
    /// </summary>
    /// <param name="tenantId">The authoritative managed tenant identifier.</param>
    /// <param name="events">The accepted domain events.</param>
    /// <param name="workspaceFilePolicyProtectionMode">Optional OQ2 workspace file policy protection mode to merge with tenant policy.</param>
    /// <returns>
    /// <see langword="true"/> when required operational lease/retry windows were recorded or no confidential
    /// window registration was needed; <see langword="false"/> when opening a required window failed so the
    /// caller can fail closed before persisting events.
    /// </returns>
    public bool RecordOperationalWindows(
        string tenantId,
        IReadOnlyList<IEventPayload> events,
        string? workspaceFilePolicyProtectionMode = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0 || string.IsNullOrWhiteSpace(tenantId))
        {
            return true;
        }

        ConfidentialOperationPolicySnapshot policy = ConfidentialOperationPreAdmissionGate.MergeWorkspaceFilePolicyProtectionMode(
            _policySource.ResolveForTenant(tenantId),
            workspaceFilePolicyProtectionMode);
        if (!policy.IsPolicyValid || !policy.IsConfidentialModeActive)
        {
            return true;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        _ = ConfigurationConfidentialTenantKeyLoader.TryEnsureTenantLoaded(_configuration, _keyRing, tenantId, now);
        string? activeKeyAliasId = _keyRing.GetActiveKeyAliasId(tenantId, now);

        foreach (IEventPayload payload in events)
        {
            switch (payload)
            {
                case WorkspaceLockAcquired lockAcquired:
                    if (!TryOpenRequiredWindow(
                            tenantId,
                            activeKeyAliasId,
                            lockAcquired.LockId,
                            ConfidentialKeyWindowKind.Lease,
                            lockAcquired.AcquiredAt,
                            lockAcquired.ExpiresAt,
                            "workspace_lock_acquired"))
                    {
                        return false;
                    }

                    break;

                case WorkspaceLockReleased lockReleased:
                    TryCloseWindowAcrossLiveKeys(tenantId, lockReleased.LockId, ConfidentialKeyWindowKind.Lease, lockReleased.OccurredAt);
                    break;

                case WorkspaceNativeTaskChanged nativeTask when nativeTask.Operation is "acquire" or "renew":
                    if (!TryOpenRequiredWindow(
                            tenantId,
                            activeKeyAliasId,
                            nativeTask.LockId,
                            ConfidentialKeyWindowKind.Lease,
                            nativeTask.EffectiveAt,
                            nativeTask.ExpiresAt,
                            "workspace_native_lease"))
                    {
                        return false;
                    }

                    break;

                case WorkspaceNativeTaskChanged nativeTask when nativeTask.Operation is "release" or "complete":
                    TryCloseWindowAcrossLiveKeys(tenantId, nativeTask.LockId, ConfidentialKeyWindowKind.Lease, nativeTask.OccurredAt);
                    break;

                case WorkspaceCommitOutcomeUnknown commitUnknown:
                    if (!TryOpenRequiredWindow(
                            tenantId,
                            activeKeyAliasId,
                            commitUnknown.OperationId,
                            ConfidentialKeyWindowKind.Retry,
                            commitUnknown.OccurredAt,
                            expiresAt: null,
                            "workspace_commit_retry"))
                    {
                        return false;
                    }

                    break;

                case WorkspaceCommitSucceeded commitSucceeded:
                    TryCloseWindowAcrossLiveKeys(tenantId, commitSucceeded.OperationId, ConfidentialKeyWindowKind.Retry, commitSucceeded.OccurredAt);
                    break;

                case WorkspaceCommitFailed commitFailed:
                    TryCloseWindowAcrossLiveKeys(tenantId, commitFailed.OperationId, ConfidentialKeyWindowKind.Retry, commitFailed.OccurredAt);
                    break;
            }
        }

        return true;
    }

    /// <summary>
    /// Builds a fail-closed HTTP 422 Problem Details response with <c>details.visibility = "withheld"</c>
    /// and zero cleartext echoed.
    /// </summary>
    /// <param name="outcome">The rejected event-write outcome.</param>
    /// <param name="correlationId">The sanitized correlation identifier.</param>
    /// <param name="taskId">Optional task identifier.</param>
    /// <returns>A fail-closed Problem Details HTTP result.</returns>
    public static IResult ToWithheldProblem(
        ConfidentialEventWriteOutcome outcome,
        string? correlationId,
        string? taskId = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return FolderProblemDetailsFactory.ForConfidentialWithheld(
            outcome.ReasonCode,
            correlationId,
            taskId);
    }

    private bool TryOpenRequiredWindow(
        string tenantId,
        string? activeKeyAliasId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset openedAt,
        DateTimeOffset? expiresAt,
        string scope)
    {
        if (string.IsNullOrWhiteSpace(activeKeyAliasId))
        {
            if (_logger is not null)
            {
                LogBoundaryFailure(_logger, "confidential_key_unavailable", scope, ConfidentialDisclosureState.Withheld.ToWireValue());
            }

            return false;
        }

        try
        {
            _aliasStore.RegisterOpenWindow(tenantId, activeKeyAliasId, windowId, kind, openedAt, expiresAt);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger is not null)
            {
                LogBoundaryException(_logger, ex.GetType().FullName ?? ex.GetType().Name, scope);
            }

            return false;
        }
    }

    private void TryCloseWindowAcrossLiveKeys(
        string tenantId,
        string windowId,
        ConfidentialKeyWindowKind kind,
        DateTimeOffset closedAt)
    {
        if (string.IsNullOrWhiteSpace(windowId))
        {
            return;
        }

        try
        {
            (ConfidentialTenantKeyMaterial? activeKey, IReadOnlyList<ConfidentialTenantKeyMaterial> overlapKeys, _, _) =
                _keyRing.GetEvaluationSnapshot(tenantId, closedAt);

            if (activeKey is not null)
            {
                _ = _aliasStore.TryCloseWindow(tenantId, activeKey.KeyAliasId, windowId, kind, closedAt);
            }

            foreach (ConfidentialTenantKeyMaterial overlap in overlapKeys)
            {
                _ = _aliasStore.TryCloseWindow(tenantId, overlap.KeyAliasId, windowId, kind, closedAt);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger is not null)
            {
                LogBoundaryException(_logger, ex.GetType().FullName ?? ex.GetType().Name, "window_close");
            }
        }
    }

    private ConfidentialEventWriteOutcome FailClosed(string reasonCode, string fieldId)
    {
        ConfidentialEventWriteOutcome rejected = ConfidentialEventWriteOutcome.Rejected(reasonCode);
        if (_logger is not null)
        {
            LogBoundaryFailure(_logger, reasonCode, fieldId, rejected.DisclosureState.ToWireValue());
        }

        return rejected;
    }

    private static string MapCorrelationFailure(ConfidentialCorrelationStatus status)
        => status switch
        {
            ConfidentialCorrelationStatus.NoActiveKey => "confidential_key_unavailable",
            ConfidentialCorrelationStatus.AliasExpiredOrRemoved => "confidential_alias_expired_or_removed",
            ConfidentialCorrelationStatus.AmbiguousMatch => "confidential_correlation_ambiguous",
            ConfidentialCorrelationStatus.AliasCollision => "confidential_alias_collision",
            ConfidentialCorrelationStatus.IncompleteCoverage => "confidential_incomplete_coverage",
            _ => "confidential_tokenization_failed",
        };

    [LoggerMessage(
        EventId = 12741,
        Level = LogLevel.Warning,
        Message = "Confidential event-write boundary failed closed. ReasonCode={ReasonCode}; Scope={Scope}; Disclosure={Disclosure}.")]
    private static partial void LogBoundaryFailure(
        ILogger logger,
        string reasonCode,
        string scope,
        string disclosure);

    [LoggerMessage(
        EventId = 12742,
        Level = LogLevel.Warning,
        Message = "Confidential event-write boundary caught exception and failed closed. ExceptionType={ExceptionType}; Scope={Scope}.")]
    private static partial void LogBoundaryException(
        ILogger logger,
        string exceptionType,
        string scope);
}

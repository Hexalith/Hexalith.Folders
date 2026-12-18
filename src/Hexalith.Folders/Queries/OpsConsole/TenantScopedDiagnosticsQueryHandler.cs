using Hexalith.Folders.Domain.SensitiveDiagnostics;
using System.Text.RegularExpressions;

using Hexalith.Folders.Authorization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hexalith.Folders.Queries.OpsConsole;

/// <summary>
/// Reads the two tenant-scoped ops-console diagnostics (readiness, projection-freshness). These have no
/// folder/workspace selector, so authorization is tenant-access-before-observation (mirroring
/// <see cref="ProviderReadiness.GetProviderBindingQueryHandler"/>): authentication, reserved-tenant and
/// client-controlled-mismatch fail-closed, claim-transform evidence, then a bounded-stale diagnostic tenant
/// read. Metadata-only; a diagnostic owned by another tenant is indistinguishable from a missing one.
/// </summary>
public sealed partial class TenantScopedDiagnosticsQueryHandler(
    TenantAccessAuthorizer tenantAccessAuthorizer,
    IOpsConsoleDiagnosticsReadModel readModel,
    ILogger<TenantScopedDiagnosticsQueryHandler>? logger = null)
{
    /// <summary>Claim-transform action token required to read a tenant-scoped ops-console diagnostic.</summary>
    public const string ReadActionToken = "tenant-context-and-ops-console-diagnostic-read";

    private readonly TenantAccessAuthorizer _tenantAccessAuthorizer = tenantAccessAuthorizer ?? throw new ArgumentNullException(nameof(tenantAccessAuthorizer));
    private readonly IOpsConsoleDiagnosticsReadModel _readModel = readModel ?? throw new ArgumentNullException(nameof(readModel));
    private readonly ILogger<TenantScopedDiagnosticsQueryHandler> _logger = logger ?? NullLogger<TenantScopedDiagnosticsQueryHandler>.Instance;

    /// <summary>Reads readiness diagnostics for the authoritative tenant.</summary>
    public Task<OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView>> GetReadinessAsync(
        string? authoritativeTenantId,
        string? principalId,
        EventStoreClaimTransformEvidence claimTransformEvidence,
        string? correlationId,
        IReadOnlyDictionary<string, string?>? clientControlledTenantValues,
        CancellationToken cancellationToken = default)
        => GetReadinessAsync(authoritativeTenantId, principalId, claimTransformEvidence, correlationId,
            clientControlledTenantValues, clientControlledPrincipalValues: null, cancellationToken);

    /// <summary>Reads readiness diagnostics after comparing all supplied tenant and principal values.</summary>
    internal async Task<OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView>> GetReadinessAsync(
        string? authoritativeTenantId,
        string? principalId,
        EventStoreClaimTransformEvidence claimTransformEvidence,
        string? correlationId,
        IReadOnlyDictionary<string, string?>? clientControlledTenantValues,
        IReadOnlyDictionary<string, string?>? clientControlledPrincipalValues,
        CancellationToken cancellationToken)
    {
        (DiagnosticAuthorization authorization, string safeCorrelationId) = await AuthorizeAsync(
            authoritativeTenantId, principalId, claimTransformEvidence, correlationId, clientControlledTenantValues,
            clientControlledPrincipalValues, cancellationToken).ConfigureAwait(false);

        if (!authorization.Allowed)
        {
            return new OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView>(authorization.DeniedCode, null, safeCorrelationId);
        }

        ReadinessDiagnosticsView? view;
        try
        {
            view = await _readModel.GetReadinessAsync(authorization.ManagedTenantId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogReadModelFailure(_logger, ex.GetType().Name);
            return new OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView>(DiagnosticReadResultCode.ReadModelUnavailable, null, safeCorrelationId);
        }

        if (view is null || !string.Equals(view.ManagedTenantId, authorization.ManagedTenantId, StringComparison.Ordinal))
        {
            return new OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView>(DiagnosticReadResultCode.NotFoundSafe, null, safeCorrelationId);
        }

        if (!OpsConsoleDiagnosticBounds.IsWithinBounds(view, view.FieldClassifications))
        {
            LogBoundsExceeded(_logger, typeof(ReadinessDiagnosticsView).Name);
            return new OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView>(DiagnosticReadResultCode.ReadModelUnavailable, null, safeCorrelationId);
        }

        return new OpsConsoleDiagnosticReadResult<ReadinessDiagnosticsView>(DiagnosticReadResultCode.Allowed, view, safeCorrelationId);
    }

    /// <summary>Reads projection-freshness diagnostics for the authoritative tenant.</summary>
    public Task<OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView>> GetProjectionFreshnessAsync(
        string? authoritativeTenantId,
        string? principalId,
        EventStoreClaimTransformEvidence claimTransformEvidence,
        string? correlationId,
        IReadOnlyDictionary<string, string?>? clientControlledTenantValues,
        CancellationToken cancellationToken = default)
        => GetProjectionFreshnessAsync(authoritativeTenantId, principalId, claimTransformEvidence, correlationId,
            clientControlledTenantValues, clientControlledPrincipalValues: null, cancellationToken);

    /// <summary>Reads projection freshness after comparing all supplied tenant and principal values.</summary>
    internal async Task<OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView>> GetProjectionFreshnessAsync(
        string? authoritativeTenantId,
        string? principalId,
        EventStoreClaimTransformEvidence claimTransformEvidence,
        string? correlationId,
        IReadOnlyDictionary<string, string?>? clientControlledTenantValues,
        IReadOnlyDictionary<string, string?>? clientControlledPrincipalValues,
        CancellationToken cancellationToken)
    {
        (DiagnosticAuthorization authorization, string safeCorrelationId) = await AuthorizeAsync(
            authoritativeTenantId, principalId, claimTransformEvidence, correlationId, clientControlledTenantValues,
            clientControlledPrincipalValues, cancellationToken).ConfigureAwait(false);

        if (!authorization.Allowed)
        {
            return new OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView>(authorization.DeniedCode, null, safeCorrelationId);
        }

        ProjectionFreshnessDiagnosticsView? view;
        try
        {
            view = await _readModel.GetProjectionFreshnessAsync(authorization.ManagedTenantId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogReadModelFailure(_logger, ex.GetType().Name);
            return new OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView>(DiagnosticReadResultCode.ReadModelUnavailable, null, safeCorrelationId);
        }

        if (view is null || !string.Equals(view.ManagedTenantId, authorization.ManagedTenantId, StringComparison.Ordinal))
        {
            return new OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView>(DiagnosticReadResultCode.NotFoundSafe, null, safeCorrelationId);
        }

        if (!OpsConsoleDiagnosticBounds.IsWithinBounds(view, view.FieldClassifications))
        {
            LogBoundsExceeded(_logger, typeof(ProjectionFreshnessDiagnosticsView).Name);
            return new OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView>(DiagnosticReadResultCode.ReadModelUnavailable, null, safeCorrelationId);
        }

        return new OpsConsoleDiagnosticReadResult<ProjectionFreshnessDiagnosticsView>(DiagnosticReadResultCode.Allowed, view, safeCorrelationId);
    }

    private async Task<(DiagnosticAuthorization Authorization, string SafeCorrelationId)> AuthorizeAsync(
        string? authoritativeTenantId,
        string? principalId,
        EventStoreClaimTransformEvidence claimTransformEvidence,
        string? correlationId,
        IReadOnlyDictionary<string, string?>? clientControlledTenantValues,
        IReadOnlyDictionary<string, string?>? clientControlledPrincipalValues,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claimTransformEvidence);
        cancellationToken.ThrowIfCancellationRequested();

        string safeCorrelationId = SafeCorrelationId(correlationId);

        if (string.IsNullOrWhiteSpace(authoritativeTenantId) || string.IsNullOrWhiteSpace(principalId))
        {
            return (DiagnosticAuthorization.Denied(DiagnosticReadResultCode.AuthenticationRequired), safeCorrelationId);
        }

        string managedTenantId = authoritativeTenantId.Trim();
        string principal = principalId.Trim();
        if (string.Equals(managedTenantId, "system", StringComparison.OrdinalIgnoreCase)
            || LayeredFolderAuthorizationService.HasClientControlledMismatch(managedTenantId, clientControlledTenantValues)
            || LayeredFolderAuthorizationService.HasClientControlledMismatch(principal, clientControlledPrincipalValues)
            || !IsClaimTransformEvidenceValid(claimTransformEvidence, managedTenantId, principal))
        {
            return (DiagnosticAuthorization.Denied(DiagnosticReadResultCode.AuthorizationDenied), safeCorrelationId);
        }

        TenantAccessAuthorizationResult tenantAccess = await _tenantAccessAuthorizer.AuthorizeDiagnosticReadAsync(
            new TenantAccessAuthorizationContext(managedTenantId, principal, RequestedTenantId: managedTenantId),
            cancellationToken).ConfigureAwait(false);

        if (!tenantAccess.IsAllowed)
        {
            DiagnosticReadResultCode deniedCode = tenantAccess.Outcome switch
            {
                TenantAccessOutcome.StaleProjection => DiagnosticReadResultCode.ProjectionStale,
                TenantAccessOutcome.UnavailableProjection => DiagnosticReadResultCode.ProjectionUnavailable,
                _ => DiagnosticReadResultCode.AuthorizationDenied,
            };
            return (DiagnosticAuthorization.Denied(deniedCode), safeCorrelationId);
        }

        return (DiagnosticAuthorization.Allow(managedTenantId), safeCorrelationId);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Ops-console diagnostics read-model call failed; returning ReadModelUnavailable. Exception type: {ExceptionType}")]
    private static partial void LogReadModelFailure(ILogger logger, string? exceptionType);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Ops-console diagnostics view {ViewType} exceeded metadata-only count or size bounds; returning ReadModelUnavailable.")]
    private static partial void LogBoundsExceeded(ILogger logger, string viewType);

    private static bool IsClaimTransformEvidenceValid(
        EventStoreClaimTransformEvidence evidence,
        string authoritativeTenantId,
        string principalId)
        => evidence.IsPresent
            && !evidence.Malformed
            && string.Equals(evidence.TenantId?.Trim(), authoritativeTenantId, StringComparison.Ordinal)
            && string.Equals(evidence.PrincipalId?.Trim(), principalId, StringComparison.Ordinal)
            && evidence.HasPermissionFor(ReadActionToken);

    private static string SafeCorrelationId(string? value)
        => !string.IsNullOrWhiteSpace(value) && CanonicalIdentifierPattern().IsMatch(value.Trim())
            && !ConvergedSensitiveValueFilter.ContainsDiagnosticLeak(value)
            ? value.Trim()
            : $"correlation_{Guid.NewGuid():N}";

    [GeneratedRegex("\\A[A-Za-z0-9][A-Za-z0-9_-]{0,255}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex CanonicalIdentifierPattern();

    private readonly record struct DiagnosticAuthorization(bool Allowed, DiagnosticReadResultCode DeniedCode, string ManagedTenantId)
    {
        public static DiagnosticAuthorization Allow(string managedTenantId)
            => new(true, DiagnosticReadResultCode.Allowed, managedTenantId);

        public static DiagnosticAuthorization Denied(DiagnosticReadResultCode code)
            => new(false, code, string.Empty);
    }
}

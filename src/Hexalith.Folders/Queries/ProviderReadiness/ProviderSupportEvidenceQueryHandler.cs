using System.Text.Json;
using System.Text.RegularExpressions;

using Hexalith.Folders.Authorization;
using Hexalith.Folders.Domain.SensitiveDiagnostics;
using Hexalith.Folders.Projections.TenantAccess;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hexalith.Folders.Queries.ProviderReadiness;

public sealed partial class ProviderSupportEvidenceQueryHandler(
    TenantAccessAuthorizer tenantAccessAuthorizer,
    IProviderSupportEvidenceReadModel readModel,
    IUtcClock clock,
    ILogger<ProviderSupportEvidenceQueryHandler>? logger = null)
{
    public const string ReadActionToken = "tenant-context-and-provider-support-read";

    /// <summary>Default page limit applied when the caller does not provide a positive limit.</summary>
    public const int DefaultLimit = 50;

    /// <summary>Hard upper bound on items returned by a single bounded diagnostic read.</summary>
    public const int MaxLimit = 100;

    /// <summary>Hard upper bound on the serialized UTF-8 byte size of the returned evidence items.</summary>
    public const int MaxSerializedPayloadBytes = 64 * 1024;

    private const string EventuallyConsistent = "eventually_consistent";
    private const string DeniedSafe = "denied_safe";

    private static readonly JsonSerializerOptions SizingJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly TenantAccessAuthorizer _tenantAccessAuthorizer = tenantAccessAuthorizer ?? throw new ArgumentNullException(nameof(tenantAccessAuthorizer));
    private readonly IProviderSupportEvidenceReadModel _readModel = readModel ?? throw new ArgumentNullException(nameof(readModel));
    private readonly IUtcClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly ILogger<ProviderSupportEvidenceQueryHandler> _logger = logger ?? NullLogger<ProviderSupportEvidenceQueryHandler>.Instance;

    public async Task<ProviderSupportEvidenceQueryResult> HandleAsync(
        ProviderSupportEvidenceQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.ClaimTransformEvidence);
        cancellationToken.ThrowIfCancellationRequested();

        string correlationId = SafeCorrelationId(query.CorrelationId);
        int effectiveLimit = query.Limit <= 0 ? DefaultLimit : Math.Min(query.Limit, MaxLimit);
        ProviderReadinessFreshness deniedFreshness = new(EventuallyConsistent, _clock.UtcNow, null, Stale: true);
        ProviderSupportEvidencePage emptyPage = new(null, effectiveLimit, IsTruncated: false, TruncatedReason: null);

        if (string.IsNullOrWhiteSpace(query.AuthoritativeTenantId)
            || string.IsNullOrWhiteSpace(query.PrincipalId))
        {
            return SafeResult(ProviderSupportEvidenceQueryResultCode.AuthenticationRequired, "authentication_required", deniedFreshness, emptyPage, correlationId);
        }

        string managedTenantId = query.AuthoritativeTenantId.Trim();
        string principalId = query.PrincipalId.Trim();
        if (string.Equals(managedTenantId, "system", StringComparison.OrdinalIgnoreCase)
            || LayeredFolderAuthorizationService.HasClientControlledMismatch(managedTenantId, query.ClientControlledTenantValues)
            || LayeredFolderAuthorizationService.HasClientControlledMismatch(principalId, query.ClientControlledPrincipalValues)
            || !IsClaimTransformEvidenceValid(query.ClaimTransformEvidence, managedTenantId, principalId))
        {
            return SafeResult(ProviderSupportEvidenceQueryResultCode.AuthorizationDenied, "provider_support_read_denied", deniedFreshness, emptyPage, correlationId);
        }

        TenantAccessAuthorizationResult tenantAccess = await _tenantAccessAuthorizer.AuthorizeDiagnosticReadAsync(
            new TenantAccessAuthorizationContext(managedTenantId, principalId, RequestedTenantId: managedTenantId),
            cancellationToken).ConfigureAwait(false);

        if (!tenantAccess.IsAllowed)
        {
            return TenantDeniedResult(tenantAccess, deniedFreshness, emptyPage, correlationId);
        }

        ProviderSupportEvidenceReadModelResult readModelResult;
        try
        {
            readModelResult = await _readModel.QueryAsync(
                new ProviderSupportEvidenceReadModelRequest(
                    managedTenantId,
                    principalId,
                    ReadActionToken,
                    query.Cursor,
                    effectiveLimit,
                    correlationId,
                    tenantAccess.ProjectionWatermark,
                    EventuallyConsistent,
                    _clock.UtcNow),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogReadModelFailure(_logger, ex.GetType().Name);
            return SafeResult(
                ProviderSupportEvidenceQueryResultCode.ReadModelUnavailable,
                "read_model_unavailable",
                deniedFreshness,
                emptyPage,
                correlationId);
        }

        if (readModelResult.Status == ProviderSupportEvidenceReadModelStatus.Available)
        {
            IReadOnlyList<ProviderSupportEvidenceItem> rawItems = readModelResult.Items ?? [];
            bool countTruncated = rawItems.Count > effectiveLimit;
            IReadOnlyList<ProviderSupportEvidenceItem> boundedItems = countTruncated
                ? rawItems.Take(effectiveLimit).ToArray()
                : rawItems;
            string? nextCursor = countTruncated ? null : readModelResult.NextCursor;
            bool isTruncated = nextCursor is not null || countTruncated;
            ProviderSupportEvidencePage page = new(
                nextCursor,
                effectiveLimit,
                isTruncated,
                isTruncated ? "result_count_limit" : null);
            ProviderSupportEvidenceQueryResult candidateResult = new(
                ProviderSupportEvidenceQueryResultCode.Allowed,
                boundedItems,
                page,
                readModelResult.Freshness,
                correlationId,
                "success");

            using BoundedByteCountingStream countingStream = new(MaxSerializedPayloadBytes);
            try
            {
                JsonSerializer.Serialize(countingStream, candidateResult, SizingJsonOptions);
            }
            catch (InvalidOperationException) when (countingStream.LimitExceeded)
            {
                LogPayloadLimitExceeded(_logger, MaxSerializedPayloadBytes);
                return SafeResult(
                    ProviderSupportEvidenceQueryResultCode.ReadModelUnavailable,
                    "response_limit_exceeded",
                    deniedFreshness,
                    emptyPage,
                    correlationId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogReadModelFailure(_logger, ex.GetType().Name);
                return SafeResult(
                    ProviderSupportEvidenceQueryResultCode.ReadModelUnavailable,
                    "read_model_unavailable",
                    deniedFreshness,
                    emptyPage,
                    correlationId);
            }

            return candidateResult;
        }

        return readModelResult.Status switch
        {
            ProviderSupportEvidenceReadModelStatus.Stale => SafeResult(
                ProviderSupportEvidenceQueryResultCode.ProjectionStale,
                "projection_stale",
                readModelResult.Freshness,
                emptyPage,
                correlationId),
            ProviderSupportEvidenceReadModelStatus.Unavailable => SafeResult(
                ProviderSupportEvidenceQueryResultCode.ProviderUnavailable,
                "provider_unavailable",
                readModelResult.Freshness,
                emptyPage,
                correlationId),
            ProviderSupportEvidenceReadModelStatus.Malformed => SafeResult(
                ProviderSupportEvidenceQueryResultCode.ReadModelUnavailable,
                "projection_malformed",
                readModelResult.Freshness,
                emptyPage,
                correlationId),
            _ => SafeResult(
                ProviderSupportEvidenceQueryResultCode.ReadModelUnavailable,
                "read_model_unavailable",
                readModelResult.Freshness,
                emptyPage,
                correlationId),
        };
    }

    private static ProviderSupportEvidenceQueryResult TenantDeniedResult(
        TenantAccessAuthorizationResult tenantAccess,
        ProviderReadinessFreshness deniedFreshness,
        ProviderSupportEvidencePage emptyPage,
        string correlationId)
    {
        ProviderSupportEvidenceQueryResultCode code = tenantAccess.Outcome switch
        {
            TenantAccessOutcome.StaleProjection => ProviderSupportEvidenceQueryResultCode.ProjectionStale,
            TenantAccessOutcome.UnavailableProjection => ProviderSupportEvidenceQueryResultCode.ProjectionUnavailable,
            _ => ProviderSupportEvidenceQueryResultCode.AuthorizationDenied,
        };

        string reasonCode = tenantAccess.Outcome switch
        {
            TenantAccessOutcome.StaleProjection => "projection_stale",
            TenantAccessOutcome.UnavailableProjection => "projection_unavailable",
            TenantAccessOutcome.MalformedEvidence or TenantAccessOutcome.ReplayConflict => "authorization_evidence_malformed",
            _ => "tenant_access_denied",
        };

        return SafeResult(
            code,
            reasonCode,
            deniedFreshness with { ProjectionWatermark = tenantAccess.ProjectionWatermark },
            emptyPage,
            correlationId);
    }

    private static ProviderSupportEvidenceQueryResult SafeResult(
        ProviderSupportEvidenceQueryResultCode code,
        string reasonCode,
        ProviderReadinessFreshness freshness,
        ProviderSupportEvidencePage page,
        string correlationId)
        => new(code, [], page, freshness with { Stale = code != ProviderSupportEvidenceQueryResultCode.Allowed }, correlationId, reasonCode);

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
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return $"correlation_{Guid.NewGuid():N}";
        }

        string trimmed = value.Trim();
        return CanonicalIdentifierPattern().IsMatch(trimmed)
            && !ConvergedSensitiveValueFilter.ContainsDiagnosticLeak(trimmed)
            ? trimmed
            : $"correlation_{Guid.NewGuid():N}";
    }

    [GeneratedRegex("\\A[A-Za-z0-9][A-Za-z0-9_-]{0,255}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex CanonicalIdentifierPattern();

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Provider support evidence read-model call failed; returning ReadModelUnavailable. Exception type: {ExceptionType}")]
    private static partial void LogReadModelFailure(ILogger logger, string? exceptionType);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Provider support evidence read-model payload exceeded {MaxBytes} bytes; returning ReadModelUnavailable.")]
    private static partial void LogPayloadLimitExceeded(ILogger logger, int maxBytes);
}

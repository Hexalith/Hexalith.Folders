using System.Net;
using System.Text.Json;

using Dapr.Client;

using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.TenantAccess;

namespace Hexalith.Folders.Readiness;

/// <summary>Reads the local sidecar and invokes only the approved dependency endpoints.</summary>
internal sealed class LiveReadinessSnapshotSource(
    DaprClient dapr,
    HttpClient client,
    ReadinessObservations observations,
    IUtcClock clock,
    TimeSpan lifetime,
    string tenants,
    string eventStore,
    string? memories) : IReadinessSnapshotSource, IDisposable
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LagLimit = TimeSpan.FromMilliseconds(MonitoredSnapshotReadinessCheck.C2ProjectionLagBudgetMilliseconds);

    /// <inheritdoc/>
    public async Task<ReadinessSnapshotState> CaptureAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Budget);
        Task<ObservationState> sidecar = ProbeAsync(null, deadline.Token);
        Task<ObservationState> gateway = ProbeAsync($"{eventStore}/method/ready", deadline.Token);
        Task<ObservationState> authority = ProbeAsync($"{tenants}/method/ready", deadline.Token);
        Task<ObservationState>? search = memories is null ? null
            : ProbeAsync($"{memories}/method/api/v1/health", deadline.Token, requireMemoriesV1: true);
        await Task.WhenAll(sidecar, gateway, authority, search ?? sidecar).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = clock.UtcNow;
        var evidence = observations.Read(now, lifetime);
        ObservationState projection = Freshness(evidence.Commit, now);
        bool lag = evidence.CompletionLag > LagLimit || now - evidence.Pending > LagLimit;
        if (evidence.FuturePending || evidence.Visible > now || evidence.Commit > evidence.Visible)
        {
            projection = ObservationState.Future;
        }
        else if (evidence.Overflow)
        {
            projection = ObservationState.Unavailable;
        }
        else if (evidence.Pending.HasValue && projection == ObservationState.Current)
        {
            projection = ObservationState.Pending;
        }

        ObservationState provider = Freshness(evidence.Provider, now);
        if (provider == ObservationState.Current && evidence.ProviderFailure)
        {
            provider = ObservationState.Degraded;
        }

        return new(await sidecar.ConfigureAwait(false), await gateway.ConfigureAwait(false),
            await authority.ConfigureAwait(false), search is null ? null : await search.ConfigureAwait(false),
            projection, lag, provider);
    }

    /// <inheritdoc/>
    public void Dispose() => client.Dispose();

    private ObservationState Freshness(DateTimeOffset? observed, DateTimeOffset now)
        => observed is null ? ObservationState.Missing
            : observed > now ? ObservationState.Future
            : now - observed >= lifetime ? ObservationState.Stale : ObservationState.Current;

    private async Task<ObservationState> ProbeAsync(string? route, CancellationToken token, bool requireMemoriesV1 = false)
    {
        try
        {
            if (route is null)
            {
                return await dapr.CheckHealthAsync(token).ConfigureAwait(false)
                    ? ObservationState.Current : ObservationState.Unavailable;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, route);
            request.Headers.CacheControl = new() { NoCache = true, NoStore = true };
            using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout
                    ? ObservationState.Timeout : ObservationState.Unavailable;
            }

            if (response.Headers.Age > TimeSpan.Zero)
            {
                return ObservationState.Stale;
            }

            string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            string? status;
            string? mediaType = response.Content.Headers.ContentType?.MediaType;
            if (string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                using JsonDocument document = JsonDocument.Parse(body, new JsonDocumentOptions { AllowDuplicateProperties = false });
                JsonElement root = document.RootElement;
                if (requireMemoriesV1)
                {
                    return ReadMemoriesV1(root);
                }

                if (!root.TryGetProperty("entries", out JsonElement checks) && !root.TryGetProperty("results", out checks)
                    || checks.ValueKind != JsonValueKind.Object || !checks.EnumerateObject().Any()
                    || !root.TryGetProperty("status", out JsonElement value))
                {
                    return ObservationState.Invalid;
                }

                status = value.GetString();
                if (status == "Healthy" && checks.EnumerateObject().Any(static item =>
                    !item.Value.TryGetProperty("status", out JsonElement state) || state.GetString() != "Healthy"))
                {
                    return ObservationState.Invalid;
                }
            }
            else
            {
                status = !requireMemoriesV1 && string.Equals(mediaType, "text/plain", StringComparison.OrdinalIgnoreCase) ? body : null;
            }

            return status switch
            {
                "Healthy" => ObservationState.Current,
                "Degraded" => ObservationState.Degraded,
                _ => ObservationState.Invalid,
            };
        }
        catch (OperationCanceledException)
        {
            return ObservationState.Timeout;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return ObservationState.Invalid;
        }
        catch (Exception)
        {
            return ObservationState.Unavailable;
        }
    }

    // Only the version and health evidence are relevant. Never forward upstream diagnostics.
    private static ObservationState ReadMemoriesV1(JsonElement root)
    {
        if (!root.TryGetProperty("schemaVersion", out JsonElement schema) || !schema.TryGetInt32(out int version) || version != 1
            || !root.TryGetProperty("status", out JsonElement status)
            || !root.TryGetProperty("entries", out JsonElement entries) || entries.ValueKind != JsonValueKind.Object
            || !entries.EnumerateObject().Any())
        {
            return ObservationState.Invalid;
        }

        bool degraded = false;
        foreach (JsonProperty entry in entries.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(entry.Name) || !entry.Value.TryGetProperty("status", out JsonElement check)
                || check.GetString() is not ("Healthy" or "Degraded"))
            {
                return ObservationState.Invalid;
            }

            degraded |= check.GetString() == "Degraded";
        }

        return status.GetString() switch
        {
            "Healthy" when !degraded => ObservationState.Current,
            "Degraded" when degraded => ObservationState.Degraded,
            _ => ObservationState.Invalid,
        };
    }
}

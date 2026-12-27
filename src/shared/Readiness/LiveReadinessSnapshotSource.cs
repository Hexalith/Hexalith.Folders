using System.Net;
using System.Text.Json;

using Dapr.Client;

using Hexalith.Folders.Observability;
using Hexalith.Folders.Projections.TenantAccess;

namespace Hexalith.Folders.Readiness;

/// <summary>Reads the local sidecar and invokes only the approved dependency endpoints.</summary>
/// <param name="dapr">The local Dapr sidecar client.</param>
/// <param name="client">Bounded loopback HTTP client targeting the local Dapr invoke endpoint.</param>
/// <param name="observations">In-process projection and provider freshness observations.</param>
/// <param name="clock">UTC clock for freshness calculations.</param>
/// <param name="lifetime">Maximum lifetime of recorded observations before staleness.</param>
/// <param name="tenants">Target Dapr app ID for Tenants readiness.</param>
/// <param name="eventStore">Target Dapr app ID for EventStore readiness.</param>
/// <param name="memories">Optional target Dapr app ID for Memories readiness on Server.</param>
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
    private const int MaxResponseBytes = 32768;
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
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout
                    ? ObservationState.Timeout : ObservationState.Unavailable;
            }

            // Age is measured in whole seconds. A cache hit can still carry Age: 0.
            if (response.Headers.Contains("Age"))
            {
                return ObservationState.Stale;
            }

            string? mediaType = response.Content.Headers.ContentType?.MediaType;
            bool isJson = string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase);
            bool isPlainText = !requireMemoriesV1 && string.Equals(mediaType, "text/plain", StringComparison.OrdinalIgnoreCase);
            if ((!isJson && !isPlainText) || response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                return ObservationState.Invalid;
            }

            byte[]? payload = await ReadBoundedBytesAsync(response.Content, MaxResponseBytes, token).ConfigureAwait(false);
            if (payload is null)
            {
                return ObservationState.Invalid;
            }

            if (isJson)
            {
                using JsonDocument document = JsonDocument.Parse(payload, new JsonDocumentOptions { AllowDuplicateProperties = false });
                JsonElement root = document.RootElement;
                return ReadHealthReport(root, requireMemoriesV1);
            }

            string status = System.Text.Encoding.UTF8.GetString(payload);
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

    private static async Task<byte[]?> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken token)
    {
        Stream stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using MemoryStream buffer = new();
            byte[] chunk = new byte[Math.Min(4096, maxBytes + 1)];
            while (true)
            {
                int remaining = maxBytes + 1 - (int)buffer.Length;
                int read = await stream.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, remaining)), token).ConfigureAwait(false);
                if (read == 0)
                {
                    return buffer.ToArray();
                }

                buffer.Write(chunk, 0, read);
                if (buffer.Length > maxBytes)
                {
                    return null;
                }
            }
        }
    }

    // Only the version and health evidence are relevant. Never forward upstream diagnostics.
    private static ObservationState ReadHealthReport(JsonElement root, bool requireMemoriesV1)
    {
        bool hasEntries = root.TryGetProperty("entries", out JsonElement entries);
        bool hasResults = root.TryGetProperty("results", out JsonElement results);
        if (hasEntries == hasResults || !root.TryGetProperty("status", out JsonElement status)
            || (requireMemoriesV1 && (!hasEntries || !root.TryGetProperty("schemaVersion", out JsonElement schema)
                || !schema.TryGetInt32(out int version) || version != 1)))
        {
            return ObservationState.Invalid;
        }

        JsonElement checks = hasEntries ? entries : results;
        if (checks.ValueKind != JsonValueKind.Object || !checks.EnumerateObject().Any())
        {
            return ObservationState.Invalid;
        }

        bool degraded = false;
        foreach (JsonProperty entry in checks.EnumerateObject())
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

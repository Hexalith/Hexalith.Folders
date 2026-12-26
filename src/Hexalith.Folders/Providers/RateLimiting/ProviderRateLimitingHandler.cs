using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace Hexalith.Folders.Providers.RateLimiting;

/// <summary>Applies admission to REST, Git advertisements and pack transfers before transport I/O.</summary>
internal sealed class ProviderRateLimitingHandler(
    HttpMessageHandler transport,
    IProviderRateLimiter limiter,
    string tenantId,
    string provider,
    CancellationToken operationToken,
    TimeSpan? requestTimeout = null) : DelegatingHandler(transport)
{
    private static readonly HttpRequestOptionsKey<bool> Rejected = new("Folders.ProviderAdmissionRejected");
    private static readonly HttpRequestOptionsKey<ProviderRateLimitingHandler> Admission = new("Folders.ProviderAdmission");
    private volatile bool _mutationStarted;
    private int _reserved;

    /// <summary>Maximum request cost of a stage that fits in one full window.</summary>
    internal int BurstLimit => limiter.BurstLimit;

    /// <summary>Gets or sets the per-request transport and response-body deadline.</summary>
    internal TimeSpan? RequestTimeout { get; set; } = requestTimeout;

    /// <summary>Prepay the remaining sequential sends on this operation's private handler.</summary>
    internal bool TryReserve(int count)
    {
        if (!limiter.TryReserve(tenantId, provider, count)) return false;
        _reserved = count;
        return true;
    }

    /// <summary>Charges each permitted same-origin redirect while the original request still holds the slot.</summary>
    internal static HttpResponseMessage? AdmitRedirect(HttpRequestMessage original, HttpResponseMessage redirect)
    {
        if (!original.Options.TryGetValue(Admission, out ProviderRateLimitingHandler? admission))
        {
            return null;
        }

        return admission.ChargeRedirect(original, redirect);
    }

    private HttpResponseMessage? ChargeRedirect(HttpRequestMessage request, HttpResponseMessage redirect)
    {
        limiter.Observe(tenantId, provider, redirect, 0, TimeSpan.Zero);
        return limiter.TryReserve(tenantId, provider, 1) ? null : Deny(request, new(null, TimeSpan.FromMinutes(1)));
    }

    private static HttpResponseMessage Deny(HttpRequestMessage request, ProviderRateLimitLease lease)
    {
        request.Options.Set(Rejected, true);
        return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            RequestMessage = request,
            Headers = { RetryAfter = new RetryConditionHeaderValue(lease.RetryAfter!.Value) },
        };
    }

    /// <summary>Distinguishes quota denial from a response received after dispatch.</summary>
    internal static bool IsLocalDenial(HttpResponseMessage response)
        => response.RequestMessage?.Options.TryGetValue(Rejected, out bool rejected) == true && rejected;

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        TimeSpan effectiveTimeout = RequestTimeout ?? TimeSpan.FromSeconds(30);
        long startedAt = Stopwatch.GetTimestamp();
        CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(operationToken, cancellationToken);
        deadline.CancelAfter(effectiveTimeout);
        CancellationToken token = deadline.Token;
        bool read = (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head) && request.Content is null;
        request.Options.Set(Admission, this);
        TimeSpan waited = TimeSpan.Zero;
        bool transferred = false;
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                bool prepaid = _reserved > 0;
                if (prepaid) _reserved--;
                ProviderRateLimitLease lease = limiter.Acquire(tenantId, provider, prepaid);
                if (!lease.IsAcquired) return Deny(request, lease);

                HttpResponseMessage? response = null;
                TimeSpan? delay;
                try
                {
                    if (!read) _mutationStarted = true;
                    response = await base.SendAsync(request, token).ConfigureAwait(false);
                    if (IsLocalDenial(response)) return response;

                    delay = limiter.Observe(tenantId, provider, response, attempt, waited);
                    TimeSpan remaining = effectiveTimeout - Stopwatch.GetElapsedTime(startedAt);
                    if (_mutationStarted || !read || delay is null || delay.Value >= remaining)
                    {
                        // Headers-only sends detach HttpClient's timer. Leave the slot and the
                        // independent deadline with the body through its existing bounded reader.
                        response.Content = new MeteredContent(response.Content, lease, deadline);
                        transferred = true;
                        return response;
                    }

                    response.Dispose();
                }
                catch
                {
                    response?.Dispose();
                    throw;
                }
                finally
                {
                    if (!transferred) lease.Dispose();
                }

                waited += delay.Value;
                await Task.Delay(delay.Value, token).ConfigureAwait(false);
            }
        }
        finally
        {
            if (!transferred) deadline.Dispose();
        }
    }
}

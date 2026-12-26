using System.Net.Http.Headers;

using Hexalith.Folders.Providers.RateLimiting;
using Hexalith.Folders.Providers.Shared;

using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders.Providers.Forgejo;

internal sealed class ForgejoHttpApiClientFactory : IForgejoApiClientFactory
{
    internal const string HttpClientName = "Hexalith.Folders.Forgejo";
    private static readonly HttpMessageHandler SharedHandler = ProviderDestinationPolicy.Default.CreateHandler();
    private readonly Func<string, CancellationToken, HttpClient>? _meteredClientFactory;
    private readonly Func<HttpClient> _httpClientFactory;

    public ForgejoHttpApiClientFactory()
        : this(static () => new HttpClient(SharedHandler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(30),
        })
    {
    }

    internal ForgejoHttpApiClientFactory(
        IHttpMessageHandlerFactory handlers,
        IOptionsMonitor<HttpClientFactoryOptions> options,
        IProviderRateLimiter limiter)
        : this()
    {
        // The named handler is pooled. Keep verified tenant state on the individual client.
        _meteredClientFactory = (tenantId, token) =>
        {
            ProviderRateLimitingHandler rateLimitingHandler = new(
                handlers.CreateHandler(HttpClientName), limiter, tenantId, "forgejo", token);
            HttpClient client = new(rateLimitingHandler);
            foreach (Action<HttpClient> configure in options.Get(HttpClientName).HttpClientActions)
            {
                configure(client);
            }

            if (client.Timeout > TimeSpan.Zero && client.Timeout != Timeout.InfiniteTimeSpan)
            {
                rateLimitingHandler.RequestTimeout = client.Timeout;
            }

            return client;
        };
    }

    internal ForgejoHttpApiClientFactory(Func<HttpClient> httpClientFactory)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
    }

    public ValueTask<IForgejoApiClient> CreateAsync(
        ForgejoApiClientRequest request,
        ForgejoCredentialLease credential,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(credential);
        cancellationToken.ThrowIfCancellationRequested();

        // This client is also passed to the native smart-HTTP session. Each pack request
        // therefore shares the same budget as discovery and repository creation.
        HttpClient client = _meteredClientFactory?.Invoke(request.ManagedTenantId, cancellationToken) ?? _httpClientFactory();
        client.BaseAddress = request.BaseUri;
        client.DefaultRequestHeaders.Clear();
        ForgejoAuthorizationHeader authorization = ForgejoAuthorizationHeader.FromBearerToken(credential);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(authorization.Scheme, authorization.Parameter);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(request.ProductHeader);

        return ValueTask.FromResult<IForgejoApiClient>(new ForgejoHttpApiClient(client, request.BaseUri));
    }
}

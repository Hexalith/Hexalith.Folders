using Hexalith.Folders.Providers.RateLimiting;
using Hexalith.Folders.Providers.Shared;
using Microsoft.Extensions.Options;

using Octokit;
using Octokit.Internal;

namespace Hexalith.Folders.Providers.GitHub;

internal sealed class OctokitGitHubApiClientFactory : IGitHubApiClientFactory, IDisposable
{
    internal static readonly Uri ApiOrigin = new("https://api.github.com/");
    private static readonly Lazy<HttpMessageHandler> DefaultHandler = new(
        static () => ProviderDestinationPolicy.Default.CreateHandler(ApiOrigin));
    private readonly HttpMessageHandler? _sharedHandler;
    private readonly Func<HttpMessageHandler> _octokitHandlerFactory;
    private readonly Func<HttpMessageHandler> _operationHandlerFactory;
    private readonly TimeSpan _requestTimeout;
    private readonly IProviderRateLimiter? _limiter;

    internal OctokitGitHubApiClientFactory()
    {
        _octokitHandlerFactory = static () => new PooledGitHubHttpMessageHandler(DefaultHandler.Value);
        _operationHandlerFactory = _octokitHandlerFactory;
        _requestTimeout = GitHubTransportOptions.DefaultRequestTimeout;
    }

    public OctokitGitHubApiClientFactory(IOptions<GitHubTransportOptions> options, ProviderDestinationPolicy policy, IProviderRateLimiter limiter)
    {
        _limiter = limiter;
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(policy);
        _requestTimeout = options.Value.RequestTimeout;
        _sharedHandler = policy.CreateHandler(ApiOrigin);
        _octokitHandlerFactory = () => new PooledGitHubHttpMessageHandler(_sharedHandler!);
        _operationHandlerFactory = _octokitHandlerFactory;
    }

    internal OctokitGitHubApiClientFactory(
        Func<HttpMessageHandler> octokitHandlerFactory,
        Func<HttpMessageHandler> operationHandlerFactory,
        TimeSpan? requestTimeout = null,
        IProviderRateLimiter? limiter = null)
    {
        _limiter = limiter;
        _octokitHandlerFactory = octokitHandlerFactory ?? throw new ArgumentNullException(nameof(octokitHandlerFactory));
        _operationHandlerFactory = operationHandlerFactory ?? throw new ArgumentNullException(nameof(operationHandlerFactory));
        _requestTimeout = requestTimeout ?? GitHubTransportOptions.DefaultRequestTimeout;
    }

    public ValueTask<IGitHubApiClient> CreateAsync(
        GitHubApiClientRequest request,
        GitHubCredentialLease credential,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(credential);
        cancellationToken.ThrowIfCancellationRequested();

        HttpMessageHandler Meter(HttpMessageHandler handler)
            => _limiter is null ? handler
                : new ProviderRateLimitingHandler(handler, _limiter, request.ManagedTenantId, "github", cancellationToken, _requestTimeout);

        IHttpClient transport = new HttpClientAdapter(() => new GitHubResponseBufferingHandler(Meter(_octokitHandlerFactory())));
        IHttpClient versionedHttpClient = new GitHubApiVersionHttpClient(transport, request.ApiVersion);
        versionedHttpClient.SetRequestTimeout(_requestTimeout);
        Connection connection = new(new ProductHeaderValue(request.ProductHeader), versionedHttpClient);
        GitHubClient client = new(connection)
        {
            Credentials = new Octokit.Credentials(credential.AccessToken),
        };

        return ValueTask.FromResult<IGitHubApiClient>(new OctokitGitHubApiClient(
            client,
            () => Meter(_operationHandlerFactory()),
            credential.AccessToken,
            request.ProductHeader,
            request.ApiVersion, _requestTimeout));
    }

    public void Dispose() => _sharedHandler?.Dispose();
}

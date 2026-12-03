using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>Isolates the named Forgejo client after the host's HTTP defaults have been applied.</summary>
internal sealed class ForgejoHttpClientOptionsPostConfigure : IPostConfigureOptions<HttpClientFactoryOptions>
{
    /// <inheritdoc />
    public void PostConfigure(string? name, HttpClientFactoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.Equals(name, ForgejoHttpApiClientFactory.HttpClientName, StringComparison.Ordinal))
        {
            return;
        }

        options.HttpMessageHandlerBuilderActions.Clear();
        options.HttpClientActions.Clear();
        options.HttpClientActions.Add(static client => client.Timeout = TimeSpan.FromSeconds(30));
    }
}

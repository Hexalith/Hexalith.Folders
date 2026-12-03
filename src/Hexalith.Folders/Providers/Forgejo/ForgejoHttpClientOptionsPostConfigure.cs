using Hexalith.Folders.Providers.Shared;

using Microsoft.Extensions.DependencyInjection;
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

        options.HttpMessageHandlerBuilderActions.Add(static builder =>
        {
            // Host-wide resilience and discovery must not replay or rewrite provider requests.
            builder.AdditionalHandlers.Clear();
            builder.PrimaryHandler = builder.Services.GetRequiredService<ProviderDestinationPolicy>().CreateHandler();
        });
    }
}

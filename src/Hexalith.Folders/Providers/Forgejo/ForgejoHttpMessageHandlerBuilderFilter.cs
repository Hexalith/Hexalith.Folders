using Hexalith.Folders.Providers.Shared;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace Hexalith.Folders.Providers.Forgejo;

/// <summary>Builds only the pinned transport for the external Forgejo client.</summary>
internal sealed class ForgejoHttpMessageHandlerBuilderFilter : IHttpMessageHandlerBuilderFilter
{
    /// <inheritdoc />
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return builder =>
        {
            if (!string.Equals(builder.Name, ForgejoHttpApiClientFactory.HttpClientName, StringComparison.Ordinal))
            {
                next(builder);
                return;
            }

            foreach (DelegatingHandler handler in builder.AdditionalHandlers)
            {
                handler.Dispose();
            }

            builder.AdditionalHandlers.Clear();
            builder.PrimaryHandler.Dispose();
            builder.PrimaryHandler = builder.Services.GetRequiredService<ProviderDestinationPolicy>().CreateHandler();
        };
    }
}

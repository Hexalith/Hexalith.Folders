using Microsoft.Extensions.Http;

namespace Hexalith.Folders.Tests.Providers.Shared;

internal sealed class ProviderEgressTestBuilderFilter(Action<HttpMessageHandlerBuilder> afterNext) : IHttpMessageHandlerBuilderFilter
{
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next)
        => builder =>
        {
            next(builder);
            afterNext(builder);
        };
}

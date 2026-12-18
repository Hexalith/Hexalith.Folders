using System;
using System.Net.Http;

using Hexalith.Folders.Client;
using Hexalith.Folders.Client.Generated;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Shouldly;

using Xunit;

// Disambiguate the generated type from the "Hexalith.Folders.Client" namespace.
using GeneratedFoldersClient = Hexalith.Folders.Client.Generated.Client;

namespace Hexalith.Folders.Client.Tests;

public sealed class FoldersClientRegistrationTests
{
    private static readonly Uri BaseAddress = new("https://folders.example/");

    [Fact]
    public void AddFoldersClientResolvesTypedClient()
    {
        ServiceCollection services = new();
        _ = services.AddFoldersClient(options => options.BaseAddress = BaseAddress);

        using ServiceProvider provider = services.BuildServiceProvider();

        IClient client = provider.GetRequiredService<IClient>();
        client.ShouldBeOfType<GeneratedFoldersClient>();
    }

    [Fact]
    public void AddFoldersClientAppliesConfiguredBaseAddress()
    {
        ServiceCollection services = new();
        _ = services.AddFoldersClient(options => options.BaseAddress = BaseAddress);

        using ServiceProvider provider = services.BuildServiceProvider();

        // AddHttpClient<IClient, Client> names the logical client after the service type ("IClient").
        IHttpClientFactory factory = provider.GetRequiredService<IHttpClientFactory>();
        using HttpClient httpClient = factory.CreateClient(nameof(IClient));

        httpClient.BaseAddress.ShouldBe(BaseAddress);
        httpClient.Timeout.ShouldBe(TimeSpan.FromSeconds(30));
        httpClient.MaxResponseContentBufferSize.ShouldBe(1_048_576);
    }

    [Fact]
    public void AddFoldersClientWithoutBaseAddressFailsValidationOnResolve()
    {
        ServiceCollection services = new();
        _ = services.AddFoldersClient(static _ => { });

        using ServiceProvider provider = services.BuildServiceProvider();

        _ = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IClient>());
    }

    [Fact]
    public void AddFoldersClientWithRelativeBaseAddressFailsValidationOnResolve()
    {
        ServiceCollection services = new();
        _ = services.AddFoldersClient(options => options.BaseAddress = new Uri("/api/v1", UriKind.Relative));

        using ServiceProvider provider = services.BuildServiceProvider();

        _ = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IClient>());
    }

    [Theory]
    [InlineData(65_535, 1_048_575)]
    [InlineData(65_536, 1_048_576)]
    [InlineData(65_537, 1)]
    [InlineData(1, 1_048_577)]
    public async Task CapsApplyEvenWithResponseHeadersRead(int requestBytes, int responseBytes)
    {
        ServiceCollection services = new();
        var probe = new TransportProbeHandler(responseBytes);
        services.AddFoldersClient(options => options.BaseAddress = BaseAddress)
            .ConfigurePrimaryHttpMessageHandler(() => probe);
        using ServiceProvider provider = services.BuildServiceProvider();
        using HttpClient client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IClient));
        using var request = new HttpRequestMessage(HttpMethod.Post, "query") { Content = new ByteArrayContent(new byte[requestBytes]) };

        Task<HttpResponseMessage> SendAsync() =>
            client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);

        if (requestBytes > 65_536 || responseBytes > 1_048_576)
        {
            var exception = await Should.ThrowAsync<FoldersTransportLimitException>(SendAsync);
            exception.IsRequest.ShouldBe(requestBytes > 65_536);
            probe.Calls.ShouldBe(requestBytes > 65_536 ? 0 : 1);
            return;
        }

        using HttpResponseMessage response = await SendAsync();
        response.Content.Headers.ContentLength.ShouldBe(responseBytes);
        probe.Calls.ShouldBe(1);
    }
}

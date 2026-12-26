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

    [Theory]
    [InlineData(1_048_575)]
    [InlineData(1_048_576)]
    [InlineData(1_048_577)]
    public async Task UnknownLengthStreamingResponseCapsApplyWithoutContentLengthShortCircuit(int responseBytes)
    {
        ServiceCollection services = new();
        TransportProbeHandler probe = new(responseBytes, unknownLength: true);
        _ = services.AddFoldersClient(options => options.BaseAddress = BaseAddress)
            .ConfigurePrimaryHttpMessageHandler(() => probe);
        using ServiceProvider provider = services.BuildServiceProvider();
        using HttpClient client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IClient));
        using HttpRequestMessage request = new(HttpMethod.Get, "query");

        Task<HttpResponseMessage> SendAsync() =>
            client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);

        if (responseBytes > 1_048_576)
        {
            FoldersTransportLimitException exception = await Should.ThrowAsync<FoldersTransportLimitException>(SendAsync);
            exception.IsRequest.ShouldBeFalse();
            probe.Calls.ShouldBe(1);
            probe.CreatedContentLength.ShouldBeNull();
            return;
        }

        using HttpResponseMessage response = await SendAsync();
        probe.Calls.ShouldBe(1);
        probe.CreatedContentLength.ShouldBeNull();
        byte[] buffered = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        buffered.Length.ShouldBe(responseBytes);
    }

    [Theory]
    [InlineData("api/v2/folders/f/workspaces/w/files/add", "POST", false, 524_288, true)]
    [InlineData("api/v2/folders/f/workspaces/w/files/add", "POST", false, 524_289, false)]
    [InlineData("api/v2/folders/f/workspaces/w/files/change", "PUT", false, 524_288, true)]
    [InlineData("api/v2/folders/f/workspaces/w/files/change", "PUT", false, 524_289, false)]
    [InlineData("api/v1/folders/f/workspaces/w/files/add", "POST", true, 1_048_576, true)]
    [InlineData("api/v1/folders/f/workspaces/w/files/add", "POST", true, 1_048_577, false)]
    [InlineData("api/v1/folders/f/workspaces/w/files/change", "PUT", true, 1_048_576, true)]
    [InlineData("api/v1/folders/f/workspaces/w/files/change", "PUT", true, 1_048_577, false)]
    public async Task UploadRouteCapsEnforceExactInlineAndMultipartBoundaries(
        string path,
        string methodName,
        bool multipart,
        int totalBytes,
        bool shouldSucceed)
    {
        ServiceCollection services = new();
        TransportProbeHandler probe = new(responseBytes: 2);
        _ = services.AddFoldersClient(options => options.BaseAddress = BaseAddress)
            .ConfigurePrimaryHttpMessageHandler(() => probe);
        using ServiceProvider provider = services.BuildServiceProvider();
        using HttpClient client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IClient));
        using HttpContent content = multipart
            ? await CreateExactMultipartContentAsync(totalBytes, TestContext.Current.CancellationToken)
            : new ByteArrayContent(new byte[totalBytes]);
        using HttpRequestMessage request = new(new HttpMethod(methodName), path) { Content = content };

        Task<HttpResponseMessage> SendAsync() =>
            client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);

        if (!shouldSucceed)
        {
            FoldersTransportLimitException exception = await Should.ThrowAsync<FoldersTransportLimitException>(SendAsync);
            exception.IsRequest.ShouldBeTrue();
            probe.Calls.ShouldBe(0);
            return;
        }

        using HttpResponseMessage response = await SendAsync();
        probe.Calls.ShouldBe(1);
        probe.LastRequestBytes.ShouldBe(totalBytes);
    }

    private static async Task<MultipartFormDataContent> CreateExactMultipartContentAsync(int totalBytes, CancellationToken cancellationToken)
    {
        const string boundary = "hexalith-fixed-boundary";
        int framingOverhead;
        using (MultipartFormDataContent probe = new(boundary))
        {
            probe.Add(new ByteArrayContent([]), "content");
            byte[] emptyFramed = await probe.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            framingOverhead = emptyFramed.Length;
        }

        MultipartFormDataContent multipart = new(boundary);
        multipart.Add(new ByteArrayContent(new byte[totalBytes - framingOverhead]), "content");
        return multipart;
    }
}

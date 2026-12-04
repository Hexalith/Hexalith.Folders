using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Controllers;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ErrorHandling;
using Hexalith.EventStore.Server.DomainServices;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.EventStore;
using Hexalith.Folders.Server;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.EventStore.Tests;

/// <summary>Guards the real command host's safe-denial registration and handler ordering.</summary>
public sealed partial class FoldersEventStoreHostCompositionTests
{
    /// <summary>Exercises the real Gateway's configuration-driven originating authority capture.</summary>
    [Fact]
    public void GatewayEntryPointEnrollsExactlyThePublicFoldersQueryAuthorities()
    {
        using FoldersEventStoreHostFactory factory = new();
        IConfiguration configuration = factory.Services.GetRequiredService<IConfiguration>();
        string[] queryTypes = FoldersRuntimeCatalogDeclarations.Operations
            .Where(operation => operation is { Kind: "query", Ingress: "public" })
            .Select(operation => operation.MessageType!).Order(StringComparer.Ordinal).ToArray();
        queryTypes.Length.ShouldBe(17);
        configuration.GetSection("Authentication:QueryAuthority:RequiredQueries:folders").GetChildren()
            .Select(child => child.Value).Order(StringComparer.Ordinal).ShouldBe(queryTypes);

        // The host fixture has no external workload assertion issuer. Exercise the actual SDK capture
        // used by the query controller, with the entry point's configuration and verified identity shape.
        MethodInfo capture = typeof(QueriesController).Assembly
            .GetType("Hexalith.EventStore.Queries.GatewayQueryCallerAuthority", throwOnError: true)!
            .GetMethod("Capture", BindingFlags.Static | BindingFlags.NonPublic).ShouldNotBeNull();
        ClaimsPrincipal principal = new(new ClaimsIdentity(
            [new("sub", "gateway-reader"), new(ClaimTypes.Role, "reader"), new("eventstore:permission", "read_metadata")], "Bearer"));
        foreach (string queryType in queryTypes)
        {
            var authority = capture.Invoke(null, [principal, configuration, "folders", queryType])
                .ShouldBeOfType<QueryCallerAuthority>();
            authority.Origin.ShouldBe("authenticated-caller");
            authority.Roles.ShouldBe(["reader"]);
            authority.Permissions.ShouldBe(["read_metadata"]);
        }

        capture.Invoke(null, [principal, configuration, "folders", "Hexalith.Folders.Queries.GetAuditRecord"]).ShouldBeNull();
    }

    /// <summary>Executes the actual gateway pipeline with its public inventories and distinct human/channel credentials.</summary>
    [Fact]
    public async Task CommandHostEnrollsHttpSecurityAndSeparatesHumanDocumentationFromSidecarCallbacks()
    {
        using FoldersEventStoreHostFactory factory = new(enableSignalR: true);
        using HttpClient client = factory.CreateClient();
        factory.Services.GetServices<IHostedService>().ShouldContain(static service => service.GetType().Name == "EventStoreHttpHostSecurityStartupValidator");
        factory.Services.GetServices<IHostedService>().ShouldContain(static service => service.GetType().Name == "EventStoreAuthorizationStartupValidator");
        Endpoint[] endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.ToArray();
        (await EventStoreHttpEndpointInventory.ValidateAsync(endpoints, factory.Services).ConfigureAwait(true)).ShouldBeEmpty();
        EventStoreDomainServiceEndpointInventory.Validate(endpoints, null).ShouldBeEmpty();

        foreach (string route in new[] { "/swagger/index.html", "/openapi/v1.json" })
        {
            using HttpResponseMessage anonymous = await client.GetAsync(route, TestContext.Current.CancellationToken).ConfigureAwait(true);
            anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using HttpRequestMessage channel = new(HttpMethod.Get, route);
            channel.Headers.Add(DaprAppChannelToken.HeaderName, FoldersEventStoreHostFactory.ChannelToken);
            using HttpResponseMessage channelResponse = await client.SendAsync(channel, TestContext.Current.CancellationToken).ConfigureAwait(true);
            channelResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        foreach (string route in new[] { "/swagger/index.html", "/hubs/projection-changes/negotiate?negotiateVersion=1" })
        {
            using HttpRequestMessage human = new(route.Contains("negotiate", StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Get, route);
            human.Headers.Authorization = new("Bearer", HumanToken());
            using HttpResponseMessage response = await client.SendAsync(human, TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, route);
        }

        foreach (string credential in new[] { "absent", "channel", "workload", "mixed" })
        {
            using HttpRequestMessage request = new(HttpMethod.Post, "/hubs/projection-changes/negotiate?negotiateVersion=1");
            if (credential is "channel" or "mixed") request.Headers.Add(DaprAppChannelToken.HeaderName, FoldersEventStoreHostFactory.ChannelToken);
            if (credential is "workload" or "mixed") request.Headers.Authorization = new("Bearer", HumanToken(workload: credential == "workload"));
            if (credential == "mixed") request.Headers.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, HumanToken(workload: true));
            using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        }

        foreach (string credential in new[] { "absent", "wrong", "human", "channel" })
        {
            using HttpRequestMessage discovery = new(HttpMethod.Get, "/dapr/subscribe");
            if (credential is "wrong" or "channel")
                discovery.Headers.Add(DaprAppChannelToken.HeaderName, credential == "channel" ? FoldersEventStoreHostFactory.ChannelToken : "wrong-channel");
            if (credential == "human") discovery.Headers.Authorization = new("Bearer", HumanToken());
            using HttpResponseMessage response = await client.SendAsync(discovery, TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(credential == "channel" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, credential);
        }
    }

    /// <summary>Executes the entry point's ordered handler chain for every trusted denial status.</summary>
    /// <param name="status">The closed downstream denial status.</param>
    /// <param name="code">The public gateway category.</param>
    /// <param name="type">The shared EventStore problem type.</param>
    /// <param name="title">The public safe denial title.</param>
    /// <param name="retryable">Whether the denial can be retried.</param>
    [Theory]
    [InlineData(401, "authentication_failure", "https://hexalith.io/problems/authentication-required", "Authentication required", false)]
    [InlineData(403, "authorization_denied", "https://hexalith.io/problems/forbidden", "Authorization denied", false)]
    [InlineData(404, "not_found_to_caller", "https://hexalith.io/problems/not-found", "Resource not available", false)]
    [InlineData(503, "read_model_unavailable", "https://hexalith.io/problems/service-unavailable", "Read model unavailable", true)]
    public async Task CommandHostUsesTheSharedSafeDenialHandlerBeforeItsGlobalFallback(
        int status, string code, string type, string title, bool retryable)
    {
        using FoldersEventStoreHostFactory factory = new();
        IExceptionHandler[] handlers = [.. factory.Services.GetServices<IExceptionHandler>()];
        int shared = Array.FindIndex(handlers, static handler => handler is DomainServiceSafeDenialExceptionHandler);
        int fallback = Array.FindIndex(handlers, static handler => handler is GlobalExceptionHandler);
        shared.ShouldBeGreaterThanOrEqualTo(0);
        fallback.ShouldBeGreaterThan(shared);
        handlers.OfType<DomainServiceSafeDenialExceptionHandler>().ShouldHaveSingleItem();

        using MemoryStream body = new();
        DefaultHttpContext context = new() { RequestServices = factory.Services };
        context.Response.Body = body;
        IExceptionHandler? handledBy = await HandleAsync(handlers, context, new DomainServiceSafeDenialException(status))
            .ConfigureAwait(true);

        handledBy.ShouldBeSameAs(handlers[shared]);
        context.Response.StatusCode.ShouldBe(status);
        context.Response.ContentType.ShouldBe("application/problem+json");
        body.Position = 0;
        using JsonDocument document = await JsonDocument.ParseAsync(body,
            cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true);
        JsonElement problem = document.RootElement;
        problem.GetProperty("status").GetInt32().ShouldBe(status);
        problem.GetProperty("type").GetString().ShouldBe(type);
        problem.GetProperty("title").GetString().ShouldBe(title);
        problem.GetProperty("category").GetString().ShouldBe(code);
        problem.GetProperty("code").GetString().ShouldBe(code);
        problem.GetProperty("retryable").GetBoolean().ShouldBe(retryable);
        problem.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        problem.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["category", "code", "details", "retryable", "status", "title", "type"]);
    }

    /// <summary>Does not rewrite an aborted or already-started command response.</summary>
    /// <param name="started">Whether the response is already on the wire instead of the request having been aborted.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CommandDenialDoesNotWriteToAnUnwritableResponse(bool started)
        => AssertDenialDoesNotWriteAsync<UnwritableDomainServiceDenialExceptionHandler>(started,
            new DomainServiceSafeDenialException(StatusCodes.Status503ServiceUnavailable));

    private static async Task AssertDenialDoesNotWriteAsync<THandler>(bool started, Exception failure)
        where THandler : IExceptionHandler
    {
        using FoldersEventStoreHostFactory factory = new();
        IExceptionHandler[] handlers = [.. factory.Services.GetServices<IExceptionHandler>()];
        using MemoryStream body = new();
        DefaultHttpContext context = new() { RequestServices = factory.Services };
        // ASP.NET Core rethrows before visiting its registered handlers if a response has started.
        // Invoke the ordered registrations directly to verify their own defensive no-write behavior.
        if (started)
        {
            context.Features.Set<IHttpResponseFeature>(new StartedFolderGatewayResponseFeature());
        }

        context.Response.Body = body;
        context.Response.StatusCode = StatusCodes.Status202Accepted;
        context.Response.ContentType = "text/plain";
        context.RequestAborted = new CancellationToken(canceled: !started);

        IExceptionHandler? handledBy = await HandleAsync(handlers, context, failure).ConfigureAwait(true);

        handledBy.ShouldBeOfType<THandler>();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status202Accepted);
        context.Response.ContentType.ShouldBe("text/plain");
        body.Length.ShouldBe(0);
    }

    private static async Task<IExceptionHandler?> HandleAsync(IEnumerable<IExceptionHandler> handlers, HttpContext context,
        Exception exception)
    {
        foreach (IExceptionHandler handler in handlers)
        {
            if (await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken).ConfigureAwait(true))
            {
                return handler;
            }
        }

        return null;
    }

    private static string HumanToken(bool workload = false)
        => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "test-issuer",
            Audience = "eventstore",
            Subject = new ClaimsIdentity(workload
                ? [new Claim("sub", "gateway-composition-workload"), new Claim(EventStoreWorkloadAuthenticationDefaults.WorkloadClaimType, "caller")]
                : [new Claim("sub", "gateway-composition-human")]),
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes("test-signing-key-with-at-least-thirty-two-bytes")), SecurityAlgorithms.HmacSha256),
        });
}

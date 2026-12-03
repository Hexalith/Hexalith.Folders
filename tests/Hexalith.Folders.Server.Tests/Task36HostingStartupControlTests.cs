using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Hexalith.Folders.Providers.Shared;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Shouldly;
using Task36FoldObserver;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Qualifies the lifecycle-only opt-out without changing host services or fold evidence.</summary>
[Collection("Task36 fold observation")]
public sealed class Task36HostingStartupControlTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("false", true)]
    [InlineData("invalid", true)]
    [InlineData("TRUE", true)]
    [InlineData(" true", true)]
    [InlineData("1", true)]
    [InlineData("true", false)]
    public async Task EventStoreRetainsItsServicesAndNoFoldObserverWhileOnlyExactTrueDisablesLifecycle(string? disabled, bool expected)
    {
        string directory = Directory.CreateTempSubdirectory("lifecycle-control-").FullName;
        string path = Path.Combine(directory, "lifecycle.jsonl");
        Dictionary<string, string?> original = SetEnvironment(disabled, path, "");
        WebApplication? app = null;
        LifecycleDiagnosticObserver? observer = null;
        LifecycleDiagnosticTestService existing = new();
        existing.Release.SetResult();
        try
        {
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<IHostedService>(existing);
            ServiceDescriptor registration = builder.Services.Last();
            new Task36HostingStartup().Configure(builder.WebHost);
            app = builder.Build();
            builder.Services.ShouldContain(registration);
            IHostedService[] services = app.Services.GetServices<IHostedService>().ToArray();
            services.ShouldContain(service => ReferenceEquals(service, existing));
            services.OfType<FoldDiagnosticObserver>().ShouldBeEmpty();
            services.OfType<LifecycleDiagnosticObserver>().Count().ShouldBe(expected ? 1 : 0);
            observer = services.OfType<LifecycleDiagnosticObserver>().SingleOrDefault();

            await app.StartAsync(TestContext.Current.CancellationToken);
            await app.StopAsync(TestContext.Current.CancellationToken);
            existing.Stopping.Task.IsCompletedSuccessfully.ShouldBeTrue();
            await app.DisposeAsync();
            app = null;
            if (observer is not null)
            {
                await observer.Completion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                JsonElement[] records = File.ReadAllLines(path).Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
                records.ShouldContain(record => record.GetProperty("phase").GetString() == "observer_registered");
                records.ShouldContain(record => record.GetProperty("phase").GetString() == "application_stopped");
            }
            else File.Exists(path).ShouldBeFalse();
        }
        finally
        {
            if (app is not null) await app.DisposeAsync();
            if (observer is not null)
                await observer.Completion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            RestoreEnvironment(original);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("true")]
    public async Task FoldersKeepsMandatoryFoldObservationWithNoLifecyclePathRegardlessOfTheOptionalFlag(string? disabled)
    {
        string directory = Directory.CreateTempSubdirectory("fold-control-").FullName;
        string path = Path.Combine(directory, "fold.jsonl");
        Dictionary<string, string?> original = SetEnvironment(disabled, "", path);
        try
        {
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseTestServer();
            new Task36HostingStartup().Configure(builder.WebHost);
            await using WebApplication app = builder.Build();
            IHostedService[] services = app.Services.GetServices<IHostedService>().ToArray();
            services.OfType<FoldDiagnosticObserver>().Count().ShouldBe(1);
            services.OfType<LifecycleDiagnosticObserver>().ShouldBeEmpty();
            await app.StartAsync(TestContext.Current.CancellationToken);
            using DiagnosticListener listener = new(FoldDiagnosticObserver.ListenerName);
            listener.IsEnabled(FoldDiagnosticObserver.EventName).ShouldBeTrue();
            listener.Write(FoldDiagnosticObserver.EventName, new KeyValuePair<string, long>("folder-control", 7));
            JsonElement[] records = File.ReadAllLines(path).Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
            records.ShouldContain(record => record.GetProperty("action").GetString() == "registered");
            JsonElement fold = records.Single(record => record.GetProperty("action").GetString() == "fold");
            fold.GetProperty("source").GetString().ShouldBe("folder-control");
            fold.GetProperty("position").GetInt64().ShouldBe(7);
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            RestoreEnvironment(original);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DisposableProviderObserverMapsOnlyItsExactHostAndPort()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using TcpListener origin = new(IPAddress.Loopback, 0);
        origin.Start();
        int port = ((IPEndPoint)origin.LocalEndpoint).Port;
        Dictionary<string, string?> original = SetEnvironment(null, "", "");
        try
        {
            Environment.SetEnvironmentVariable("FOLDERS_TASK36_PROVIDER_FIXTURE_PORT", port.ToString(CultureInfo.InvariantCulture));
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddFoldersProviderReadiness();
            new Task36HostingStartup().Configure(builder.WebHost);
            await using WebApplication app = builder.Build();
            ProviderDestinationPolicy policy = app.Services.GetRequiredService<ProviderDestinationPolicy>();
            using HttpClient client = new(policy.CreateHandler());
            Uri fixture = new UriBuilder(Uri.UriSchemeHttps, Task36ProviderDestination.Host, port).Uri;
            Uri literal = new UriBuilder(Uri.UriSchemeHttps, "127.0.0.1", port).Uri;
            Uri unrelated = new UriBuilder(Uri.UriSchemeHttps, "other.fixture.test", port).Uri;
            Uri wrongPort = new UriBuilder(Uri.UriSchemeHttps, Task36ProviderDestination.Host, port == 443 ? 8443 : 443).Uri;
            foreach (Uri prohibited in new[] { literal, unrelated, wrongPort })
            {
                Exception denial = await Should.ThrowAsync<Exception>(() => client.GetAsync(prohibited, token));
                ProviderDestinationProhibitedException.IsDenial(denial).ShouldBeTrue();
            }

            Task<HttpResponseMessage> request = client.GetAsync(fixture, token);
            using (TcpClient connection = await origin.AcceptTcpClientAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(5), token))
            {
                connection.GetStream().CanRead.ShouldBeTrue();
            }

            // A raw listener terminates TLS. Only the exact fixture authority reached the socket.
            HttpRequestException unavailable = await Should.ThrowAsync<HttpRequestException>(() => request);
            ProviderDestinationProhibitedException.IsDenial(unavailable).ShouldBeFalse();
        }
        finally
        {
            RestoreEnvironment(original);
        }
    }

    private static Dictionary<string, string?> SetEnvironment(string? disabled, string shutdown, string fold)
    {
        Dictionary<string, string?> values = new()
        {
            ["FOLDERS_TASK36_LIFECYCLE_DIAGNOSTICS_DISABLED"] = disabled,
            ["FOLDERS_TASK36_SHUTDOWN_LOG"] = shutdown,
            ["FOLDERS_TASK36_FOLD_LOG"] = fold,
            ["FOLDERS_CONTENT_QUALIFICATION_CLOCK"] = null,
            ["FOLDERS_TASK36_PROVIDER_FIXTURE_PORT"] = null,
        };
        Dictionary<string, string?> original = values.Keys.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        foreach (var value in values) Environment.SetEnvironmentVariable(value.Key, value.Value);
        return original;
    }

    private static void RestoreEnvironment(Dictionary<string, string?> original)
    {
        foreach (var value in original) Environment.SetEnvironmentVariable(value.Key, value.Value);
    }
}

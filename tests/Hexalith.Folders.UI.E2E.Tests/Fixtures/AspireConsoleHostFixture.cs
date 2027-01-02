namespace Hexalith.Folders.UI.E2E.Tests.Fixtures;

using System.Diagnostics;
using System.Net.Http;

using Hexalith.Folders.UI;
using Hexalith.Folders.UI.Components;
using Hexalith.Folders.UI.Configuration;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

using Xunit;

/// <summary>
/// Stands up the Folders operations console deterministically for the UI E2E lane. The fixture
/// boots <see cref="Hexalith.Folders.UI"/> directly on Kestrel against a random localhost port
/// with <c>Folders:Authentication:Mode=hermetic-test</c> and the <c>Test</c> environment. Aspire
/// orchestration (Keycloak, sidecars, EventStore) is intentionally bypassed — the Story 6.2 smoke
/// only renders the home page and does not exercise projection calls, so a full distributed-host
/// boot would add flakiness without verifying anything new.
/// </summary>
/// <remarks>
/// Honors AC #6's "hermetic-test branch is rejected at boot unless ASPNETCORE_ENVIRONMENT in
/// {Development, Test}" gate by setting the environment to <c>Test</c> at boot.
/// </remarks>
public class AspireConsoleHostFixture : IAsyncLifetime
{
    private WebApplication? _app;
    private Uri? _baseAddress;

    public Uri BaseAddress => _baseAddress
        ?? throw new InvalidOperationException("AspireConsoleHostFixture has not completed InitializeAsync.");

    public async ValueTask InitializeAsync()
    {
        WebApplicationOptions options = new()
        {
            EnvironmentName = CompositionRoot.TestEnvironmentName,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        };
        WebApplicationBuilder builder = WebApplication.CreateBuilder(options);

        builder.Host.UseDefaultServiceProvider(o => o.ValidateScopes = true);
        builder.Host.ConfigureHostOptions(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{FoldersAuthenticationOptions.SectionName}:Mode"] = FoldersAuthenticationOptions.HermeticTestMode,

            // Point the typed SDK at a valid-but-unreachable loopback address. Aspire (EventStore / sidecars /
            // the Folders REST service) is intentionally bypassed in this hermetic host, so the SDK has no
            // backend to call. Without a base address the SDK would throw an *uncaught* InvalidOperationException
            // ("BaseAddress must be set") and the SDK-backed pages would 500 during prerender. With a configured-
            // but-unreachable base address the read fails as HttpRequestException (connection refused) — the
            // realistic transport-failure mode the pages catch (e.g. AuditTrail.razor.cs) to degrade to the §3.8
            // read-model-unavailable state, so the page root + single <h1> still render (HTTP 200, no crash).
            // Port 1 on loopback is closed, so the failure is immediate (no hang on a routing timeout).
            ["Folders:Client:BaseAddress"] = "http://127.0.0.1:1/",
            ["Folders:Ingress:PermitLimit"] = "10000",
            ["Folders:Ingress:ConcurrencyLimit"] = "1000",
        });

        // Bind Kestrel to a random localhost port so Playwright can hit the running host.
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        // The Test environment does not load the static web assets manifest automatically; without this call
        // the host answers stylesheets and _framework/blazor.web.js with an empty 200 and no circuit starts.
        builder.WebHost.UseStaticWebAssets();

        builder.AddFoldersUiHost();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.Configure<LoggerFilterOptions>(static options =>
        {
            string? consoleProvider = typeof(ConsoleLoggerProvider).FullName;
            options.Rules.Add(new LoggerFilterRule(consoleProvider, "Microsoft.AspNetCore", LogLevel.Warning, null));
            options.Rules.Add(new LoggerFilterRule(consoleProvider, "Microsoft.Hosting", LogLevel.Warning, null));
            options.Rules.Add(new LoggerFilterRule(consoleProvider, "Microsoft.Extensions.Hosting", LogLevel.Warning, null));
        });

        WebApplication app = builder.Build();
        app.UseUiPipeline();

        await app.StartAsync().ConfigureAwait(false);
        _app = app;

        Microsoft.AspNetCore.Hosting.Server.IServer server = app.Services
            .GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
        Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature? addresses = server.Features
            .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>();
        string? address = addresses?.Addresses.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(address))
        {
            throw new InvalidOperationException("Kestrel did not surface a server address.");
        }

        _baseAddress = new Uri(address, UriKind.Absolute);

        // Lightweight readiness probe — Kestrel reports ready before /api/_blazor is reachable.
        using HttpClient probe = new() { Timeout = TimeSpan.FromSeconds(2) };
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(30))
        {
            try
            {
                using HttpResponseMessage response = await probe
                    .GetAsync(new Uri(_baseAddress, "/alive"))
                    .ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Retry briefly while Kestrel finalizes startup.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100)).ConfigureAwait(false);
        }

        throw new InvalidOperationException("Operations console did not reach a ready state within 30 seconds.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync().ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }
}

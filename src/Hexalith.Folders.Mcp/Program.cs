using System.Reflection;

using Hexalith.Folders.AdapterCore;
using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Mcp.Composition;
using Hexalith.Folders.Mcp.Configuration;
using Hexalith.Folders.Mcp.Credentials;
using Hexalith.Folders.Mcp.Infrastructure;
using Hexalith.Folders.Mcp.Tooling;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// Logging to stderr only — stdout is reserved for the MCP JSON-RPC protocol channel.
builder.Logging.ClearProviders();
// Do not forward framework request dumps, exception details, or the host's local content root.
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Extensions.Hosting.Internal.Host", LogLevel.None);
builder.Logging.AddFilter("ModelContextProtocol", LogLevel.None);

// Resolve the transport endpoint (config error → fail fast at startup; the tool-call path then always has
// a valid client). Token resolution is intentionally NOT fail-fast: per AC #7 a missing token surfaces as
// a per-tool credential_missing failure rather than a startup crash.
string? baseAddress = Environment.GetEnvironmentVariable("HEXALITH_FOLDERS_BASE_ADDRESS")
    ?? builder.Configuration[$"{FoldersMcpOptions.SectionName}:baseAddress"];

if (string.IsNullOrWhiteSpace(baseAddress)
    || !Uri.TryCreate(baseAddress, UriKind.Absolute, out Uri? baseUri)
    || !BearerTransportPolicy.IsAllowed(baseUri))
{
    await Console.Error.WriteLineAsync(
        BearerTransportPolicy.RejectionMessage)
        .ConfigureAwait(false);
    return 1;
}

// Auth config values feed the resolver, which layers HEXALITH_TOKEN / HEXALITH_FOLDERS_AUTH_TOKENFILE on top.
// Validate any existing configured TokenFile at startup (exit 1 on unsafe; absent stays non-fatal per AC #7).
FoldersMcpAuthOptions auth = new()
{
    Token = builder.Configuration[$"{FoldersMcpOptions.SectionName}:auth:token"],
    TokenFile = builder.Configuration[$"{FoldersMcpOptions.SectionName}:auth:tokenFile"],
};
McpCredentialResolver credentialResolver = new(auth);
try
{
    credentialResolver.ValidateConfiguredTokenFileAtStartup();
}
catch (UnsafeCredentialFileException)
{
    await Console.Error.WriteLineAsync(CredentialFileConstants.RejectionMessage)
        .ConfigureAwait(false);
    return 1;
}

builder.Services.AddSingleton(credentialResolver);

// Typed SDK client over the configured endpoint, with the bearer token attached by a DelegatingHandler
// (the module never owns auth — Story 5.1/5.2 pattern). Dependency direction stays MCP → Client → Contracts.
FoldersClientRegistration.Register(builder.Services, baseUri);

builder.Services.AddTransient<ToolPipeline>();

string version = Assembly.GetExecutingAssembly()
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
    ?.InformationalVersion ?? "0.0.0";

using Stream stdin = Console.OpenStandardInput();
using Stream stdout = Console.OpenStandardOutput();
using BoundedStdioInput input = new(stdin);
builder.Services
    .AddMcpServer(options => options.ServerInfo = new()
    {
        Name = "hexalith-folders",
        Version = version,
        Description = "Hexalith Folders MCP server — tools and resources for the canonical folder lifecycle, wrapping the Folders SDK with cross-adapter behavioral parity (idempotency/correlation/task-id sourcing, canonical failure kinds, metadata-only output).",
    })
    .WithStreamServerTransport(input, stdout)
    .WithToolsFromAssembly()
    .WithResourcesFromAssembly();

try
{
    await builder.Build().RunAsync().ConfigureAwait(false);
}
catch (Exception) when (input.LimitExceeded)
{
    // The host can wrap the transport exception during shutdown. Report only the bounded reason.
}

if (input.LimitExceeded)
{
    await Console.Error.WriteLineAsync("input_limit_exceeded").ConfigureAwait(false);
    return 69;
}

return 0;

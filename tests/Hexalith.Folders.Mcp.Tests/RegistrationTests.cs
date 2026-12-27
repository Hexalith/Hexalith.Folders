using System.Linq;

using Hexalith.Folders.Mcp.Tooling;
using Hexalith.Folders.Parity.Testing;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Server;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Mcp.Tests;

/// <summary>
/// Verifies the MCP SDK discovers the full tool and resource surface from the assembly attributes without
/// throwing (this validates the <c>[McpServerTool]</c>/<c>[McpServerResource]</c> wiring, including the
/// resource URI templates, at test time rather than only at server start).
/// </summary>
public sealed class RegistrationTests
{
    [Fact]
    public void DiscoversAllToolsAndTwoResources()
    {
        ServiceCollection services = [];
        services
            .AddMcpServer()
            .WithToolsFromAssembly(typeof(ToolPipeline).Assembly)
            .WithResourcesFromAssembly(typeof(ToolPipeline).Assembly);

        using ServiceProvider provider = services.BuildServiceProvider();

        // Keep the MCP tool surface 1:1 with the canonical operation spine declared in the parity oracle.
        provider.GetServices<McpServerTool>().Count().ShouldBe(ParityScenarios.ExpectedOperationCount);
        provider.GetServices<McpServerResource>().Count().ShouldBe(2);
    }
}

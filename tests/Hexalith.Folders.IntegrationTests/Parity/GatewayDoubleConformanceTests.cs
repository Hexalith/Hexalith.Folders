using System.Text.RegularExpressions;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.Folders.Testing.Paths;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.IntegrationTests.Parity;

/// <summary>Enforces a closed inventory of test gateway implementations and dynamic proxies.</summary>
public sealed class GatewayDoubleConformanceTests
{
    private const string Server = "tests/Hexalith.Folders.Server.Tests/";
    private const string Testing = "src/Hexalith.Folders.Testing/Gateway/";

    private static readonly string[] Allowed =
    [
        Testing + "InProcessRejectionPropagatingGatewayClient.cs#InProcessRejectionPropagatingGatewayClient",
        Testing + "RecordingEventStoreGatewayClient.cs#RecordingEventStoreGatewayClient",

        // Deliberate failure and no-call sentinels.
        Server + "ConfigureProviderBindingEndpointTests.cs#ThrowingEventStoreGatewayClient",
        Server + "WorkspaceCleanupStatusEndpointTests.cs#UnsupportedGatewayClient",
        Server + "WorkspaceStatusEndpointTests.cs#UnsupportedGatewayClient",
        "tests/Hexalith.Folders.IntegrationTests/Routing/RoutingModeTestHost.cs#Substitute.For",

        // Read-only source proofs, including the opt-in provisioning build.
        Server + "CurrentSdkSourceHeadBoundaryTests.cs#SourceHeadBoundaryProxy.Create",
        Server + "Provisioning/ProvisioningQualificationStreams.cs#ProvisioningQualificationStreams",
        "tests/shared/OperationalStatus/OperationalStatusNativeSource.cs#OperationalStatusNativeSource",

        // Stateful content fixtures own stream/status simulation and native actor outcomes.
        // Neither supplies generic gateway acceptance evidence.
        Server + "WorkspaceContentProductionGateway.cs#WorkspaceContentProductionGateway",
        "tests/shared/NativeContent/NativeContentGateway.cs#NativeContentGateway",
    ];

    // Scan source to include conditional builds and linked files across test assemblies. Match the
    // declaration name as well as its path so a second double in an allowed file also fails.
    private static readonly Regex Declaration = new(
        @"\b(?:record\s+(?:class\s+|struct\s+)?|class\s+|struct\s+|interface\s+)(?<name>@?\w+)[^;{}]*?:[^;{}]*?\bIEventStoreGatewayClient\b"
        + @"|\busing\s+(?<name>\w+)\s*=[^;{}]*?\bIEventStoreGatewayClient\b"
        // Match proxy factories, including NSubstitute's additional interfaces in any argument position.
        + @"|\b(?<name>(?:\w+\.)?(?:For|ForPartsOf|ForTypeForwardingTo|Create|Mock|Fake))\s*<\s*"
        + @"(?:[\w.:<>\s?]+,\s*)*(?:global::)?(?:\w+\.)*IEventStoreGatewayClient\b"
        + @"|\b(?<name>typeof)\s*\(\s*(?:global::)?(?:\w+\.)*IEventStoreGatewayClient\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        TimeSpan.FromSeconds(2));

    /// <summary>Detects missing exceptions and new implementations anywhere in module or test source.</summary>
    [Fact]
    public void OnlyNamedGatewayDoublesAreAllowed()
    {
        string root = RepositoryTestPaths.FindRootFromAppBaseOrCurrentDirectory().ShouldNotBeNull();
        var actual = new List<string>();
        foreach (string tree in new[] { "src", "tests" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, tree), "*.cs", SearchOption.AllDirectories))
            {
                string path = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (path.Split('/').Any(static part => part is "bin" or "obj"))
                {
                    continue;
                }

                actual.AddRange(FindDoubles(path, File.ReadAllText(file)));
            }
        }

        actual.Order(StringComparer.Ordinal).ShouldBe(Allowed.Order(StringComparer.Ordinal));
    }

    /// <summary>Exercises the guard with unapproved declarations in an otherwise approved file.</summary>
    /// <param name="source">A synthetic declaration using the gateway placeholder.</param>
    [Theory]
    [InlineData("sealed class Local : $Gateway { }")]
    [InlineData("sealed class Replace : $Gateway { }")]
    [InlineData("record Local(int value)\n : Base, global::Hexalith.EventStore.Client.Gateway.$Gateway;")]
    [InlineData("using Alias = Hexalith.EventStore.Client.Gateway.$Gateway; class Local : Alias { }")]
    [InlineData("var local = Substitute.For<$Gateway>();")]
    [InlineData("var local = Substitute.For<IOrganizationStreamSequenceReader, $Gateway>();")]
    [InlineData("var local = NSubstitute.Substitute.For<IDisposable, IOrganizationStreamSequenceReader,\n global::Hexalith.EventStore.Client.Gateway.$Gateway>();")]
    [InlineData("var local = DispatchProxy.Create<$Gateway, Proxy>();")]
    public void AdHocGatewayWouldFailTheAllowlist(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        string input = source.Replace("$Gateway", nameof(IEventStoreGatewayClient), StringComparison.Ordinal);
        string offender = FindDoubles(Server + "WorkspaceStatusEndpointTests.cs", input).ShouldHaveSingleItem();
        Allowed.ShouldNotContain(offender);
    }

    /// <summary>Ordinary gateway consumers do not declare or create a double.</summary>
    /// <param name="source">A synthetic consumer using the gateway placeholder.</param>
    [Theory]
    [InlineData("IEnumerable<$Gateway> gateways = [];")]
    [InlineData("var gateway = services.GetService<$Gateway>();")]
    public void GatewayConsumersAreIgnored(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        string input = source.Replace("$Gateway", nameof(IEventStoreGatewayClient), StringComparison.Ordinal);
        FindDoubles(Server + "WorkspaceStatusEndpointTests.cs", input).ShouldBeEmpty();
    }

    private static IEnumerable<string> FindDoubles(string path, string source)
    {
        if (!source.Contains(nameof(IEventStoreGatewayClient), StringComparison.Ordinal))
        {
            yield break;
        }

        foreach (Match match in Declaration.Matches(source))
        {
            yield return path + "#" + match.Groups["name"].Value;
        }
    }
}

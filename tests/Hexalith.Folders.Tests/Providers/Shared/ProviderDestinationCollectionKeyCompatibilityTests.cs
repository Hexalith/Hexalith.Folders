using System.Text.Json;

using Hexalith.Folders.Providers.Shared;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Providers.Shared;

/// <summary>Verifies the supported and compatibility configuration shapes for provider destinations.</summary>
public sealed class ProviderDestinationCollectionKeyCompatibilityTests
{
    private const string Host = "forgejo.example.test";
    private const string Address = "10.0.0.2";
    private const string PortKey = "fixture-port-entry";
    private const string ApprovalKey = "fixture-approval-entry";
    private const string InvalidValue = "synthetic-invalid-configuration-value";

    /// <summary>Checks that both input shapes bind the same policy values.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DestinationCollectionsBindTheSameValuesForIndexedAndNamedChildren(bool namedChildren)
    {
        using MemoryStream settings = DestinationSettings(namedChildren, 8443, Address);
        using ConfigurationManager configuration = new();
        configuration.AddJsonStream(settings);
        using ServiceProvider provider = CreateProvider(configuration);

        FoldersProviderDestinationOptions options = provider.GetRequiredService<IOptions<FoldersProviderDestinationOptions>>().Value;
        options.AllowedPorts.ShouldBe([8443]);
        ProviderPrivateDestinationException approval = options.PrivateDestinations.ShouldHaveSingleItem();
        approval.DeploymentName.ShouldBe("fixture-deployment");
        approval.Host.ShouldBe(Host);
        approval.Port.ShouldBe(8443);
        approval.Addresses.ShouldBe([Address]);
        ProviderDestinationPolicy policy = provider.GetRequiredService<ProviderDestinationPolicy>();
        policy.TryCanonicalize(new Uri($"https://{Host}:8443/"), out _).ShouldBeTrue();
        policy.TryCanonicalize(new Uri($"https://{Host}/"), out _).ShouldBeFalse();
    }

    /// <summary>Checks bounded rejection of invalid ports and approval addresses for both input shapes.</summary>
    [Theory]
    [InlineData(false, "port", InvalidValue)]
    [InlineData(false, "port", "65536")]
    [InlineData(false, "address", InvalidValue)]
    [InlineData(true, "port", InvalidValue)]
    [InlineData(true, "port", "65536")]
    [InlineData(true, "address", InvalidValue)]
    public void DestinationCollectionsRejectInvalidValuesWithoutEchoingKeysOrValues(bool namedChildren, string field, string invalidValue)
    {
        bool invalidPort = string.Equals(field, "port", StringComparison.Ordinal);
        using MemoryStream settings = DestinationSettings(namedChildren, invalidPort ? invalidValue : 8443, invalidPort ? Address : invalidValue);
        using ConfigurationManager configuration = new();
        configuration.AddJsonStream(settings);
        using ServiceProvider provider = CreateProvider(configuration);

        OptionsValidationException failure = Should.Throw<OptionsValidationException>(
            () => provider.GetRequiredService<ProviderDestinationPolicy>());
        failure.Failures.ShouldBe(["Provider destination settings are malformed."]);
        string diagnostic = failure.ToString();
        diagnostic.ShouldNotContain(invalidValue);
        diagnostic.ShouldNotContain(PortKey);
        diagnostic.ShouldNotContain(ApprovalKey);
    }

    private static ServiceProvider CreateProvider(IConfiguration configuration)
    {
        ServiceCollection services = new();
        services.AddSingleton(configuration);
        services.AddFoldersProviderReadiness();
        return services.BuildServiceProvider();
    }

    private static MemoryStream DestinationSettings(bool namedChildren, object port, string address)
    {
        var approval = new
        {
            DeploymentName = "fixture-deployment",
            Host,
            Port = 8443,
            Addresses = new[] { address },
            EgressRuleReference = "fixture-egress",
            SecurityReviewReference = "fixture-security",
            ArchitectureReviewReference = "fixture-architecture",
            SponsorApprovalReference = "fixture-sponsor",
        };
        object allowedPorts = namedChildren ? new Dictionary<string, object> { [PortKey] = port } : new[] { port };
        object privateDestinations = namedChildren ? new Dictionary<string, object> { [ApprovalKey] = approval } : new[] { approval };
        return new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Folders = new
            {
                Providers = new
                {
                    Destination = new { approval.DeploymentName, AllowedPorts = allowedPorts, PrivateDestinations = privateDestinations },
                },
            },
        }));
    }
}

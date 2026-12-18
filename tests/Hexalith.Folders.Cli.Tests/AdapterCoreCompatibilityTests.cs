using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Hexalith.Folders.Cli.Commands;
using Hexalith.Folders.Cli.Composition;
using Hexalith.Folders.Cli.Credentials;
using Hexalith.Folders.Cli.Errors;
using Hexalith.Folders.Cli.Infrastructure;
using Hexalith.Folders.Cli.Rendering;
using Hexalith.Folders.Cli.Tests.TestSupport;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using NSubstitute;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Cli.Tests;

/// <summary>Pins the adapter mechanics before their shared-source extraction.</summary>
public sealed class AdapterCoreCompatibilityTests
{
    [Fact]
    public void UntrustedLabelsAreNeverEmittedToTheTransport()
    {
        foreach (string value in UntrustedContentSamples.Values)
        {
            MetadataOnlyJson.Serialize(new { Label = value }).ShouldContain("[redacted]");
        }
    }

    [Fact]
    public void MetadataSerializationPreservesNestedFilteringAndFormatting()
    {
        object value = new { DisplayName = "visible", Missing = (string?)null, Child = new { CONTENTBYTES = "secret", InlineContent = "secret", StreamDescriptor = "secret", Count = 2 } };

        MetadataOnlyJson.Serialize(value).ShouldBe("{\n  \"displayName\": \"visible\",\n  \"child\": {\n    \"count\": 2\n  }\n}".Replace("\n", Environment.NewLine, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("null")]
    public void OptionalBodyOmissionAndJsonNullConstructAnEmptyBody(string? json)
        => CommandOptions.ReadBody<Dictionary<string, string>>(json).ShouldBeEmpty();

    [Fact]
    public async Task BodyParsingPreservesValuesAndSafeFailureText()
    {
        CommandOptions.ReadBody<Dictionary<string, string>>("  {\"key\":\" value \"}  ")["key"].ShouldBe(" value ");
        Should.Throw<CliUsageException>(() => CommandOptions.ReadBody<Dictionary<string, string>>("{ secret"))
            .Message.ShouldBe("The --request body is not valid JSON for this operation.");
        (await Should.ThrowAsync<CliUsageException>(() => CommandOptions.ReadRequiredBodyAsync<Dictionary<string, string>>(" ", TestContext.Current.CancellationToken)))
            .Message.ShouldBe("The --request body is required for this operation.");
    }

    [Fact]
    public async Task CliBodyFileAndStdinSourcesRetainTheSameParsing()
    {
        string path = System.IO.Path.GetTempFileName();
        try
        {
            const string body = "{\"key\":\" value \"}";
            System.IO.File.WriteAllText(path, body);
            (await CommandOptions.ReadRequiredBodyAsync<Dictionary<string, string>>("@" + path, TestContext.Current.CancellationToken))["key"].ShouldBe(" value ");
            using var stdin = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
            (await CommandOptions.ReadStreamAsync<Dictionary<string, string>>(stdin, TestContext.Current.CancellationToken))["key"].ShouldBe(" value ");
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Fact]
    public void CredentialEnvironmentWinsWithoutReadingLowerSourcesOrTrimming()
    {
        CredentialResolver resolver = new(
            name => name == "HEXALITH_TOKEN" ? "  env-token  " : throw new System.InvalidOperationException("Lower source read"),
            "/unused-credential-file");

        resolver.ResolveToken("flag-token").ShouldBe("  env-token  ");
    }

    [Fact]
    public async Task MutationSourcingPreservesCallerValuesAndProjectsSuccess()
    {
        TestCliConsole console = new();
        IClient client = Substitute.For<IClient>();
        CommandPipeline pipeline = new(new CliDependencies
        {
            Console = console,
            Credentials = new CredentialResolver(_ => null, "/unused-credential-file"),
            ClientFactory = (_, _) => client,
            IdempotencyKeyGenerator = () => throw new InvalidOperationException("Explicit key must win"),
        });
        GlobalOptions global = new("https://folders.invalid/", "token", " caller-correlation ", OutputMode.Json);

        int exit = await pipeline.ExecuteMutationAsync(global, " task ", " key ", true, (_, source, cancellation) =>
        {
            source.CorrelationId.ShouldBe(" caller-correlation ");
            source.TaskId.ShouldBe(" task ");
            source.IdempotencyKey.ShouldBe(" key ");
            cancellation.ShouldBe(TestContext.Current.CancellationToken);
            return Task.FromResult<object?>(new { Count = 1 });
        }, TestContext.Current.CancellationToken);

        exit.ShouldBe(0);
        console.StdOut.Trim().ShouldBe("{\n  \"count\": 1\n}".Replace("\n", Environment.NewLine, StringComparison.Ordinal));
        console.StdErr.ShouldContain("correlation-id:  caller-correlation ");
    }

    [Fact]
    public void CanonicalProjectionVectorsRemainStable()
    {
        ErrorProjection.Project(CanonicalErrorCategory.Idempotency_conflict).ShouldBe(68);
        ErrorProjection.Project(CanonicalErrorCategory.File_policy_unavailable).ShouldBe(72);
        ErrorProjection.Project(CanonicalErrorCategory.Client_configuration_error).ShouldBe(64);
    }

    [Fact]
    public async Task OversizedUtf8JsonAndStdinFailBeforeDeserialization()
    {
        using var stream = new MemoryStream(new byte[100_000]);
        await Should.ThrowAsync<Client.FoldersTransportLimitException>(
            () => CommandOptions.ReadStreamAsync<Dictionary<string, string>>(stream, TestContext.Current.CancellationToken));
        stream.Position.ShouldBe(65_537);
        CliTestHarness harness = new();
        CapturingHttpHandler handler = harness.UseRealClient(System.Net.HttpStatusCode.Accepted, "{}");
        int exit = await harness.RunAsync("folder", "create", "--request", new string('é', 32_769),
            "--base-address", "https://folders.test/", "--token", "test", "--task-id", "task", "--idempotency-key", "key");
        exit.ShouldBe(FoldersExitCodes.ValidationError);
        harness.Console.StdErr.ShouldContain("c4_input_limit_exceeded");
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public async Task RateLimitWithUnexpectedBodyIsSafeAndRetryable()
    {
        CliTestHarness harness = new();
        _ = harness.UseRealClient(System.Net.HttpStatusCode.TooManyRequests, "forbidden-body");
        int exit = await harness.RunAsync("folder", "status", "--folder-id", "folder",
            "--base-address", "https://folders.test/", "--token", "test");
        exit.ShouldBe(FoldersExitCodes.ProviderFailure);
        harness.Console.StdErr.ShouldContain("provider_rate_limited");
        harness.Console.StdErr.ShouldContain("retryable: true");
        harness.Console.StdErr.ShouldNotContain("forbidden-body");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProblemOutputRedactsCorpusValuesAndEncodings(bool json)
    {
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            foreach (string value in new[] { sample.Value, Uri.EscapeDataString(sample.Value), Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(sample.Value)) })
            {
                TestCliConsole console = new();
                ResultRenderer.RenderProblem(console, json ? OutputMode.Json : OutputMode.Human, new ProblemDetails
                {
                    Category = CanonicalErrorCategory.Query_timeout,
                    Code = CanonicalErrorCode.Query_timeout,
                    CorrelationId = value,
                    Message = value,
                });
                console.StdErr.Contains(value, StringComparison.Ordinal).ShouldBeFalse(sample.Id);
                console.StdErr.Contains("[redacted]", StringComparison.Ordinal).ShouldBeTrue(sample.Id);
            }
        }
    }
}

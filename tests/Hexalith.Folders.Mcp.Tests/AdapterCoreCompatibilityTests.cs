using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Mcp.Configuration;
using Hexalith.Folders.Mcp.Credentials;
using Hexalith.Folders.Mcp.Errors;
using Hexalith.Folders.Mcp.Infrastructure;
using Hexalith.Folders.Mcp.Tooling;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using NSubstitute;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Mcp.Tests;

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
        => RequestBody.Read<Dictionary<string, string>>(json).ShouldBeEmpty();

    [Fact]
    public void BodyParsingPreservesValuesAndSafeFailureText()
    {
        RequestBody.Read<Dictionary<string, string>>("  {\"key\":\" value \"}  ")["key"].ShouldBe(" value ");
        Should.Throw<McpUsageException>(() => RequestBody.Read<Dictionary<string, string>>("{ secret"))
            .Message.ShouldBe("The request body is not valid JSON for this operation.");
        Should.Throw<McpUsageException>(() => RequestBody.ReadRequired<Dictionary<string, string>>(" "))
            .Message.ShouldBe("The request body is required for this operation.");
    }

    [Fact]
    public void CredentialEnvironmentWinsWithoutReadingLowerSourcesAndTrims()
    {
        McpCredentialResolver resolver = new(
            new FoldersMcpAuthOptions { Token = "inline", TokenFile = "/unused-token-file" },
            name => name == "HEXALITH_TOKEN" ? "  env-token  " : throw new System.InvalidOperationException("Lower source read"),
            _ => throw new System.InvalidOperationException("Lower source read"));

        resolver.ResolveToken().ShouldBe("env-token");
    }

    [Fact]
    public async Task MutationSourcingPreservesCallerValuesAndProjectsSuccess()
    {
        ToolPipeline pipeline = TestSupport.Pipeline(Substitute.For<IClient>());

        string json = await pipeline.ExecuteMutationAsync(" key ", " task ", " caller-correlation ", (_, source, cancellation) =>
        {
            source.CorrelationId.ShouldBe(" caller-correlation ");
            source.TaskId.ShouldBe(" task ");
            source.IdempotencyKey.ShouldBe(" key ");
            cancellation.ShouldBe(TestContext.Current.CancellationToken);
            return Task.FromResult<object?>(new { Count = 1 });
        }, TestContext.Current.CancellationToken);

        json.ShouldBe("{\n  \"correlationId\": \" caller-correlation \",\n  \"result\": {\n    \"count\": 1\n  }\n}".Replace("\n", Environment.NewLine, StringComparison.Ordinal));
    }

    [Fact]
    public void CanonicalProjectionVectorsRemainStable()
    {
        FailureKindProjection.Project(CanonicalErrorCategory.Idempotency_conflict).ShouldBe("idempotency_conflict");
        FailureKindProjection.Project(CanonicalErrorCategory.File_policy_unavailable).ShouldBe("file_policy_unavailable");
        FailureKindProjection.Project(CanonicalErrorCategory.Client_configuration_error).ShouldBe("client_configuration_error");
    }

    [Fact]
    public async Task RateLimitPreservesValidatedDelayAndSuppressesServerText()
    {
        var pipeline = TestSupport.Pipeline(Substitute.For<IClient>());
        var exception = new HexalithFoldersApiException("forbidden-message", 429, "forbidden-body",
            new Dictionary<string, IEnumerable<string>> { ["retry-after"] = ["17"] }, null!);
        string result = await pipeline.ExecuteQueryAsync(null, false, "corr", (_, _, _) => throw exception,
            TestContext.Current.CancellationToken);

        TestSupport.Kind(result).ShouldBe("provider_rate_limited");
        TestSupport.Parse(result).Value<int>("retryAfterSeconds").ShouldBe(17);
        result.ShouldNotContain("forbidden");
    }

    [Fact]
    public async Task MutationTimeoutRequiresReconciliation()
    {
        var pipeline = TestSupport.Pipeline(Substitute.For<IClient>());
        string result = await pipeline.ExecuteMutationAsync("key", "task", "corr",
            (_, _, _) => throw new TaskCanceledException("private"), TestContext.Current.CancellationToken);
        TestSupport.Parse(result).Value<string>("code").ShouldBe("unknown_provider_outcome");
        TestSupport.Parse(result).Value<bool>("retryable").ShouldBeFalse();
    }

    [Fact]
    public async Task TimeoutAndCancellationAreSafeAndDoNotRetry()
    {
        var pipeline = TestSupport.Pipeline(Substitute.For<IClient>());
        int attempts = 0;
        string result = await pipeline.ExecuteQueryAsync(null, false, "corr", (_, _, _) =>
        {
            attempts++;
            throw new TaskCanceledException("forbidden");
        }, TestContext.Current.CancellationToken);
        TestSupport.Kind(result).ShouldBe("query_timeout");
        result.ShouldNotContain("forbidden");

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        result = await pipeline.ExecuteQueryAsync(null, false, "corr", (_, _, _) =>
        {
            attempts++;
            return Task.FromResult<object?>(null);
        }, canceled.Token);
        TestSupport.Parse(result).Value<bool>("retryable").ShouldBeFalse();
        attempts.ShouldBe(1);
    }

    [Fact]
    public async Task OversizedFrameAndJsonAreRejectedBeforeSdkCalls()
    {
        using var source = new MemoryStream(new byte[1_048_577]);
        using var input = new BoundedStdioInput(source);
        var buffer = new byte[1_048_576];
        (await input.ReadAsync(buffer, TestContext.Current.CancellationToken)).ShouldBe(buffer.Length);
        await Should.ThrowAsync<InvalidDataException>(() => input.ReadAsync(buffer, TestContext.Current.CancellationToken).AsTask());

        var client = Substitute.For<IClient>();
        string result = await TestSupport.Pipeline(client).ExecuteQueryAsync(null, false, "corr",
            (_, _, _) => Task.FromResult<object?>(RequestBody.ReadRequired<Dictionary<string, string>>(new string('é', 32_769))),
            TestContext.Current.CancellationToken);
        TestSupport.Kind(result).ShouldBe("input_limit_exceeded");
        client.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public void MetadataFiltersNestedRawStringsAndPreservesCanonicalEnums()
    {
        const string sentinel = "glpat-0123456789ABCDEFGHIJ";
        string encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(sentinel));
        var raw = new Newtonsoft.Json.Linq.JRaw($"{{\"message\":\"{encoded}\"}}");
        string result = MetadataOnlyJson.Serialize(new { Raw = raw, Kind = "provider_rate_limited", Label = "folder.task.v1" });
        result.ShouldNotContain(encoded);
        result.ShouldContain("[redacted]");
        result.ShouldContain("provider_rate_limited");
        result.ShouldContain("folder.task.v1");
    }

    [Fact]
    public async Task ResultEnvelopeRedactsCorpusValuesAndEncodings()
    {
        var pipeline = TestSupport.Pipeline(Substitute.For<IClient>());
        foreach (AuditLeakageSample sample in AuditLeakageCorpus.Samples)
        {
            foreach (string value in new[] { sample.Value, Uri.EscapeDataString(sample.Value), Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(sample.Value)) })
            {
                string result = await pipeline.ExecuteQueryAsync(null, false, value,
                    (_, _, _) => Task.FromResult<object?>(new { Metadata = value }), TestContext.Current.CancellationToken);
                result.Contains(value, StringComparison.Ordinal).ShouldBeFalse(sample.Id);
                result.Contains("[redacted]", StringComparison.Ordinal).ShouldBeTrue(sample.Id);
            }
        }
    }
}

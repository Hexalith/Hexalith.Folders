using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Mcp.Composition;
using Hexalith.Folders.Mcp.Configuration;
using Hexalith.Folders.Mcp.Credentials;
using Hexalith.Folders.Mcp.Errors;
using Hexalith.Folders.Mcp.Infrastructure;
using Hexalith.Folders.Mcp.Tooling;
using Hexalith.Folders.Tests.Shared.AuditLeakage;

using Microsoft.Extensions.DependencyInjection;

using Newtonsoft.Json.Linq;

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

    [Fact]
    public async Task BoundedStdioInputCancelsPromptlyWhenUnderlyingStreamIgnoresCancellation()
    {
        using BlockingStdinStream memorySource = new();
        using BoundedStdioInput memoryInput = new(memorySource);
        using CancellationTokenSource memoryCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        byte[] memoryBuffer = new byte[64];

        ValueTask<int> memoryRead = memoryInput.ReadAsync(memoryBuffer.AsMemory(), memoryCts.Token);
        await memorySource.ReadStarted.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await memoryCts.CancelAsync();
        _ = await Should.ThrowAsync<OperationCanceledException>(
            () => memoryRead.AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        using BlockingStdinStream arraySource = new();
        using BoundedStdioInput arrayInput = new(arraySource);
        using CancellationTokenSource arrayCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        byte[] arrayBuffer = new byte[64];

        Task<int> arrayRead = arrayInput.ReadAsync(arrayBuffer, 0, arrayBuffer.Length, arrayCts.Token);
        await arraySource.ReadStarted.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await arrayCts.CancelAsync();
        _ = await Should.ThrowAsync<OperationCanceledException>(
            () => arrayRead.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ClosedVocabularySdkEnumsAndCanonicalMessagesAreNotOverRedactedWhileSecretsRemainRedacted()
    {
        ProviderBinding providerBinding = new()
        {
            ProviderBindingRef = "pb_1",
            ProviderFamilyRef = "github",
            CapabilityProfileRef = "cap_1",
            Redaction = ProviderBindingRedaction.Credential_reference_redacted,
            Freshness = SampleFreshness(),
        };
        RepositoryBinding credentialTierBinding = new()
        {
            RepositoryBindingId = "rb_1",
            FolderId = "folder_1",
            ProviderBindingRef = "pb_1",
            BindingState = RepositoryBindingBindingState.Bound,
            SensitiveMetadataTier = SensitiveMetadataTier.Credential_sensitive,
            Freshness = SampleFreshness(),
        };
        RepositoryBinding secretTierBinding = new()
        {
            RepositoryBindingId = "rb_2",
            FolderId = "folder_1",
            ProviderBindingRef = "pb_1",
            BindingState = RepositoryBindingBindingState.Bound,
            SensitiveMetadataTier = SensitiveMetadataTier.Secret,
            Freshness = SampleFreshness(),
        };
        WorkspaceTransitionAttempt transition = new()
        {
            FromState = LifecycleState.Requested,
            EventName = WorkspaceTransitionAttemptEventName.RepositoryBound,
            ToState = LifecycleState.Ready,
        };
        ProviderReadinessOperator readiness = new()
        {
            Audience = ProviderReadinessOperatorAudience.Authorized_operator,
            ProviderBindingRef = "pb_1",
            Status = ProviderReadinessStatus.Degraded,
            SanitizedErrorCategory = CanonicalErrorCategory.Credential_reference_invalid,
            SafeRemediationCode = "credential_reference_invalid_remediation",
            SafeReasonCode = "credential_reference_invalid",
            Retryable = false,
            RemediationCategory = ProviderReadinessOperatorRemediationCategory.Fix_credential_reference,
            ProviderReference = "provider_ref_1",
            CorrelationId = "corr_1",
            Freshness = SampleFreshness(),
        };
        ProviderSupportEvidence support = new()
        {
            CapabilityProfileRef = "cap_1",
            Capability = ProviderCapabilityName.Existing_repository_binding,
            SupportState = ProviderCapabilityState.Supported,
        };
        CommitEvidence commitEvidence = new()
        {
            OperationId = "op_1",
            CommitResultStatus = LifecycleState.Committed,
            CommitReferenceClassification = CommitEvidenceCommitReferenceClassification.Opaque_reference,
            ChangedPathMetadataDigest = "digest_1",
            ProviderCorrelationReference = "pcorr_1",
            Redaction = new RedactionMetadata { Visibility = RedactionMetadataVisibility.Metadata_only, ReasonCode = "none" },
            AuditMetadataKeys = [AuditMetadataKey.External_repository_ref, AuditMetadataKey.Repository_binding_id],
            Freshness = SampleFreshness(),
        };

        JObject.Parse(MetadataOnlyJson.Serialize(providerBinding))
            .Value<string>("redaction").ShouldBe("credential_reference_redacted");
        JObject.Parse(MetadataOnlyJson.Serialize(credentialTierBinding))
            .Value<string>("sensitiveMetadataTier").ShouldBe("credential_sensitive");
        JObject.Parse(MetadataOnlyJson.Serialize(secretTierBinding))
            .Value<string>("sensitiveMetadataTier").ShouldBe("secret");
        JObject.Parse(MetadataOnlyJson.Serialize(transition))
            .Value<string>("eventName").ShouldBe("RepositoryBound");

        JObject readinessJson = JObject.Parse(MetadataOnlyJson.Serialize(readiness));
        readinessJson.Value<string>("remediationCategory").ShouldBe("fix_credential_reference");
        readinessJson.Value<string>("sanitizedErrorCategory").ShouldBe("credential_reference_invalid");

        JObject.Parse(MetadataOnlyJson.Serialize(support))
            .Value<string>("capability").ShouldBe("existing_repository_binding");

        JArray metadataKeys = (JArray)JObject.Parse(MetadataOnlyJson.Serialize(commitEvidence))["auditMetadataKeys"]!;
        metadataKeys.Values<string>().ShouldBe(["external_repository_ref", "repository_binding_id"]);

        JObject credentialsJson = JObject.Parse(MetadataOnlyJson.Serialize(McpFailure.Credentials("corr_cred")));
        credentialsJson.Value<string>("message")
            .ShouldBe("No bearer token resolved from server configuration (auth.token / auth.tokenFile / HEXALITH_TOKEN).");

        JObject d9LocalJson = JObject.Parse(MetadataOnlyJson.Serialize(McpFailure.InputLimitExceeded("corr_d9_local")));
        d9LocalJson.Value<string>("message")
            .ShouldBe("File content exceeds the inline upload limit; stage it out of band and retry via the streamed transport.");

        JObject maxLocalJson = JObject.Parse(MetadataOnlyJson.Serialize(McpFailure.FileContentLimitExceeded("corr_max_local")));
        maxLocalJson.Value<string>("message")
            .ShouldBe("The file content exceeds the permitted maximum.");

        JObject d9ServerJson = JObject.Parse(MetadataOnlyJson.Serialize(McpFailure.FromProblem(new ProblemDetails
        {
            Category = CanonicalErrorCategory.Input_limit_exceeded,
            Code = CanonicalErrorCode.D9_inline_limit_exceeded,
            CorrelationId = "corr_d9_srv",
            Message = "The inline payload exceeds the configured D-9 boundary.",
            Retryable = true,
            ClientAction = ProblemDetailsClientAction.Revise_request,
        }, "corr_d9_srv")));
        d9ServerJson.Value<string>("message")
            .ShouldBe("The inline payload exceeds the configured D-9 boundary.");

        string secretFailure = MetadataOnlyJson.Serialize(McpFailure.UsageError("corr_secret", "AKIASYNTHETIC0000000"));
        secretFailure.ShouldNotContain("AKIASYNTHETIC0000000");
        JObject.Parse(secretFailure).Value<string>("message").ShouldBe("[redacted]");

        string secretClosedFields = MetadataOnlyJson.Serialize(new
        {
            Redaction = "AKIASYNTHETIC0000000",
            EventName = "glpat-0123456789ABCDEFGHIJ",
            SensitiveMetadataTier = "<script>",
        });
        secretClosedFields.ShouldNotContain("AKIASYNTHETIC0000000");
        secretClosedFields.ShouldNotContain("glpat-0123456789ABCDEFGHIJ");
        secretClosedFields.ShouldNotContain("<script>");
        JObject redactedClosed = JObject.Parse(secretClosedFields);
        redactedClosed.Value<string>("redaction").ShouldBe("[redacted]");
        redactedClosed.Value<string>("eventName").ShouldBe("[redacted]");
        redactedClosed.Value<string>("sensitiveMetadataTier").ShouldBe("[redacted]");
    }

    [Fact]
    public async Task MutationCallerCancellationDistinguishesPreDispatchFromPostDispatchThroughRealBearerHandler()
    {
        // Pre-dispatch cancellation: caller cancels before BearerTokenHandler marks dispatch.
        ServiceCollection preServices = new();
        preServices.AddSingleton(TestSupport.Resolver(TestSupport.Token));
        using DelegateHttpHandler prePrimary = new((_, _) => throw new InvalidOperationException("Pre-dispatch cancellation must not reach primary handler."));
        _ = FoldersClientRegistration.Register(preServices, new Uri("https://folders.test/"))
            .ConfigurePrimaryHttpMessageHandler(() => prePrimary);
        using ServiceProvider preProvider = preServices.BuildServiceProvider();
        ToolPipeline prePipeline = TestSupport.Pipeline(preProvider.GetRequiredService<IClient>());
        using CancellationTokenSource preCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        string preResult = await prePipeline.ExecuteMutationAsync(
            "key_1",
            "task_1",
            "corr_pre",
            async (sdk, sourcing, ct) =>
            {
                await preCts.CancelAsync().ConfigureAwait(false);
                return await sdk.CreateFolderAsync(
                    sourcing.IdempotencyKey,
                    sourcing.CorrelationId,
                    sourcing.TaskId,
                    new CreateFolderRequest(),
                    ct).ConfigureAwait(false);
            },
            preCts.Token);

        prePrimary.Calls.ShouldBe(0);
        JObject preJson = TestSupport.Parse(preResult);
        preJson.Value<string>("kind").ShouldBe("query_timeout");
        preJson.Value<string>("code").ShouldBe("query_timeout");
        preJson.Value<bool>("retryable").ShouldBeFalse();
        preJson.Value<string>("clientAction").ShouldBe("do_not_retry");

        // Post-dispatch cancellation: BearerTokenHandler attaches token, marks dispatch, then caller cancels in-flight.
        TaskCompletionSource dispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ServiceCollection postServices = new();
        postServices.AddSingleton(TestSupport.Resolver(TestSupport.Token));
        using DelegateHttpHandler postPrimary = new(async (request, ct) =>
        {
            request.Headers.Authorization?.Scheme.ShouldBe("Bearer");
            dispatched.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        });
        _ = FoldersClientRegistration.Register(postServices, new Uri("https://folders.test/"))
            .ConfigurePrimaryHttpMessageHandler(() => postPrimary);
        using ServiceProvider postProvider = postServices.BuildServiceProvider();
        ToolPipeline postPipeline = TestSupport.Pipeline(postProvider.GetRequiredService<IClient>());
        using CancellationTokenSource postCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task<string> postTask = postPipeline.ExecuteMutationAsync(
            "key_1",
            "task_1",
            "corr_post",
            async (sdk, sourcing, ct) => await sdk.CreateFolderAsync(
                sourcing.IdempotencyKey,
                sourcing.CorrelationId,
                sourcing.TaskId,
                new CreateFolderRequest(),
                ct).ConfigureAwait(false),
            postCts.Token);

        await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await postCts.CancelAsync();
        string postResult = await postTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        postPrimary.Calls.ShouldBe(1);
        JObject postJson = TestSupport.Parse(postResult);
        postJson.Value<string>("kind").ShouldBe("unknown_provider_outcome");
        postJson.Value<string>("code").ShouldBe("unknown_provider_outcome");
        postJson.Value<bool>("retryable").ShouldBeFalse();
        postJson.Value<string>("clientAction").ShouldBe("wait_for_reconciliation");
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("io")]
    [InlineData("response_limit")]
    public async Task DispatchedMutationTimeoutOrLostAcknowledgementRequiresReconciliation(string mode)
    {
        ServiceCollection services = new();
        services.AddSingleton(TestSupport.Resolver(TestSupport.Token));
        using DelegateHttpHandler primary = new((request, _) =>
        {
            request.Headers.Authorization?.Scheme.ShouldBe("Bearer");
            return mode switch
            {
                "timeout" => Task.FromException<HttpResponseMessage>(new TaskCanceledException("HttpClient timeout after dispatch")),
                "io" => Task.FromException<HttpResponseMessage>(new IOException("Connection reset before acknowledgement")),
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted)
                {
                    Content = new ByteArrayContent(new byte[1_048_577]),
                }),
            };
        });
        _ = FoldersClientRegistration.Register(services, new Uri("https://folders.test/"))
            .ConfigurePrimaryHttpMessageHandler(() => primary);
        using ServiceProvider provider = services.BuildServiceProvider();
        ToolPipeline pipeline = TestSupport.Pipeline(provider.GetRequiredService<IClient>());

        string result = await pipeline.ExecuteMutationAsync(
            "key_1",
            "task_1",
            "corr_lost_ack",
            async (sdk, sourcing, ct) => await sdk.CreateFolderAsync(
                sourcing.IdempotencyKey,
                sourcing.CorrelationId,
                sourcing.TaskId,
                new CreateFolderRequest(),
                ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken);

        primary.Calls.ShouldBe(1);
        JObject json = TestSupport.Parse(result);
        json.Value<string>("kind").ShouldBe("unknown_provider_outcome");
        json.Value<string>("code").ShouldBe("unknown_provider_outcome");
        json.Value<bool>("retryable").ShouldBeFalse();
        json.Value<string>("clientAction").ShouldBe("wait_for_reconciliation");
        json.Value<string>("correlationId").ShouldBe("corr_lost_ack");
    }

    [Fact]
    public async Task QueryOversizedResponseMapsToResponseLimitExceededThroughProductionPipeline()
    {
        ServiceCollection services = new();
        services.AddSingleton(TestSupport.Resolver(TestSupport.Token));
        using DelegateHttpHandler primary = new((request, _) =>
        {
            request.Headers.Authorization?.Scheme.ShouldBe("Bearer");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[1_048_577]),
            });
        });
        _ = FoldersClientRegistration.Register(services, new Uri("https://folders.test/"))
            .ConfigurePrimaryHttpMessageHandler(() => primary);
        using ServiceProvider provider = services.BuildServiceProvider();
        ToolPipeline pipeline = TestSupport.Pipeline(provider.GetRequiredService<IClient>());

        string result = await pipeline.ExecuteQueryAsync(
            null,
            taskIdRequired: false,
            "corr_limit",
            async (sdk, sourcing, ct) => await sdk.GetFolderLifecycleStatusAsync("folder_1", sourcing.CorrelationId, null, ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken);

        primary.Calls.ShouldBe(1);
        JObject json = TestSupport.Parse(result);
        json.Value<string>("kind").ShouldBe("response_limit_exceeded");
        json.Value<string>("code").ShouldBe("response_limit_exceeded");
        json.Value<bool>("retryable").ShouldBeFalse();
        json.Value<string>("clientAction").ShouldBe("revise_request");
    }

    [Fact]
    public async Task Http408DistinguishesMutationFromQueryThroughRealBearerHandler()
    {
        ServiceCollection services = new();
        services.AddSingleton(TestSupport.Resolver(TestSupport.Token));
        using DelegateHttpHandler primary = new((request, _) =>
        {
            request.Headers.Authorization?.Scheme.ShouldBe("Bearer");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestTimeout)
            {
                Content = new StringContent("forbidden-408-body"),
            });
        });
        _ = FoldersClientRegistration.Register(services, new Uri("https://folders.test/"))
            .ConfigurePrimaryHttpMessageHandler(() => primary);
        using ServiceProvider provider = services.BuildServiceProvider();
        ToolPipeline pipeline = TestSupport.Pipeline(provider.GetRequiredService<IClient>());

        string mutationResult = await pipeline.ExecuteMutationAsync(
            "key_1",
            "task_1",
            "corr_408_mut",
            async (sdk, sourcing, ct) => await sdk.CreateFolderAsync(
                sourcing.IdempotencyKey,
                sourcing.CorrelationId,
                sourcing.TaskId,
                new CreateFolderRequest(),
                ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken);

        JObject mutationJson = TestSupport.Parse(mutationResult);
        mutationJson.Value<string>("kind").ShouldBe("unknown_provider_outcome");
        mutationJson.Value<string>("code").ShouldBe("unknown_provider_outcome");
        mutationJson.Value<bool>("retryable").ShouldBeFalse();
        mutationJson.Value<string>("clientAction").ShouldBe("wait_for_reconciliation");
        mutationResult.ShouldNotContain("forbidden-408-body");

        string queryResult = await pipeline.ExecuteQueryAsync(
            null,
            taskIdRequired: false,
            "corr_408_qry",
            async (sdk, sourcing, ct) => await sdk.GetFolderLifecycleStatusAsync("folder_1", sourcing.CorrelationId, null, ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken);

        JObject queryJson = TestSupport.Parse(queryResult);
        queryJson.Value<string>("kind").ShouldBe("query_timeout");
        queryJson.Value<string>("code").ShouldBe("query_timeout");
        queryJson.Value<bool>("retryable").ShouldBeTrue();
        queryJson.Value<string>("clientAction").ShouldBe("revise_request");
        queryResult.ShouldNotContain("forbidden-408-body");
    }

    private static FreshnessMetadata SampleFreshness() => new()
    {
        ReadConsistency = ReadConsistencyClass.Read_your_writes,
        ObservedAt = DateTimeOffset.UnixEpoch,
        ProjectionWatermark = "watermark_1",
        Stale = false,
    };

    private sealed class BlockingStdinStream : Stream
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<int> _never = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ReadStarted => _started.Task;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            _started.TrySetResult();
            return _never.Task;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _started.TrySetResult();
            return new ValueTask<int>(_never.Task);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class DelegateHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request, cancellationToken);
        }
    }
}

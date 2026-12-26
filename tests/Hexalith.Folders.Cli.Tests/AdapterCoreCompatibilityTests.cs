using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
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

using Microsoft.Extensions.DependencyInjection;

using Newtonsoft.Json.Linq;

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

    [Fact]
    public void ClosedVocabularySdkEnumsAreNotOverRedactedAndSecretsInClosedFieldsAreRedacted()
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
            Capability = ProviderCapabilityName.Repository_creation,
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
        AuditRecord auditRecord = new()
        {
            AuditRecordId = "audit_1",
            ActorReference = new RedactableAuditActorReference
            {
                Classification = DiagnosticFieldClassification.Consumer_safe,
                Redaction = new RedactionMetadata { Visibility = RedactionMetadataVisibility.Metadata_only, ReasonCode = "none" },
            },
            OperationId = new RedactableAuditOperationReference
            {
                Classification = DiagnosticFieldClassification.Consumer_safe,
                Redaction = new RedactionMetadata { Visibility = RedactionMetadataVisibility.Metadata_only, ReasonCode = "none" },
            },
            CorrelationId = "corr_1",
            ResultStatus = CanonicalErrorCategory.Repository_conflict,
            SanitizedErrorCategory = CanonicalErrorCategory.Credential_missing,
            Retryable = false,
            DurationMilliseconds = 12,
            EvidenceTimestamp = new RedactableAuditTimestamp
            {
                Precision = RedactableAuditTimestampPrecision.Exact,
                Redaction = new RedactionMetadata { Visibility = RedactionMetadataVisibility.Metadata_only, ReasonCode = "none" },
            },
            Redaction = new RedactionMetadata { Visibility = RedactionMetadataVisibility.Metadata_only, ReasonCode = "none" },
            Freshness = SampleFreshness(),
        };
        WorkspaceStatus workspaceStatus = new()
        {
            FolderId = "folder_1",
            WorkspaceId = "ws_1",
            CurrentState = LifecycleState.Ready,
            ProjectedState = new ProjectedWorkspaceState
            {
                State = LifecycleState.Ready,
                StateSource = ProjectedWorkspaceStateStateSource.Projection,
                ObservedAt = DateTimeOffset.UnixEpoch,
            },
            ProviderOutcome = new ProviderOutcome
            {
                OperationId = "op_1",
                State = ProviderOutcomeState.Known_failure,
                SanitizedStatusClass = CanonicalErrorCategory.Repository_conflict,
                ProviderCorrelationReference = "pcorr_1",
                RetryEligibility = new RetryEligibility { Eligible = false, ReasonCode = "none", AdvisoryOnly = true },
                Freshness = SampleFreshness(),
            },
            RetryEligibility = new RetryEligibility { Eligible = false, ReasonCode = "none", AdvisoryOnly = true },
            Freshness = SampleFreshness(),
            ProjectionLag = new ProjectionLagMetadata { StateSource = ProjectionLagMetadataStateSource.Projection },
            LastFailureCategory = CanonicalErrorCategory.Repository_binding_unavailable,
        };

        JObject providerJson = JObject.Parse(MetadataOnlyJson.Serialize(providerBinding));
        providerJson.Value<string>("redaction").ShouldBe("credential_reference_redacted");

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
            .Value<string>("capability").ShouldBe("repository_creation");

        JArray metadataKeys = (JArray)JObject.Parse(MetadataOnlyJson.Serialize(commitEvidence))["auditMetadataKeys"]!;
        metadataKeys.Values<string>().ShouldBe(["external_repository_ref", "repository_binding_id"]);

        JObject auditJson = JObject.Parse(MetadataOnlyJson.Serialize(auditRecord));
        auditJson.Value<string>("resultStatus").ShouldBe("repository_conflict");
        auditJson.Value<string>("sanitizedErrorCategory").ShouldBe("credential_missing");

        JObject workspaceJson = JObject.Parse(MetadataOnlyJson.Serialize(workspaceStatus));
        workspaceJson.Value<string>("lastFailureCategory").ShouldBe("repository_binding_unavailable");
        workspaceJson["providerOutcome"]!.Value<string>("sanitizedStatusClass").ShouldBe("repository_conflict");

        string secretBearing = MetadataOnlyJson.Serialize(new
        {
            Redaction = "AKIASYNTHETIC0000000",
            EventName = "glpat-0123456789ABCDEFGHIJ",
            SensitiveMetadataTier = "<script>",
            Capability = "synthetic-repository-name",
        });
        secretBearing.ShouldNotContain("AKIASYNTHETIC0000000");
        secretBearing.ShouldNotContain("glpat-0123456789ABCDEFGHIJ");
        secretBearing.ShouldNotContain("<script>");
        secretBearing.ShouldNotContain("synthetic-repository-name");
        JObject redactedJson = JObject.Parse(secretBearing);
        redactedJson.Value<string>("redaction").ShouldBe("[redacted]");
        redactedJson.Value<string>("eventName").ShouldBe("[redacted]");
        redactedJson.Value<string>("sensitiveMetadataTier").ShouldBe("[redacted]");
        redactedJson.Value<string>("capability").ShouldBe("[redacted]");
    }

    [Theory]
    [InlineData("human")]
    [InlineData("json")]
    public void CanonicalErrorMessagesSurviveAcrossOutputModesWhileSecretMessagesAreRedacted(string mode)
    {
        OutputMode outputMode = string.Equals(mode, "json", StringComparison.Ordinal)
            ? OutputMode.Json
            : OutputMode.Human;

        TestCliConsole d9Console = new();
        ResultRenderer.RenderProblem(d9Console, outputMode, new ProblemDetails
        {
            Category = CanonicalErrorCategory.Input_limit_exceeded,
            Code = CanonicalErrorCode.D9_inline_limit_exceeded,
            CorrelationId = "corr_d9",
            Message = "The inline payload exceeds the configured D-9 boundary.",
            Retryable = true,
            ClientAction = ProblemDetailsClientAction.Revise_request,
            Details = new Details { Visibility = DetailsVisibility.Metadata_only },
        });
        d9Console.StdErr.ShouldContain("The inline payload exceeds the configured D-9 boundary.");
        d9Console.StdErr.ShouldNotContain("[redacted]");

        TestCliConsole maxConsole = new();
        ResultRenderer.RenderProblem(maxConsole, outputMode, new ProblemDetails
        {
            Category = CanonicalErrorCategory.Input_limit_exceeded,
            Code = CanonicalErrorCode.File_content_limit_exceeded,
            CorrelationId = "corr_max",
            Message = "The file content exceeds the permitted maximum.",
            Retryable = false,
            ClientAction = ProblemDetailsClientAction.Revise_request,
            Details = new Details { Visibility = DetailsVisibility.Metadata_only },
        });
        maxConsole.StdErr.ShouldContain("The file content exceeds the permitted maximum.");
        maxConsole.StdErr.ShouldNotContain("[redacted]");

        TestCliConsole credentialConsole = new();
        ResultRenderer.RenderClientError(
            credentialConsole,
            outputMode,
            "credential_missing",
            "No bearer token found (checked HEXALITH_TOKEN, ~/.hexalith/credentials.json, then --token).",
            "corr_cred");
        credentialConsole.StdErr.ShouldContain("No bearer token found (checked HEXALITH_TOKEN, ~/.hexalith/credentials.json, then --token).");
        credentialConsole.StdErr.ShouldNotContain("[redacted]");

        TestCliConsole tamperedConsole = new();
        ResultRenderer.RenderProblem(tamperedConsole, outputMode, new ProblemDetails
        {
            Category = CanonicalErrorCategory.Input_limit_exceeded,
            Code = CanonicalErrorCode.File_content_limit_exceeded,
            CorrelationId = "corr_tampered",
            Message = "The file content exceeds the permitted maximum. AKIASYNTHETIC0000000",
            Retryable = false,
            ClientAction = ProblemDetailsClientAction.Revise_request,
            Details = new Details { Visibility = DetailsVisibility.Metadata_only },
        });
        tamperedConsole.StdErr.ShouldNotContain("AKIASYNTHETIC0000000");
        tamperedConsole.StdErr.ShouldContain("[redacted]");
    }

    [Fact]
    public async Task MutationCallerCancellationDistinguishesPreDispatchFromPostDispatchThroughRealBearerHandler()
    {
        // Pre-dispatch cancellation: caller cancels before BearerTokenHandler marks dispatch.
        ServiceCollection preServices = new();
        using DelegateHttpHandler prePrimary = new((_, _) => throw new InvalidOperationException("Pre-dispatch cancellation must not reach primary handler."));
        _ = FoldersClientFactory.Register(preServices, new Uri("https://folders.test/"), "synthetic-token")
            .ConfigurePrimaryHttpMessageHandler(() => prePrimary);
        using ServiceProvider preProvider = preServices.BuildServiceProvider();
        TestCliConsole preConsole = new();
        CommandPipeline prePipeline = new(new CliDependencies
        {
            Console = preConsole,
            Credentials = new CredentialResolver(_ => "synthetic-token", "/unused-credential-file"),
            ClientFactory = (_, _) => preProvider.GetRequiredService<IClient>(),
        });
        using CancellationTokenSource preCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        int preExit = await prePipeline.ExecuteMutationAsync(
            new GlobalOptions("https://folders.test/", "synthetic-token", "corr_pre", OutputMode.Json),
            "task_1",
            "key_1",
            allowAutoKey: false,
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

        preExit.ShouldBe(FoldersExitCodes.InternalError);
        prePrimary.Calls.ShouldBe(0);
        preConsole.StdErr.ShouldContain("\"code\": \"query_timeout\"");
        preConsole.StdErr.ShouldContain("\"retryable\": false");
        preConsole.StdErr.ShouldContain("\"clientAction\": \"do_not_retry\"");

        // Post-dispatch cancellation: BearerTokenHandler attaches token, marks dispatch, then caller cancels in-flight.
        TaskCompletionSource dispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ServiceCollection postServices = new();
        using DelegateHttpHandler postPrimary = new(async (request, ct) =>
        {
            request.Headers.Authorization?.Scheme.ShouldBe("Bearer");
            dispatched.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        });
        _ = FoldersClientFactory.Register(postServices, new Uri("https://folders.test/"), "synthetic-token")
            .ConfigurePrimaryHttpMessageHandler(() => postPrimary);
        using ServiceProvider postProvider = postServices.BuildServiceProvider();
        TestCliConsole postConsole = new();
        CommandPipeline postPipeline = new(new CliDependencies
        {
            Console = postConsole,
            Credentials = new CredentialResolver(_ => "synthetic-token", "/unused-credential-file"),
            ClientFactory = (_, _) => postProvider.GetRequiredService<IClient>(),
        });
        using CancellationTokenSource postCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task<int> postTask = postPipeline.ExecuteMutationAsync(
            new GlobalOptions("https://folders.test/", "synthetic-token", "corr_post", OutputMode.Json),
            "task_1",
            "key_1",
            allowAutoKey: false,
            async (sdk, sourcing, ct) => await sdk.CreateFolderAsync(
                sourcing.IdempotencyKey,
                sourcing.CorrelationId,
                sourcing.TaskId,
                new CreateFolderRequest(),
                ct).ConfigureAwait(false),
            postCts.Token);

        await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await postCts.CancelAsync();
        int postExit = await postTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        postExit.ShouldBe(FoldersExitCodes.UnknownProviderOutcome);
        postPrimary.Calls.ShouldBe(1);
        postConsole.StdErr.ShouldContain("\"code\": \"unknown_provider_outcome\"");
        postConsole.StdErr.ShouldContain("\"retryable\": false");
        postConsole.StdErr.ShouldContain("\"clientAction\": \"wait_for_reconciliation\"");
    }

    [Fact]
    public async Task QueryOversizedResponseMapsToResponseLimitExceededThroughProductionPipeline()
    {
        ServiceCollection services = new();
        using DelegateHttpHandler primary = new((request, _) =>
        {
            request.Headers.Authorization?.Scheme.ShouldBe("Bearer");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[1_048_577]),
            });
        });
        _ = FoldersClientFactory.Register(services, new Uri("https://folders.test/"), "synthetic-token")
            .ConfigurePrimaryHttpMessageHandler(() => primary);
        using ServiceProvider provider = services.BuildServiceProvider();
        TestCliConsole console = new();
        CommandPipeline pipeline = new(new CliDependencies
        {
            Console = console,
            Credentials = new CredentialResolver(_ => "synthetic-token", "/unused-credential-file"),
            ClientFactory = (_, _) => provider.GetRequiredService<IClient>(),
        });

        int exit = await pipeline.ExecuteQueryAsync(
            new GlobalOptions("https://folders.test/", "synthetic-token", "corr_limit", OutputMode.Json),
            null,
            taskIdSupplied: false,
            taskIdRequired: false,
            async (sdk, sourcing, ct) => await sdk.GetFolderLifecycleStatusAsync("folder_1", sourcing.CorrelationId, null, ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken);

        exit.ShouldBe(FoldersExitCodes.ValidationError);
        primary.Calls.ShouldBe(1);
        console.StdErr.ShouldContain("\"code\": \"response_limit_exceeded\"");
        console.StdErr.ShouldContain("\"retryable\": false");
        console.StdErr.ShouldContain("\"clientAction\": \"revise_request\"");
    }

    [Fact]
    public async Task Http408DistinguishesMutationFromQueryThroughRealBearerHandler()
    {
        ServiceCollection services = new();
        using DelegateHttpHandler primary = new((request, _) =>
        {
            request.Headers.Authorization?.Scheme.ShouldBe("Bearer");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestTimeout)
            {
                Content = new StringContent("forbidden-408-body"),
            });
        });
        _ = FoldersClientFactory.Register(services, new Uri("https://folders.test/"), "synthetic-token")
            .ConfigurePrimaryHttpMessageHandler(() => primary);
        using ServiceProvider provider = services.BuildServiceProvider();

        TestCliConsole mutationConsole = new();
        CommandPipeline mutationPipeline = new(new CliDependencies
        {
            Console = mutationConsole,
            Credentials = new CredentialResolver(_ => "synthetic-token", "/unused-credential-file"),
            ClientFactory = (_, _) => provider.GetRequiredService<IClient>(),
        });
        int mutationExit = await mutationPipeline.ExecuteMutationAsync(
            new GlobalOptions("https://folders.test/", "synthetic-token", "corr_408_mut", OutputMode.Json),
            "task_1",
            "key_1",
            allowAutoKey: false,
            async (sdk, sourcing, ct) => await sdk.CreateFolderAsync(
                sourcing.IdempotencyKey,
                sourcing.CorrelationId,
                sourcing.TaskId,
                new CreateFolderRequest(),
                ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken);

        mutationExit.ShouldBe(FoldersExitCodes.UnknownProviderOutcome);
        mutationConsole.StdErr.ShouldContain("\"code\": \"unknown_provider_outcome\"");
        mutationConsole.StdErr.ShouldContain("\"retryable\": false");
        mutationConsole.StdErr.ShouldContain("\"clientAction\": \"wait_for_reconciliation\"");
        mutationConsole.StdErr.ShouldNotContain("forbidden-408-body");

        TestCliConsole queryConsole = new();
        CommandPipeline queryPipeline = new(new CliDependencies
        {
            Console = queryConsole,
            Credentials = new CredentialResolver(_ => "synthetic-token", "/unused-credential-file"),
            ClientFactory = (_, _) => provider.GetRequiredService<IClient>(),
        });
        int queryExit = await queryPipeline.ExecuteQueryAsync(
            new GlobalOptions("https://folders.test/", "synthetic-token", "corr_408_qry", OutputMode.Json),
            null,
            taskIdSupplied: false,
            taskIdRequired: false,
            async (sdk, sourcing, ct) => await sdk.GetFolderLifecycleStatusAsync("folder_1", sourcing.CorrelationId, null, ct).ConfigureAwait(false),
            TestContext.Current.CancellationToken);

        queryExit.ShouldBe(FoldersExitCodes.InternalError);
        queryConsole.StdErr.ShouldContain("\"code\": \"query_timeout\"");
        queryConsole.StdErr.ShouldContain("\"retryable\": true");
        queryConsole.StdErr.ShouldContain("\"clientAction\": \"revise_request\"");
        queryConsole.StdErr.ShouldNotContain("forbidden-408-body");
    }

    [Fact]
    public async Task ParseErrorRedactsSecretSentinelAndEmitsConstantUsageMessage()
    {
        const string accessKeySentinel = "AKIASYNTHETIC0000000";
        const string tokenSentinel = "glpat-0123456789ABCDEFGHIJ";
        CliTestHarness harness = new();

        int exit = await harness.RunAsync(
            "folder", "status",
            "--folder-id", "folder_1",
            "--idempotency-key", accessKeySentinel,
            "--freshness", tokenSentinel);

        exit.ShouldBe(FoldersExitCodes.UsageError);
        harness.Console.StdOut.ShouldBeEmpty();
        harness.Console.StdErr.Trim().ShouldBe("Invalid command arguments. Use --help for usage.");
        harness.Console.StdErr.ShouldNotContain(accessKeySentinel);
        harness.Console.StdErr.ShouldNotContain(tokenSentinel);
        harness.ClientFactoryInvoked.ShouldBeFalse();
    }

    private static FreshnessMetadata SampleFreshness() => new()
    {
        ReadConsistency = ReadConsistencyClass.Read_your_writes,
        ObservedAt = DateTimeOffset.UnixEpoch,
        ProjectionWatermark = "watermark_1",
        Stale = false,
    };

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

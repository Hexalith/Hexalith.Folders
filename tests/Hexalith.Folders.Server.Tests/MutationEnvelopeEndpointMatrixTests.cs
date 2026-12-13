using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Queries;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Parity.Testing;
using Hexalith.Folders.Server.Authorization;

using Hexalith.Folders.Testing.Authentication;
using Hexalith.Folders.Testing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class MutationEnvelopeEndpointMatrixTests
{
    public static TheoryData<string> MutatingRoutes()
        => new()
        {
            "create_folder",
            "archive_folder",
            "update_folder_acl_entry",
            "configure_provider_binding",
            "create_repository_backed_folder",
            "bind_repository",
            "configure_branch_ref_policy",
            "prepare_workspace",
            "lock_workspace",
            "release_workspace_lock",
            "add_workspace_file",
            "change_workspace_file",
            "remove_workspace_file",
            "commit_workspace",
        };

    [Theory]
    [InlineData("agent")]
    [InlineData("service")]
    [InlineData("")]
    [InlineData("ui,agent")]
    [InlineData("ui,ui")]
    public async Task RestrictedRoutesRefuseNonUiBeforeUploadingOrSubmitting(string surfaceClaims)
    {
        ArgumentNullException.ThrowIfNull(surfaceClaims);
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway, surfaces: surfaceClaims.Split(',', StringSplitOptions.RemoveEmptyEntries));
        await app.StartAsync(token).ConfigureAwait(true);
        using HttpClient client = app.GetTestClient();
        var dapr = (Hexalith.EventStore.Client.Tests.Projections.RecordingDaprClient)app.Services.GetRequiredService<Dapr.Client.DaprClient>();
        const string safeCorrelation = "opaque_CorrelationExample";
        (string[] Values, string? Expected)[] correlations =
        [
            ([safeCorrelation], safeCorrelation),
            ([], null),
            (["correlation-a"], null),
            (["unsafe.correlation"], null),
            (["synthetic_secret_sentinel"], null),
            ([new string('a', 129)], null),
            ([safeCorrelation, "opaque_SecondCorrelation"], null),
        ];

        foreach (string route in new[] { "archive_folder", "add_workspace_file", "change_workspace_file", "remove_workspace_file", "native_add_workspace_file" })
        {
            foreach ((string[] values, string? expected) in correlations)
            {
                using HttpRequestMessage request = CreateValidRequest(route);
                request.Headers.Add("X-EventStore-Surface", "ui");
                request.Headers.Remove("X-Correlation-Id");
                if (values.Length > 0)
                {
                    request.Headers.Add("X-Correlation-Id", values);
                }

                if (expected is null)
                {
                    request.Headers.Remove("Idempotency-Key");
                    request.Content?.Dispose();
                    request.Content = new StringContent("{ \"unparsed_body_sentinel\":", Encoding.UTF8, "application/json");
                }

                using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);
                string json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, route);
                response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
                response.Headers.Contains("X-Correlation-Id").ShouldBeFalse();

                using JsonDocument document = JsonDocument.Parse(json);
                JsonElement problem = document.RootElement;
                problem.GetProperty("type").GetString().ShouldBe("https://hexalith.dev/errors/folders/resource_unavailable");
                problem.GetProperty("status").GetInt32().ShouldBe(403);
                problem.GetProperty("category").GetString().ShouldBe("tenant_access_denied");
                problem.GetProperty("code").GetString().ShouldBe("resource_unavailable");
                problem.GetProperty("message").GetString().ShouldBe("The requested resource is unavailable.");
                problem.GetProperty("retryable").GetBoolean().ShouldBeFalse();
                problem.GetProperty("clientAction").GetString().ShouldBe("no_action");
                problem.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
                problem.TryGetProperty("taskId", out _).ShouldBeFalse();
                problem.TryGetProperty("instance", out _).ShouldBeFalse();

                string correlationId = problem.GetProperty("correlationId").GetString().ShouldNotBeNull();
                if (expected is null)
                {
                    correlationId.ShouldMatch("^[0-7][0-9a-hjkmnp-tv-z]{25}$");
                    foreach (string value in values)
                    {
                        json.ShouldNotContain(value);
                    }
                }
                else
                {
                    correlationId.ShouldBe(expected);
                }

                foreach (string value in new[] { "folder-a", "workspace-a", "task-a", "docs/readme.md", "unparsed_body_sentinel" })
                {
                    json.ShouldNotContain(value);
                }
            }

            gateway.Requests.ShouldBeEmpty();
            dapr.TrySaveByteOperations.ShouldBeEmpty();
            dapr.SaveByteStateCallCount.ShouldBe(0);
            dapr.ExecuteStateTransactionCallCount.ShouldBe(0);
        }
    }

    [Fact]
    public void MutationFixturesShouldCoverTheGeneratedMutationInventory()
    {
        List<string> operationIds = [];
        foreach (TheoryDataRow<string> row in MutatingRoutes())
        {
            using HttpRequestMessage request = CreateValidRequest(row.Data);
            Pd10ProtectedOperationCatalog.TryResolveHistorical(
                request.Method.Method,
                request.RequestUri!.OriginalString,
                out Pd10ProtectedOperationDescriptor? descriptor,
                out _).ShouldBeTrue();
            operationIds.Add(descriptor!.OperationId);
        }

        operationIds.Order(StringComparer.Ordinal).ShouldBe(
            ParityOracle.Rows
                .Where(static row => row.IsMutating)
                .Select(static row => row.OperationId)
                .Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(MutatingRoutes))]
    public async Task RepeatedSubmissionShouldKeepTheKeyAndGenerateANewMessageId(string routeName)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(cancellationToken).ConfigureAwait(true);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage firstRequest = CreateValidRequest(routeName);
        using HttpResponseMessage firstResponse = await client.SendAsync(firstRequest, cancellationToken).ConfigureAwait(true);
        using HttpRequestMessage retryRequest = CreateValidRequest(routeName);
        using HttpResponseMessage retryResponse = await client.SendAsync(retryRequest, cancellationToken).ConfigureAwait(true);

        firstResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        retryResponse.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        gateway.Requests.Count.ShouldBe(2);
        gateway.Requests[0].ShouldBeKeyedUlidEnvelope("idempotency-a");
        gateway.Requests[1].ShouldBeKeyedUlidEnvelope("idempotency-a");
        gateway.Requests[1].MessageId.ShouldNotBe(gateway.Requests[0].MessageId);
    }

    [Theory]
    [MemberData(nameof(MutatingRoutes))]
    public async Task ExpiredGatewayDispositionShouldProjectOnlyCanonicalMetadataOnEveryMutation(string routeName)
    {
        const string internalDetail = "protected-gateway-expiry-detail";
        CancellationToken token = TestContext.Current.CancellationToken;
        RecordingEventStoreGatewayClient gateway = new()
        {
            Failure = new EventStoreGatewayException(
                409,
                "Synthetic gateway rejection",
                detail: internalDetail,
                reasonCode: "idempotency_key_expired"),
        };
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(token).ConfigureAwait(true);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = CreateValidRequest(routeName);
        using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        gateway.Requests.ShouldHaveSingleItem();

        string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(true);
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement problem = document.RootElement;
        problem.GetProperty("category").GetString().ShouldBe("idempotency_key_expired");
        problem.GetProperty("code").GetString().ShouldBe("idempotency_key_expired");
        problem.GetProperty("title").GetString().ShouldBe("Idempotency key expired.");
        problem.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        problem.GetProperty("clientAction").GetString().ShouldBe("refresh_state_then_submit_with_new_key");
        problem.GetProperty("correlationId").GetString().ShouldBe("correlation-a");
        problem.TryGetProperty("taskId", out _).ShouldBeFalse();
        JsonElement details = problem.GetProperty("details");
        details.GetProperty("visibility").GetString().ShouldBe("metadata_only");
        details.TryGetProperty("taskId", out _).ShouldBeFalse();
        body.ShouldNotContain(internalDetail);
        body.ShouldNotContain("idempotency-a");
    }

    [Theory]
    [MemberData(nameof(MutatingRoutes))]
    public async Task MutatingEndpointShouldRejectDuplicateJsonPropertiesBeforeGatewayAdmission(string routeName)
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage valid = CreateValidRequest(routeName);
        string body = await valid.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using HttpResponseMessage accepted = await client.SendAsync(valid, TestContext.Current.CancellationToken);
        accepted.StatusCode.ShouldBe(HttpStatusCode.Accepted, routeName);
        gateway.Requests.ShouldHaveSingleItem();

        using JsonDocument document = JsonDocument.Parse(body);
        foreach (JsonProperty property in ObjectProperties(document.RootElement).DistinctBy(static property => property.Name))
        {
            string propertyName = property.Name;
            foreach (string duplicateName in new[] { propertyName, propertyName.ToUpperInvariant() })
            {
                using HttpRequestMessage ambiguous = CreateValidRequest(routeName);
                string propertyToken = JsonSerializer.Serialize(propertyName) + ":";
                // Keep both values valid so rejection proves duplicate detection rather than a type error.
                string duplicateToken = JsonSerializer.Serialize(duplicateName) + ":" + property.Value.GetRawText() + "," + propertyToken;
                ambiguous.Content = new StringContent(
                    body.Replace(propertyToken, duplicateToken, StringComparison.Ordinal),
                    Encoding.UTF8,
                    "application/json");
                using HttpResponseMessage response = await client.SendAsync(ambiguous, TestContext.Current.CancellationToken);
                string problem = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

                response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"{routeName}:{duplicateName}:{problem}");
                problem.ShouldContain("\"category\":\"validation_error\"");
                problem.ShouldContain("\"code\":\"validation_error\"");
                gateway.Requests.Count.ShouldBe(1, $"{routeName}:{duplicateName}");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileMutationShouldRejectDuplicatePropertiesInsideUntypedTransportArrays(bool streamTransport)
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage valid = CreateValidRequest("add_workspace_file");
        JsonObject body = JsonNode.Parse(
            await valid.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
        string transportProperty = streamTransport ? "streamDescriptor" : "inlineContent";
        if (streamTransport)
        {
            body["transportOperation"] = "PutFileStream";
            body["byteLength"] = 262145;
            body["contentHashReference"] = WorkspaceContentTransportTestServices.Hash(new byte[262145]);
            body.Remove("inlineContent");
            body[transportProperty] = JsonSerializer.SerializeToNode(new
            {
                mediaType = "text/plain",
                declaredLength = 262145,
                observedLength = 262145,
                stagingReference = "staging-a",
                observedContentHashReference = WorkspaceContentTransportTestServices.Hash(new byte[262145]),
                uploadMode = "request_body_stream",
            });
        }

        // Transport objects remain untyped; duplicate detection must inspect even
        // additional metadata that domain-semantic validation does not consume.
        body[transportProperty]!["additionalEvidence"] = new JsonArray(new JsonObject
        {
            ["classification"] = "metadata_only",
        });
        HttpContent Wire(string json)
        {
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            return streamTransport ? WorkspaceContentTransportTestServices.Multipart(content, new byte[262145]) : content;
        }
        string unambiguousBody = body.ToJsonString();
        valid.Content = Wire(unambiguousBody);
        using HttpResponseMessage accepted = await client.SendAsync(valid, TestContext.Current.CancellationToken);
        accepted.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        gateway.Requests.ShouldHaveSingleItem();

        foreach (string duplicateName in new[] { "classification", "CLASSIFICATION" })
        {
            using HttpRequestMessage ambiguous = CreateValidRequest("add_workspace_file");
            ambiguous.Content = Wire(
                unambiguousBody.Replace(
                    "\"classification\":",
                    $"\"{duplicateName}\":\"metadata_only\",\"classification\":",
                    StringComparison.Ordinal));
            using HttpResponseMessage response = await client.SendAsync(ambiguous, TestContext.Current.CancellationToken);
            string problem = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, problem);
            problem.ShouldContain("\"code\":\"validation_error\"");
            problem.ShouldNotContain("additionalEvidence");
            problem.ShouldNotContain(duplicateName);
            gateway.Requests.Count.ShouldBe(1);
        }
    }

    [Theory]
    [MemberData(nameof(MutatingRoutes))]
    public async Task MutatingEndpointShouldRejectMissingAndMalformedEnvelopeHeadersBeforeGatewaySubmit(string routeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(routeName);

        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        foreach (EnvelopeHeaderFault fault in EnvelopeHeaderFaults())
        {
            using HttpRequestMessage request = CreateValidRequest(routeName);
            fault.Apply(request);

            using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"{routeName}:{fault.Name}:{json}");
            json.ShouldContain("\"category\":\"validation_error\"");
            if (fault.UnsafeValue is not null)
            {
                json.ShouldNotContain(fault.UnsafeValue, Case.Sensitive);
            }

            gateway.Requests.ShouldBeEmpty($"{routeName}:{fault.Name}");
        }
    }

    [Fact]
    public async Task CommitEndpointShouldRejectMalformedBodyBeforeGatewaySubmitWithoutLeakingRawMetadata()
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = CreateValidRequest("commit_workspace");
        request.Content = JsonContent.Create(new
        {
            requestSchemaVersion = "v1",
            operationId = "operation-a",
            taskId = "task-a",
            branchRefTarget = "branchref_primary",
            changedPathMetadataDigest = "digest_workspace_a",
            authorMetadataReference = "authorref_service",
            commitMessageClassification = "generated_summary",
            auditMetadataKeys = new[] { "operation_id" },
            rawCommitMessage = "FILE_CONTENT_SYNTHETIC_NEVER_ECHO",
        });

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, json);
        json.ShouldContain("\"category\":\"validation_error\"");
        json.ShouldContain("\"code\":\"validation_error\"");
        json.ShouldNotContain("FILE_CONTENT_SYNTHETIC_NEVER_ECHO", Case.Sensitive);
        gateway.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task CommitEndpointShouldSubmitRouteAuthoritativeWorkspacePayload()
    {
        RecordingEventStoreGatewayClient gateway = new();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);

        using HttpClient client = app.GetTestClient();
        using HttpRequestMessage request = CreateValidRequest("commit_workspace");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        SubmitCommandRequest submitted = gateway.Requests.ShouldHaveSingleItem();
        submitted.CommandType.ShouldBe(FoldersServerModule.CommitWorkspaceCommandType);
        submitted.AggregateId.ShouldBe("folder-a");
        submitted.ShouldBeKeyedUlidEnvelope("idempotency-a");
        submitted.CorrelationId.ShouldBe("correlation-a");
        submitted.Extensions.ShouldNotBeNull();
        submitted.Extensions["taskId"].ShouldBe("task-a");
        submitted.Payload.GetProperty("workspaceId").GetString().ShouldBe("workspace-a");
        submitted.Payload.GetProperty("operationId").GetString().ShouldBe("operation-a");
        submitted.Payload.GetProperty("taskId").GetString().ShouldBe("task-a");
        submitted.Payload.GetProperty("branchRefTarget").GetString().ShouldBe("branchref_primary");
        submitted.Payload.GetProperty("changedPathMetadataDigest").GetString().ShouldBe("digest_workspace_a");
        submitted.Payload.GetProperty("authorMetadataReference").GetString().ShouldBe("authorref_service");
        submitted.Payload.GetProperty("commitMessageClassification").GetString().ShouldBe("generated_summary");
    }

    [Theory]
    [InlineData("expectedLockFence", "omit")]
    [InlineData("expectedLockFence", "null")]
    [InlineData("expectedLockFence", "0")]
    [InlineData("expectedLockFence", "-1")]
    [InlineData("expectedFileVersion", "omit")]
    [InlineData("expectedFileVersion", "null")]
    [InlineData("expectedFileVersion", "-1")]
    public async Task DurableObservationIsRequiredBeforePersistenceOrAdmission(string field, string invalid)
    {
        var gateway = new RecordingEventStoreGatewayClient();
        await using WebApplication app = BuildApp(gateway);
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var client = app.GetTestClient();
        using var request = CreateValidRequest("add_workspace_file");
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
        if (invalid == "omit") body.Remove(field); else body[field] = JsonNode.Parse(invalid);
        request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        gateway.Requests.ShouldBeEmpty();
        ((Hexalith.EventStore.Client.Tests.Projections.RecordingDaprClient)app.Services.GetRequiredService<Dapr.Client.DaprClient>()).TrySaveByteOperations.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfiguredConfidentialCleartextFailsBeforePersistenceAndAdmission(bool streamed)
    {
        var gateway = new RecordingEventStoreGatewayClient();
        await using WebApplication app = BuildApp(gateway, "confidential_cleartext_required");
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var client = app.GetTestClient();
        using var request = CreateValidRequest("add_workspace_file");
        byte[] bytes = Encoding.UTF8.GetBytes("confidential-test-sentinel");
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
        body["byteLength"] = bytes.Length;
        body["contentHashReference"] = WorkspaceContentTransportTestServices.Hash(bytes);
        body["inlineContent"]!["contentBytes"] = Convert.ToBase64String(bytes);
        if (streamed)
        {
            bytes = Enumerable.Repeat((byte)65, 262145).ToArray();
            body["byteLength"] = bytes.Length; body["contentHashReference"] = WorkspaceContentTransportTestServices.Hash(bytes);
            body["transportOperation"] = "PutFileStream"; body.Remove("inlineContent");
            body["streamDescriptor"] = JsonSerializer.SerializeToNode(new
            {
                mediaType = "application/octet-stream",
                declaredLength = bytes.Length,
                observedLength = bytes.Length,
                stagingReference = "staged-content-a",
                observedContentHashReference = WorkspaceContentTransportTestServices.Hash(bytes),
                uploadMode = "request_body_stream"
            });
        }
        request.Content = streamed ? WorkspaceContentTransportTestServices.Multipart(JsonContent.Create(body), bytes) : JsonContent.Create(body);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        string output = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        output.ShouldContain("confidential_operation_not_durable");
        output.ShouldNotContain("confidential-test-sentinel"); output.ShouldNotContain(Convert.ToBase64String(bytes));
        output.ShouldNotContain("docs/readme.md"); output.ShouldNotContain("hashref_"); output.ShouldNotContain("content_aaaaaaaa");
        gateway.Requests.ShouldBeEmpty();
        ((Hexalith.EventStore.Client.Tests.Projections.RecordingDaprClient)app.Services.GetRequiredService<Dapr.Client.DaprClient>()).TrySaveByteOperations.ShouldBeEmpty();
    }

    private static WebApplication BuildApp(RecordingEventStoreGatewayClient gateway, string protectionMode = "non_confidential", string[]? surfaces = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        WorkspaceContentTransportTestServices.Add(builder);
        builder.Configuration["Folders:WorkspaceFilePolicy:ProtectionMode"] = protectionMode;
        builder.Services.RemoveAll<IEventStoreGatewayClient>();
        builder.Services.AddSingleton<IEventStoreGatewayClient>(gateway);
        builder.Services.RemoveAll<ITenantContextAccessor>();
        builder.Services.AddSingleton<ITenantContextAccessor>(new TestTenantContextAccessor("tenant-a", "user-a"));

        WebApplication app = builder.Build();
        WorkspaceContentTransportTestServices.Authenticate(app, surfaces);
        app.MapFoldersServerEndpoints();
        return app;
    }

    private static HttpRequestMessage CreateValidRequest(string routeName)
    {
        HttpRequestMessage request = routeName switch
        {
            "create_folder" => new(HttpMethod.Post, "/api/v1/folders")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    parentFolderId = "parent-a",
                    folderMetadata = new { displayName = "My Folder", metadataClass = "tenant_sensitive" },
                }),
            },
            "archive_folder" => new(HttpMethod.Post, "/api/v1/folders/folder-a/archive")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    archiveReasonCode = "caller_requested",
                }),
            },
            "update_folder_acl_entry" => new(HttpMethod.Put,
                $"/api/v1/folders/folder-a/acl/{FolderAclContract.DeriveAclEntryId("user", "user-a", "read")}")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    subjectRef = "user:user-a",
                    permissionLevel = "read",
                    effect = "grant",
                }),
            },
            "configure_provider_binding" => new(HttpMethod.Put, "/api/v1/provider-bindings/provider-binding-a")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    providerFamilyRef = "github",
                    capabilityProfileRef = "profile-a",
                    nonSecretCredentialReference = "credential-ref-a",
                }),
            },
            "create_repository_backed_folder" => new(HttpMethod.Post, "/api/v1/folders/repository-backed")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    folderId = "folder-a",
                    providerBindingRef = "provider-binding-a",
                    repositoryProfileRef = "profile-a",
                    folderMetadata = new
                    {
                        displayName = "Folder A",
                        metadataClass = "tenant_sensitive",
                    },
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "binding-a",
                        policyRef = "branch_ref_policy_a",
                        defaultRef = "branch_ref_primary",
                        allowedRefPatterns = new[] { "branch_ref_feature" },
                    },
                }),
            },
            "bind_repository" => new(HttpMethod.Post, "/api/v1/folders/folder-a/repository-bindings")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    providerBindingRef = "provider-binding-a",
                    externalRepositoryRef = "external-repository-a",
                    branchRefPolicy = new
                    {
                        requestSchemaVersion = "v1",
                        repositoryBindingId = "binding-a",
                        policyRef = "branch_ref_policy_a",
                        defaultRef = "branch_ref_primary",
                        allowedRefPatterns = new[] { "branch_ref_feature" },
                    },
                }),
            },
            "configure_branch_ref_policy" => new(HttpMethod.Put, "/api/v1/folders/folder-a/branch-ref-policy")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = "repository-binding-a",
                    policyRef = "branch_ref_policy_a",
                    defaultRef = "branch_ref_primary",
                    allowedRefPatterns = new[] { "branch_ref_feature" },
                }),
            },
            "prepare_workspace" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/preparation")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    repositoryBindingId = "repository-binding-a",
                    branchRefPolicyRef = "branch-ref-policy-a",
                    workspacePolicyRef = "workspace-policy-a",
                }),
            },
            "lock_workspace" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/lock")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    lockIntent = "exclusive_write",
                    requestedLeaseSeconds = 3600,
                }),
            },
            "release_workspace_lock" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/lock/release")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    lockId = "workspace_lock_a",
                    lockOwnershipProof = "lock_proof_a",
                    releaseReasonCode = "caller_completed",
                }),
            },
            "add_workspace_file" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/files/add")
            {
                Content = JsonContent.Create(FileMutationBody("add", "PutFileInline")),
            },
            "native_add_workspace_file" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/native/files/add")
            {
                Content = JsonContent.Create(FileMutationBody("add", "PutFileInline")),
            },
            "change_workspace_file" => new(HttpMethod.Put, "/api/v1/folders/folder-a/workspaces/workspace-a/files/change")
            {
                Content = JsonContent.Create(FileMutationBody("change", "PutFileInline")),
            },
            "remove_workspace_file" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/files/remove")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    operationId = "operation-a",
                    fileOperationKind = "remove",
                    transportOperation = "metadataOnlyRemoval",
                    expectedFileVersion = 0,
                    expectedLockFence = 1,
                    pathMetadata = PathMetadata(),
                }),
            },
            "commit_workspace" => new(HttpMethod.Post, "/api/v1/folders/folder-a/workspaces/workspace-a/commits")
            {
                Content = JsonContent.Create(new
                {
                    requestSchemaVersion = "v1",
                    operationId = "operation-a",
                    taskId = "task-a",
                    branchRefTarget = "branchref_primary",
                    changedPathMetadataDigest = "digest_workspace_a",
                    authorMetadataReference = "authorref_service",
                    commitMessageClassification = "generated_summary",
                    auditMetadataKeys = new[] { "operation_id" },
                }),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(routeName), routeName, "Unknown mutating route."),
        };

        AddEnvelopeHeaders(request);
        return request;
    }

    private static IEnumerable<JsonProperty> ObjectProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                yield return property;
                foreach (JsonProperty nested in ObjectProperties(property.Value))
                {
                    yield return nested;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                foreach (JsonProperty nested in ObjectProperties(item))
                {
                    yield return nested;
                }
            }
        }
    }

    private static object FileMutationBody(string fileOperationKind, string transportOperation)
        => new
        {
            requestSchemaVersion = "v1",
            operationId = "operation-a",
            fileOperationKind,
            transportOperation,
            expectedFileVersion = 0,
            expectedLockFence = 1,
            pathMetadata = PathMetadata(),
            contentHashReference = WorkspaceContentTransportTestServices.Hash(Convert.FromBase64String("aGVsbG8gd29ybGQh")),
            byteLength = 12,
            inlineContent = new
            {
                mediaType = "text/plain",
                contentBytes = "aGVsbG8gd29ybGQh",
            },
        };

    private static object PathMetadata()
        => new
        {
            normalizedPath = "docs/readme.md",
            displayName = "readme.md",
            pathPolicyClass = "content_allowed",
            unicodeNormalization = "NFC",
        };

    private static void AddEnvelopeHeaders(HttpRequestMessage request)
    {
        request.Headers.Add("Idempotency-Key", "idempotency-a");
        request.Headers.Add("X-Correlation-Id", "correlation-a");
        request.Headers.Add("X-Hexalith-Task-Id", "task-a");
    }

    private static IEnumerable<EnvelopeHeaderFault> EnvelopeHeaderFaults()
    {
        yield return EnvelopeHeaderFault.Missing("Idempotency-Key");
        yield return EnvelopeHeaderFault.Missing("X-Correlation-Id");
        yield return EnvelopeHeaderFault.Missing("X-Hexalith-Task-Id");
        yield return EnvelopeHeaderFault.Malformed("Idempotency-Key", "unsafe idempotency");
        yield return EnvelopeHeaderFault.Malformed("X-Correlation-Id", "unsafe correlation");
        yield return EnvelopeHeaderFault.Malformed("X-Hexalith-Task-Id", "unsafe task");
    }

    private sealed record EnvelopeHeaderFault(string Name, string HeaderName, string? UnsafeValue)
    {
        public static EnvelopeHeaderFault Missing(string headerName) => new($"missing {headerName}", headerName, null);

        public static EnvelopeHeaderFault Malformed(string headerName, string unsafeValue) => new($"malformed {headerName}", headerName, unsafeValue);

        public void Apply(HttpRequestMessage request)
        {
            request.Headers.Remove(HeaderName);
            if (UnsafeValue is not null)
            {
                request.Headers.Add(HeaderName, UnsafeValue);
            }
        }
    }

    private sealed class RecordingEventStoreGatewayClient : IEventStoreGatewayClient
    {
        public List<SubmitCommandRequest> Requests { get; } = [];

        public EventStoreGatewayException? Failure { get; init; }

        public Task<SubmitCommandResponse> SubmitCommandAsync(
            SubmitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Failure is null
                ? Task.FromResult(new SubmitCommandResponse(request.CorrelationId ?? request.MessageId))
                : Task.FromException<SubmitCommandResponse>(Failure);
        }

        public Task<EventStoreQueryResult> SubmitQueryAsync(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<EventStoreQueryResult<T>> SubmitQueryAsync<T>(
            SubmitQueryRequest request,
            string? ifNoneMatch = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<StreamReadPage> ReadStreamAsync(
            StreamReadRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}

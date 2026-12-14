using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.OperationalStatus;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Queries.Folders;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Testing.Authentication;
using Hexalith.Folders.Testing.Paths;
using Hexalith.Folders.Testing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

using Xunit;

using YamlDotNet.RepresentationModel;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Source-independent runtime conformance tests proving every live Problem Details field emitted
/// by <c>Hexalith.Folders.Server</c> is represented by the closed PD10 v2 contract vocabulary.
/// </summary>
public sealed class Pd10RuntimeProblemVocabularyConformanceTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();
    private static readonly string V2ContractPath = Path.Combine(
        RepositoryRoot,
        "src",
        "Hexalith.Folders.Contracts",
        "openapi",
        "hexalith.folders.v2.yaml");

    private static readonly string ServerSourceRoot = Path.Combine(
        RepositoryRoot,
        "src",
        "Hexalith.Folders.Server");

    private static readonly DateTimeOffset ReferenceTimestamp = DateTimeOffset.UtcNow.AddMinutes(-1);
    private static readonly HashSet<string> EmptySet = new(StringComparer.Ordinal);

    /// <summary>
    /// Executes real HTTP requests against <see cref="Pd10V2CandidateCompatibilitySeam"/> and
    /// <see cref="Pd10HistoricalRouteRetirement"/> to exercise every direct runtime Problem Details
    /// writer and validates every serialized JSON field against <c>hexalith.folders.v2.yaml</c>.
    /// </summary>
    [Fact]
    public async Task Pd10V2SeamDirectRuntimeProblemsConformToClosedV2VocabularyAsync()
    {
        var vocabulary = LoadClosedVocabulary();

        // 1. Unauthenticated caller -> 401 AuthenticationRequired.
        WebApplication unauthenticatedApp = await BuildPd10SeamHostAsync(
            includeIdentity: false,
            seedTenantAuthority: false,
            seedFolderAcl: false,
            mapHistoricalEndpoints: static _ => { }).ConfigureAwait(true);
        try
        {
            using HttpRequestMessage unauthRequest = new(HttpMethod.Post, "/api/v2/folders")
            {
                Content = new StringContent("""{"requestSchemaVersion":"v2"}""", Encoding.UTF8, "application/json"),
            };
            unauthRequest.Headers.Add("X-Correlation-Id", "corr_unauth_00000001");
            using HttpResponseMessage response = await unauthenticatedApp.GetTestClient()
                .SendAsync(unauthRequest, TestContext.Current.CancellationToken).ConfigureAwait(true);

            await AssertStrictV2HttpProblemAsync(
                response,
                HttpStatusCode.Unauthorized,
                "CreateFolder",
                vocabulary,
                expectedCategory: "authentication_failure",
                expectedCode: "authentication_required",
                expectedClientAction: "check_credentials").ConfigureAwait(true);
        }
        finally
        {
            await unauthenticatedApp.DisposeAsync().ConfigureAwait(true);
        }

        // 2. Authenticated caller with stale/unusable tenant projection -> 503 AuthorityUnavailable.
        WebApplication unusableAuthorityApp = await BuildPd10SeamHostAsync(
            includeIdentity: true,
            seedTenantAuthority: true,
            seedStaleTenantAuthority: true,
            seedFolderAcl: false,
            mapHistoricalEndpoints: static _ => { }).ConfigureAwait(true);
        try
        {
            using HttpRequestMessage unavailableRequest = new(HttpMethod.Post, "/api/v2/folders")
            {
                Content = new StringContent("""{"requestSchemaVersion":"v2"}""", Encoding.UTF8, "application/json"),
            };
            unavailableRequest.Headers.Add("X-Correlation-Id", "corr_unavail_0000001");
            using HttpResponseMessage response = await unusableAuthorityApp.GetTestClient()
                .SendAsync(unavailableRequest, TestContext.Current.CancellationToken).ConfigureAwait(true);

            await AssertStrictV2HttpProblemAsync(
                response,
                HttpStatusCode.ServiceUnavailable,
                "CreateFolder",
                vocabulary,
                expectedCategory: "read_model_unavailable",
                expectedCode: "projection_unavailable",
                expectedClientAction: "retry").ConfigureAwait(true);
        }
        finally
        {
            await unusableAuthorityApp.DisposeAsync().ConfigureAwait(true);
        }

        // 3. Authenticated caller with fresh authority exercising all remaining direct runtime writers.
        WebApplication authorizedApp = await BuildPd10SeamHostAsync(
            includeIdentity: true,
            seedTenantAuthority: true,
            seedFolderAcl: false,
            mapHistoricalEndpoints: static app =>
            {
                app.MapPost("/api/v1/folders", () => Results.Accepted());
                app.MapGet("/api/v1/folders/{folderId}/lifecycle-status", () => Results.Ok());
            }).ConfigureAwait(true);
        try
        {
            HttpClient client = authorizedApp.GetTestClient();

            // 3a. Unknown /api/v2 route -> 404 SafeDenial.
            using (HttpRequestMessage unknownRoute = new(HttpMethod.Get, "/api/v2/unknown-operation"))
            {
                unknownRoute.Headers.Add("X-Correlation-Id", "corr_unknown_0000001");
                using HttpResponseMessage response = await client
                    .SendAsync(unknownRoute, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.NotFound,
                    operationId: null,
                    vocabulary,
                    expectedCategory: "tenant_access_denied",
                    expectedCode: "resource_unavailable",
                    expectedClientAction: "no_action").ConfigureAwait(true);
            }

            // 3b. Retired external /api/v1 route -> 404 SafeDenial via Pd10HistoricalRouteRetirement.
            using (HttpRequestMessage retiredV1 = new(HttpMethod.Get, "/api/v1/folders/folder_0000000001/lifecycle-status"))
            {
                retiredV1.Headers.Add("X-Correlation-Id", "corr_retired_0000001");
                using HttpResponseMessage response = await client
                    .SendAsync(retiredV1, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.NotFound,
                    operationId: null,
                    vocabulary,
                    expectedCategory: "tenant_access_denied",
                    expectedCode: "resource_unavailable",
                    expectedClientAction: "no_action").ConfigureAwait(true);
            }

            // 3c. Folder route without folder ACL grant -> 404 SafeDenial.
            using (HttpRequestMessage unauthorizedFolder = new(HttpMethod.Get, "/api/v2/folders/folder_0000000001/lifecycle-status"))
            {
                unauthorizedFolder.Headers.Add("X-Correlation-Id", "corr_denied_00000001");
                using HttpResponseMessage response = await client
                    .SendAsync(unauthorizedFolder, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.NotFound,
                    "GetFolderLifecycleStatus",
                    vocabulary,
                    expectedCategory: "tenant_access_denied",
                    expectedCode: "resource_unavailable",
                    expectedClientAction: "no_action").ConfigureAwait(true);
            }

            // 3d. Read route with Idempotency-Key -> 400 idempotency_key_not_allowed.
            using (HttpRequestMessage readKey = new(HttpMethod.Get, "/api/v2/folders/folder_0000000001/lifecycle-status"))
            {
                readKey.Headers.Add("Idempotency-Key", "key_read_00000000001");
                readKey.Headers.Add("X-Correlation-Id", "corr_readkey_0000001");
                using HttpResponseMessage response = await client
                    .SendAsync(readKey, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.BadRequest,
                    "GetFolderLifecycleStatus",
                    vocabulary,
                    expectedCategory: "validation_error",
                    expectedCode: "idempotency_key_not_allowed",
                    expectedClientAction: "revise_request").ConfigureAwait(true);
            }

            // 3e. Mutation with oversized body (> 1 MiB) -> 413 c4_input_limit_exceeded.
            using (HttpRequestMessage oversized = new(HttpMethod.Post, "/api/v2/folders")
            {
                Content = new ByteArrayContent(new byte[1_048_577]),
            })
            {
                oversized.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                oversized.Headers.Add("Idempotency-Key", "key_limit_0000000001");
                oversized.Headers.Add("X-Correlation-Id", "corr_limit_000000001");
                using HttpResponseMessage response = await client
                    .SendAsync(oversized, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.RequestEntityTooLarge,
                    "CreateFolder",
                    vocabulary,
                    expectedCategory: "input_limit_exceeded",
                    expectedCode: "c4_input_limit_exceeded",
                    expectedClientAction: "revise_request").ConfigureAwait(true);
            }

            // 3f. Mutation with v1 requestSchemaVersion -> 400 unsupported_request_schema_version.
            using (HttpRequestMessage wrongSchema = new(HttpMethod.Post, "/api/v2/folders")
            {
                Content = new StringContent("""{"requestSchemaVersion":"v1"}""", Encoding.UTF8, "application/json"),
            })
            {
                wrongSchema.Headers.Add("Idempotency-Key", "key_schema_000000001");
                wrongSchema.Headers.Add("X-Correlation-Id", "corr_schema_00000001");
                using HttpResponseMessage response = await client
                    .SendAsync(wrongSchema, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.BadRequest,
                    "CreateFolder",
                    vocabulary,
                    expectedCategory: "validation_error",
                    expectedCode: "unsupported_request_schema_version",
                    expectedClientAction: "revise_request").ConfigureAwait(true);
            }

            // 3g. Mutation with freshness header -> 400 unsupported_read_consistency (in global closed vocabulary).
            using (HttpRequestMessage wrongFreshness = new(HttpMethod.Post, "/api/v2/folders")
            {
                Content = new StringContent("""{"requestSchemaVersion":"v2"}""", Encoding.UTF8, "application/json"),
            })
            {
                wrongFreshness.Headers.Add("Idempotency-Key", "key_fresh_0000000001");
                wrongFreshness.Headers.Add("X-Correlation-Id", "corr_fresh_000000001");
                wrongFreshness.Headers.Add("X-Hexalith-Freshness", "eventually_consistent");
                using HttpResponseMessage response = await client
                    .SendAsync(wrongFreshness, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.BadRequest,
                    operationId: null,
                    vocabulary,
                    expectedCategory: "validation_error",
                    expectedCode: "unsupported_read_consistency",
                    expectedClientAction: "revise_request").ConfigureAwait(true);
            }

            // 3h. Mutation missing required request body -> 400 validation_error.
            using (HttpRequestMessage missingBody = new(HttpMethod.Post, "/api/v2/folders"))
            {
                missingBody.Headers.Add("Idempotency-Key", "key_nobody_000000001");
                missingBody.Headers.Add("X-Correlation-Id", "corr_nobody_00000001");
                using HttpResponseMessage response = await client
                    .SendAsync(missingBody, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.BadRequest,
                    "CreateFolder",
                    vocabulary,
                    expectedCategory: "validation_error",
                    expectedCode: "validation_error",
                    expectedClientAction: "revise_request").ConfigureAwait(true);
            }
        }
        finally
        {
            await authorizedApp.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Executes real historical handlers behind <see cref="Pd10V2CandidateCompatibilitySeam"/> to
    /// prove normalized Problem Details responses stay strictly inside the closed v2 vocabulary and
    /// undeclared or legacy v1 fields fail closed to canonical v2 envelopes.
    /// </summary>
    [Fact]
    public async Task Pd10V2SeamNormalizedHistoricalProblemsStayInsideClosedV2VocabularyAsync()
    {
        var vocabulary = LoadClosedVocabulary();

        WebApplication app = await BuildPd10SeamHostAsync(
            includeIdentity: true,
            seedTenantAuthority: true,
            seedFolderAcl: true,
            mapHistoricalEndpoints: static builder =>
            {
                builder.MapPost("/api/v1/folders/{folderId}/workspaces/{workspaceId}/files/add", (HttpContext ctx) =>
                {
                    string mode = ctx.Request.Query["mode"].ToString();
                    string correlation = "corr_file_0000000001";
                    return mode switch
                    {
                        "confidential" => FoldersDomainServiceEndpoints.ContentProblem("confidential_operation_not_durable", correlation),
                        "d9_limit" => FoldersDomainServiceEndpoints.ContentProblem("d9_inline_limit_exceeded", correlation),
                        "content_limit" => FoldersDomainServiceEndpoints.ContentProblem("file_content_limit_exceeded", correlation),
                        "lock_conflict" => FolderProblemDetailsFactory.ForDomain(
                            StatusCodes.Status409Conflict,
                            "lock_conflict",
                            "lock_conflict",
                            retryable: false,
                            correlationId: correlation,
                            taskId: "task_000000000000001"),
                        "lock_not_owned" => FoldersDomainServiceEndpoints.ContentProblem("lock_not_owned", correlation),
                        "lock_expired" => FoldersDomainServiceEndpoints.ContentProblem("lock_expired", correlation),
                        "dw39_not_found" => FolderAuthorizationDenialMapper.ToHttpResult(CreateAuthorizationDenial(
                            LayeredAuthorizationOutcomeCodes.SafeNotFound,
                            retryable: false)),
                        "dw39_policy_denied" => FolderAuthorizationDenialMapper.ToHttpResult(CreateAuthorizationDenial(
                            LayeredAuthorizationOutcomeCodes.DaprPolicyDenied,
                            retryable: false)),
                        "dw39_policy_unavailable" => FolderAuthorizationDenialMapper.ToHttpResult(CreateAuthorizationDenial(
                            LayeredAuthorizationOutcomeCodes.DaprPolicyDenied,
                            retryable: true)),
                        "undeclared_top_field" => Results.Problem(
                            type: "about:blank",
                            title: "Bad payload",
                            statusCode: StatusCodes.Status400BadRequest,
                            extensions: new Dictionary<string, object?>
                            {
                                ["category"] = "validation_error",
                                ["code"] = "validation_error",
                                ["message"] = "Bad.",
                                ["correlationId"] = correlation,
                                ["retryable"] = false,
                                ["clientAction"] = "revise_request",
                                ["rogueTopField"] = "leak",
                                ["details"] = new Dictionary<string, object?> { ["visibility"] = "metadata_only" },
                            }),
                        "undeclared_detail_key" => Results.Problem(
                            type: "about:blank",
                            title: "Bad payload",
                            statusCode: StatusCodes.Status400BadRequest,
                            extensions: new Dictionary<string, object?>
                            {
                                ["category"] = "validation_error",
                                ["code"] = "validation_error",
                                ["message"] = "Bad.",
                                ["correlationId"] = correlation,
                                ["retryable"] = false,
                                ["clientAction"] = "revise_request",
                                ["details"] = new Dictionary<string, object?>
                                {
                                    ["visibility"] = "metadata_only",
                                    ["rogueDetailKey"] = "leak",
                                },
                            }),
                        "undeclared_visibility" => Results.Problem(
                            type: "about:blank",
                            title: "Bad payload",
                            statusCode: StatusCodes.Status400BadRequest,
                            extensions: new Dictionary<string, object?>
                            {
                                ["category"] = "validation_error",
                                ["code"] = "validation_error",
                                ["message"] = "Bad.",
                                ["correlationId"] = correlation,
                                ["retryable"] = false,
                                ["clientAction"] = "revise_request",
                                ["details"] = new Dictionary<string, object?> { ["visibility"] = "public_undeclared" },
                            }),
                        _ => FoldersDomainServiceEndpoints.ContentProblem("concurrency_conflict", correlation),
                    };
                });

                builder.MapPost("/api/v1/folders/{folderId}/repository-bindings", (HttpContext ctx) =>
                {
                    string mode = ctx.Request.Query["mode"].ToString();
                    return mode == "reconciliation"
                        ? FolderProblemDetailsFactory.ForDomain(
                            StatusCodes.Status409Conflict,
                            "reconciliation_required",
                            "reconciliation_required",
                            retryable: false,
                            correlationId: "corr_bind_0000000001",
                            taskId: "task_000000000000001")
                        : FolderProblemDetailsFactory.ForDomain(
                            StatusCodes.Status503ServiceUnavailable,
                            "unknown_provider_outcome",
                            "unknown_provider_outcome",
                            retryable: false,
                            correlationId: "corr_bind_0000000001",
                            taskId: "task_000000000000001");
                });

                builder.MapGet("/api/v1/folders/{folderId}/audit-trail", (HttpContext ctx) =>
                {
                    string mode = ctx.Request.Query["mode"].ToString();
                    return mode == "filter"
                        ? FolderProblemDetailsFactory.ForAudit(
                            StatusCodes.Status400BadRequest,
                            "validation_error",
                            "filter_not_yet_supported",
                            retryable: false,
                            correlationId: "corr_audit_000000001",
                            taskId: "task_000000000000001",
                            todoRef: "C4")
                        : FolderProblemDetailsFactory.ForAudit(
                            StatusCodes.Status409Conflict,
                            "projection_stale",
                            "projection_stale",
                            retryable: true,
                            correlationId: "corr_audit_000000001",
                            taskId: "task_000000000000001");
                });

                builder.MapPost("/api/v1/provider-readiness/validations", () =>
                    FolderProblemDetailsFactory.ForProviderReadiness(
                        StatusCodes.Status429TooManyRequests,
                        "provider_rate_limited",
                        "provider_rate_limited",
                        retryable: true,
                        correlationId: "corr_provider_000001",
                        retryAfter: TimeSpan.FromSeconds(5)));
            }).ConfigureAwait(true);

        try
        {
            HttpClient client = app.GetTestClient();

            // Normalized pass-through cases on AddFile.
            (string Mode, HttpStatusCode Status, string Category, string Code, string Action)[] addFileCases =
            [
                ("confidential", HttpStatusCode.UnprocessableEntity, "validation_error", "confidential_operation_not_durable", "correct_input"),
            ("d9_limit", HttpStatusCode.RequestEntityTooLarge, "input_limit_exceeded", "d9_inline_limit_exceeded", "revise_request"),
            ("content_limit", HttpStatusCode.UnprocessableEntity, "input_limit_exceeded", "file_content_limit_exceeded", "revise_request"),
            ("lock_conflict", HttpStatusCode.Locked, "lock_conflict", "workspace_locked", "retry"),
            ("lock_not_owned", HttpStatusCode.Conflict, "lock_not_owned", "lock_not_owned", "revise_request"),
            ("lock_expired", HttpStatusCode.Gone, "lock_expired", "lock_expired", "retry"),
            ("concurrency", HttpStatusCode.Conflict, "concurrency_conflict", "concurrency_conflict", "revise_request"),
            // DW-39 / v1-only authorization denials collapse to canonical v2 SafeDenial / AuthorityUnavailable.
            ("dw39_not_found", HttpStatusCode.NotFound, "tenant_access_denied", "resource_unavailable", "no_action"),
            ("dw39_policy_denied", HttpStatusCode.NotFound, "tenant_access_denied", "resource_unavailable", "no_action"),
            ("dw39_policy_unavailable", HttpStatusCode.ServiceUnavailable, "read_model_unavailable", "projection_unavailable", "retry"),
            // Adversarial undeclared fields/keys/visibility MUST fail closed to canonical 503 AuthorityUnavailable.
            ("undeclared_top_field", HttpStatusCode.ServiceUnavailable, "read_model_unavailable", "projection_unavailable", "retry"),
            ("undeclared_detail_key", HttpStatusCode.ServiceUnavailable, "read_model_unavailable", "projection_unavailable", "retry"),
            ("undeclared_visibility", HttpStatusCode.ServiceUnavailable, "read_model_unavailable", "projection_unavailable", "retry"),
        ];

            foreach (var testCase in addFileCases)
            {
                using HttpRequestMessage request = new(
                    HttpMethod.Post,
                    $"/api/v2/folders/folder_0000000001/workspaces/workspace_00000001/files/add?mode={testCase.Mode}")
                {
                    Content = new StringContent("""{"requestSchemaVersion":"v2"}""", Encoding.UTF8, "application/json"),
                };
                request.Headers.Add("Idempotency-Key", $"key_{testCase.Mode}_0000000001");
                request.Headers.Add("X-Correlation-Id", "corr_file_0000000001");
                using HttpResponseMessage response = await client
                    .SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);

                IReadOnlyDictionary<string, string>? expectedDetails = testCase.Mode == "lock_expired"
                    ? new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["leaseStatus"] = "expired",
                        ["visibility"] = "metadata_only",
                    }
                    : null;

                await AssertStrictV2HttpProblemAsync(
                    response,
                    testCase.Status,
                    "AddFile",
                    vocabulary,
                    expectedCategory: testCase.Category,
                    expectedCode: testCase.Code,
                    expectedClientAction: testCase.Action,
                    expectedDetails: expectedDetails).ConfigureAwait(true);
            }

            // BindRepository reconciliation_required (details.finalState) and unknown_provider_outcome (details.finalState).
            foreach ((string mode, HttpStatusCode status, string category) in new[]
            {
            ("reconciliation", HttpStatusCode.Conflict, "reconciliation_required"),
            ("unknown", HttpStatusCode.ServiceUnavailable, "unknown_provider_outcome"),
        })
            {
                using HttpRequestMessage request = new(
                    HttpMethod.Post,
                    $"/api/v2/folders/folder_0000000001/repository-bindings?mode={mode}")
                {
                    Content = new StringContent(
                        """{"requestSchemaVersion":"v2","branchRefPolicy":{"requestSchemaVersion":"v2"}}""",
                        Encoding.UTF8,
                        "application/json"),
                };
                request.Headers.Add("Idempotency-Key", $"key_bind_{mode}_000001");
                request.Headers.Add("X-Correlation-Id", "corr_bind_0000000001");
                using HttpResponseMessage response = await client
                    .SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    status,
                    "BindRepository",
                    vocabulary,
                    expectedCategory: category,
                    expectedCode: category,
                    expectedClientAction: "wait_for_reconciliation").ConfigureAwait(true);
            }

            // ListAuditTrail with unsupported X-Hexalith-Freshness -> 400 unsupported_read_consistency (in per-operation inventory).
            using (HttpRequestMessage auditWrongFreshness = new(HttpMethod.Get, "/api/v2/folders/folder_0000000001/audit-trail"))
            {
                auditWrongFreshness.Headers.Add("X-Correlation-Id", "corr_audit_000000001");
                auditWrongFreshness.Headers.Add("X-Hexalith-Freshness", "read_your_writes");
                using HttpResponseMessage response = await client
                    .SendAsync(auditWrongFreshness, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.BadRequest,
                    "ListAuditTrail",
                    vocabulary,
                    expectedCategory: "validation_error",
                    expectedCode: "unsupported_read_consistency",
                    expectedClientAction: "revise_request").ConfigureAwait(true);
            }

            // ListAuditTrail filter_not_yet_supported (details.todoRef) and projection_stale (409).
            using (HttpRequestMessage auditFilter = new(HttpMethod.Get, "/api/v2/folders/folder_0000000001/audit-trail?mode=filter"))
            {
                auditFilter.Headers.Add("X-Correlation-Id", "corr_audit_000000001");
                using HttpResponseMessage response = await client
                    .SendAsync(auditFilter, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.BadRequest,
                    "ListAuditTrail",
                    vocabulary,
                    expectedCategory: "validation_error",
                    expectedCode: "filter_not_yet_supported",
                    expectedClientAction: "revise_request").ConfigureAwait(true);
            }

            using (HttpRequestMessage auditStale = new(HttpMethod.Get, "/api/v2/folders/folder_0000000001/audit-trail?mode=stale"))
            {
                auditStale.Headers.Add("X-Correlation-Id", "corr_audit_000000001");
                using HttpResponseMessage response = await client
                    .SendAsync(auditStale, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.Conflict,
                    "ListAuditTrail",
                    vocabulary,
                    expectedCategory: "projection_stale",
                    expectedCode: "projection_stale",
                    expectedClientAction: "retry").ConfigureAwait(true);
            }

            // ValidateProviderReadiness 429 provider_rate_limited (strips v1 retryAfterSeconds at top level).
            using (HttpRequestMessage providerRateLimited = new(HttpMethod.Post, "/api/v2/provider-readiness/validations")
            {
                Content = new StringContent("""{"providerBindingRef":"binding_0000000001"}""", Encoding.UTF8, "application/json"),
            })
            {
                providerRateLimited.Headers.Add("X-Correlation-Id", "corr_provider_000001");
                using HttpResponseMessage response = await client
                    .SendAsync(providerRateLimited, TestContext.Current.CancellationToken).ConfigureAwait(true);

                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.TooManyRequests,
                    "ValidateProviderReadiness",
                    vocabulary,
                    expectedCategory: "provider_rate_limited",
                    expectedCode: "provider_rate_limited",
                    expectedClientAction: "retry").ConfigureAwait(true);
            }
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Independently parses <c>hexalith.folders.v2.yaml</c> and confirms every operation status and
    /// runtime problem tuple enforced by <see cref="Pd10V2RuntimeResponseCatalog"/> belongs strictly
    /// to the closed PD10 v2 schema and enums.
    /// </summary>
    [Fact]
    public void Pd10V2RuntimeResponseCatalogMatchesIndependentYamlVocabulary()
    {
        var vocabulary = LoadClosedVocabulary();

        vocabulary.OperationStatuses.Count.ShouldBe(49);
        vocabulary.OperationProblemTuples.Count.ShouldBe(49);

        foreach ((string operationId, HashSet<int> statuses) in vocabulary.OperationStatuses)
        {
            foreach (int status in statuses)
            {
                Pd10V2RuntimeResponseCatalog.AllowsStatus(operationId, status).ShouldBeTrue($"{operationId} status {status}");
            }

            Pd10V2RuntimeResponseCatalog.AllowsStatus(operationId, 418).ShouldBeFalse($"{operationId} undeclared 418");
            Pd10V2RuntimeResponseCatalog.AllowsStatus(operationId, 403).ShouldBeFalse($"{operationId} forbidden 403");
        }

        int totalTuples = 0;
        foreach ((string operationId, HashSet<string> tuples) in vocabulary.OperationProblemTuples)
        {
            tuples.Count.ShouldBeGreaterThan(0, operationId);
            foreach (string tuple in tuples)
            {
                totalTuples++;
                Pd10V2RuntimeResponseCatalog.AllowsProblem(operationId, tuple).ShouldBeTrue($"{operationId} tuple {tuple}");

                string[] parts = tuple.Split('|');
                parts.Length.ShouldBe(6, tuple);
                int status = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
                string category = parts[1];
                string code = parts[2];
                string retryable = parts[3];
                string clientAction = parts[4];
                string[] detailKeys = parts[5].Split(',', StringSplitOptions.RemoveEmptyEntries);

                vocabulary.OperationStatuses[operationId].ShouldContain(status, $"{operationId} {tuple}");
                vocabulary.Categories.ShouldContain(category, $"{operationId} {tuple}");
                vocabulary.Codes.ShouldContain(code, $"{operationId} {tuple}");
                retryable.ShouldBeOneOf("true", "false");
                vocabulary.ClientActions.ShouldContain(clientAction, $"{operationId} {tuple}");
                detailKeys.ShouldContain("visibility", $"{operationId} {tuple}");
                foreach (string detailKey in detailKeys)
                {
                    vocabulary.DetailKeys.ShouldContain(detailKey, $"{operationId} {tuple}");
                }
            }

            Pd10V2RuntimeResponseCatalog.AllowsProblem(
                operationId,
                "400|validation_error|undeclared_code|false|revise_request|visibility").ShouldBeFalse();
        }

        totalTuples.ShouldBeGreaterThan(0);
    }

    /// <summary>
    /// Executes actual <see cref="IResult"/> responses from <see cref="FolderProblemDetailsFactory"/>,
    /// <see cref="FolderCanonicalErrorMapper"/>, <see cref="FoldersDomainServiceEndpoints"/>, and
    /// <see cref="FolderAuthorizationDenialMapper"/> via <see cref="DefaultHttpContext"/> and real
    /// ASP.NET Core Problem Details serialization, proving every live serialized field conforms to
    /// <c>hexalith.folders.v2.yaml</c> outside the exact pinned v1-only exclusion set.
    /// </summary>
    [Fact]
    public async Task LiveFolderProblemDetailsFactoryAndMappersMatchClosedV2VocabularyWithPinnedV1ExclusionsAsync()
    {
        var vocabulary = LoadClosedVocabulary();

        // Explicit pinned v1-only exclusions (all stripped, normalized, or replaced by Pd10V2CandidateCompatibilitySeam on v2).
        HashSet<string> pinnedV1OnlyTopLevelExtensions = new(StringComparer.Ordinal)
        {
            "taskId",            // Emitted on v1 Domain/Audit/Auth/PrivateContent; stripped on v2 by NormalizeHistoricalProblem.
            "retryAfterSeconds", // Emitted on v1 ProviderReadiness; stripped on v2 by NormalizeHistoricalProblem.
        };
        HashSet<string> pinnedV1OnlyAuthDetailKeys = new(StringComparer.Ordinal)
        {
            "layer",
            "policyClass",
            "freshnessClass",
            "timingBucket",
        };
        HashSet<string> pinnedV1OnlyCategories = new(StringComparer.Ordinal)
        {
            // DW-39 pre-existing v1 layered-authorization categories (replaced by SafeDenial/AuthorityUnavailable on v2).
            "not_found_to_caller",
            "policy_denied",
            "policy_evidence_unavailable",
            // Protected categories explicitly removed from PD10 v2 (FORBIDDEN_PROTECTED_CATEGORIES).
            "not_found",
            "folder_acl_denied",
            "audit_access_denied",
            // Legacy v1-only domain/auth/provider categories intercepted or fail-closed on v2.
            "authorization_denied",
            "already_archived",
            "path_policy_denied",
            "unsupported_command_type",
            "provider_transient_failure",
        };
        HashSet<string> pinnedV1OnlyCodes = new(StringComparer.Ordinal)
        {
            // Legacy v1 FolderCanonicalErrorMapper / endpoint codes (normalized or replaced on v2).
            "already_archived",
            "audit_access_denied",
            "authentication_failure",
            "authorization_denied",
            "denied_safe",
            "file_operation_failed",
            "folder_acl_denied",
            "internal_error",
            "lock_conflict", // Normalized to "workspace_locked" by NormalizeHistoricalProblem on v2.
            "malformed_provider_readiness_request",
            "not_found",
            "path_policy_denied",
            "path_validation_failed",
            "policy_denied",
            "provider_permission_insufficient",
            "provider_transient_failure",
            "redacted",
            "tenant_access_denied",
            "unsafe_correlation_id",
            "unsupported_command_type",
            // Private/native v1-only content endpoint codes (not exposed on /api/v2).
            "native_evidence_changed",
            "native_contention",
            "target_conflict",
            // Legacy v1 LayeredAuthorizationOutcomeCodes (FolderAuthorizationDenialMapper; intercepted on v2).
            LayeredAuthorizationOutcomeCodes.AuthenticationDenied,
            LayeredAuthorizationOutcomeCodes.SafeNotFound,
            LayeredAuthorizationOutcomeCodes.FolderAclDenied,
            LayeredAuthorizationOutcomeCodes.TenantProjectionUnavailable,
            LayeredAuthorizationOutcomeCodes.TenantProjectionStale,
            LayeredAuthorizationOutcomeCodes.FolderAclUnavailable,
            LayeredAuthorizationOutcomeCodes.FolderAclStale,
            LayeredAuthorizationOutcomeCodes.DaprPolicyDenied,
            LayeredAuthorizationOutcomeCodes.ClaimTransformDenied,
            LayeredAuthorizationOutcomeCodes.EventStoreValidatorDenied,
            LayeredAuthorizationOutcomeCodes.AuthorizationEvidenceMalformed,
            LayeredAuthorizationOutcomeCodes.TenantAccessDenied,
        };
        HashSet<string> pinnedV1OnlyClientActions = new(StringComparer.Ordinal)
        {
            "retry_after_release", // Normalized to "retry" on v2 by NormalizeHistoricalProblem.
            "retry_later",         // Normalized to "retry" on v2 by NormalizeHistoricalProblem.
        };

        HashSet<string> observedV1TopLevel = new(StringComparer.Ordinal);
        HashSet<string> observedV1DetailKeys = new(StringComparer.Ordinal);
        HashSet<string> observedV1Categories = new(StringComparer.Ordinal);
        HashSet<string> observedV1Codes = new(StringComparer.Ordinal);
        HashSet<string> observedV1ClientActions = new(StringComparer.Ordinal);

        ServiceProvider services = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();
        try
        {
            // 1. Every non-accepted FolderResultCode through FolderCanonicalErrorMapper -> FolderProblemDetailsFactory.ForDomain.
            foreach (FolderResultCode resultCode in Enum.GetValues<FolderResultCode>())
            {
                if (FolderResult.IsAcceptedCode(resultCode))
                {
                    continue;
                }

                (int status, string category, bool retryable, _) = FolderCanonicalErrorMapper.ForDomain(resultCode);
                IResult domainResult = FolderProblemDetailsFactory.ForDomain(
                    status,
                    category,
                    category,
                    retryable,
                    correlationId: "corr_domain_00000001",
                    taskId: "task_000000000000001");

                using JsonDocument doc = await ExecuteProblemResultAsync(domainResult, services).ConfigureAwait(true);
                ValidateSerializedProblem(
                    doc.RootElement,
                    vocabulary,
                    allowedExtraTopLevel: pinnedV1OnlyTopLevelExtensions,
                    allowedExtraDetailKeys: EmptySet,
                    allowedExtraCategories: pinnedV1OnlyCategories,
                    allowedExtraCodes: pinnedV1OnlyCodes,
                    allowedExtraClientActions: pinnedV1OnlyClientActions,
                    observedExtraTopLevel: observedV1TopLevel,
                    observedExtraDetailKeys: observedV1DetailKeys,
                    observedExtraCategories: observedV1Categories,
                    observedExtraCodes: observedV1Codes,
                    observedExtraClientActions: observedV1ClientActions,
                    label: $"ForDomain({resultCode})");
            }

            // 2. Direct FolderProblemDetailsFactory.ForDomain endpoint error calls not covered by FolderResultCode alone.
            (int Status, string Category, string Code, bool Retryable)[] domainDirectCases =
            [
                (StatusCodes.Status400BadRequest, "validation_error", "idempotency_key_not_allowed", false),
            (StatusCodes.Status400BadRequest, "validation_error", "unsupported_read_consistency", false),
            (StatusCodes.Status400BadRequest, "validation_error", "unsupported_request_schema_version", false),
            (StatusCodes.Status400BadRequest, "validation_error", "unsupported_archive_reason_code", false),
            (StatusCodes.Status400BadRequest, "validation_error", "acl_entry_id_mismatch", false),
            (StatusCodes.Status403Forbidden, "tenant_access_denied", "denied_safe", false),
            (StatusCodes.Status408RequestTimeout, "query_timeout", "query_timeout", true),
            (StatusCodes.Status413PayloadTooLarge, "response_limit_exceeded", "response_limit_exceeded", false),
            (StatusCodes.Status422UnprocessableEntity, "input_limit_exceeded", "input_limit_exceeded", false),
            (StatusCodes.Status422UnprocessableEntity, "commit_failed", "commit_failed", false),
            (StatusCodes.Status422UnprocessableEntity, "provider_failure_known", "provider_failure_known", false),
            (StatusCodes.Status503ServiceUnavailable, "idempotency_admission_unavailable", "idempotency_admission_unavailable", true),
            (StatusCodes.Status503ServiceUnavailable, "read_model_unavailable", "evidence_unavailable", true),
            (StatusCodes.Status503ServiceUnavailable, "internal_error", "archive_state_unsupported", false),
        ];
            foreach (var item in domainDirectCases)
            {
                IResult result = FolderProblemDetailsFactory.ForDomain(
                    item.Status,
                    item.Category,
                    item.Code,
                    item.Retryable,
                    correlationId: "corr_domain_00000001",
                    taskId: "task_000000000000001");
                using JsonDocument doc = await ExecuteProblemResultAsync(result, services).ConfigureAwait(true);
                ValidateSerializedProblem(
                    doc.RootElement,
                    vocabulary,
                    pinnedV1OnlyTopLevelExtensions,
                    EmptySet,
                    pinnedV1OnlyCategories,
                    pinnedV1OnlyCodes,
                    pinnedV1OnlyClientActions,
                    observedV1TopLevel,
                    observedV1DetailKeys,
                    observedV1Categories,
                    observedV1Codes,
                    observedV1ClientActions,
                    $"ForDomainDirect({item.Category}/{item.Code})");
            }

            // 3. FolderProblemDetailsFactory.ForAudit across all audit query & preflight branches.
            (int Status, string Category, string Code, bool Retryable, string? TodoRef)[] auditCases =
            [
                (StatusCodes.Status400BadRequest, "validation_error", "cursor_tampered", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "invalid_pagination", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "validation_error", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "filter_not_yet_supported", false, "C4"),
            (StatusCodes.Status400BadRequest, "validation_error", "idempotency_key_not_allowed", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "unsupported_read_consistency", false, null),
            (StatusCodes.Status401Unauthorized, "authentication_failure", "authentication_failure", false, null),
            (StatusCodes.Status403Forbidden, "tenant_access_denied", "tenant_access_denied", false, null),
            (StatusCodes.Status403Forbidden, "folder_acl_denied", "folder_acl_denied", false, null),
            (StatusCodes.Status403Forbidden, "audit_access_denied", "audit_access_denied", false, null),
            (StatusCodes.Status404NotFound, "not_found", "not_found", false, null),
            (StatusCodes.Status409Conflict, "projection_stale", "projection_stale", true, null),
            (StatusCodes.Status503ServiceUnavailable, "projection_unavailable", "projection_unavailable", true, null),
            (StatusCodes.Status503ServiceUnavailable, "read_model_unavailable", "read_model_unavailable", true, null),
            (StatusCodes.Status404NotFound, "redacted", "redacted", false, null),
            (StatusCodes.Status503ServiceUnavailable, "internal_error", "internal_error", false, null),
        ];
            foreach (var item in auditCases)
            {
                IResult result = FolderProblemDetailsFactory.ForAudit(
                    item.Status,
                    item.Category,
                    item.Code,
                    item.Retryable,
                    correlationId: "corr_audit_000000001",
                    taskId: "task_000000000000001",
                    todoRef: item.TodoRef);
                using JsonDocument doc = await ExecuteProblemResultAsync(result, services).ConfigureAwait(true);
                ValidateSerializedProblem(
                    doc.RootElement,
                    vocabulary,
                    pinnedV1OnlyTopLevelExtensions,
                    EmptySet,
                    pinnedV1OnlyCategories,
                    pinnedV1OnlyCodes,
                    pinnedV1OnlyClientActions,
                    observedV1TopLevel,
                    observedV1DetailKeys,
                    observedV1Categories,
                    observedV1Codes,
                    observedV1ClientActions,
                    $"ForAudit({item.Category}/{item.Code})");
            }

            // 4. FolderProblemDetailsFactory.ForProviderReadiness across all branches (including retryAfter).
            (int Status, string Category, string Code, bool Retryable, TimeSpan? RetryAfter)[] providerCases =
            [
                (StatusCodes.Status400BadRequest, "validation_error", "validation_error", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "invalid_pagination", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "unsafe_correlation_id", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "idempotency_key_not_allowed", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "unsupported_read_consistency", false, null),
            (StatusCodes.Status400BadRequest, "validation_error", "malformed_provider_readiness_request", false, null),
            (StatusCodes.Status401Unauthorized, "authentication_failure", "authentication_failure", false, null),
            (StatusCodes.Status403Forbidden, "authorization_denied", "denied_safe", false, null),
            (StatusCodes.Status404NotFound, "not_found", "not_found", false, null),
            (StatusCodes.Status429TooManyRequests, "provider_rate_limited", "provider_rate_limited", true, TimeSpan.FromSeconds(2)),
            (StatusCodes.Status503ServiceUnavailable, "projection_stale", "projection_stale", true, null),
            (StatusCodes.Status503ServiceUnavailable, "projection_unavailable", "projection_unavailable", true, null),
            (StatusCodes.Status503ServiceUnavailable, "provider_unavailable", "provider_unavailable", true, null),
            (StatusCodes.Status503ServiceUnavailable, "provider_transient_failure", "provider_transient_failure", true, TimeSpan.FromSeconds(1)),
            (StatusCodes.Status503ServiceUnavailable, "read_model_unavailable", "read_model_unavailable", true, null),
        ];
            foreach (var item in providerCases)
            {
                IResult result = FolderProblemDetailsFactory.ForProviderReadiness(
                    item.Status,
                    item.Category,
                    item.Code,
                    item.Retryable,
                    correlationId: "corr_provider_000001",
                    retryAfter: item.RetryAfter);
                using JsonDocument doc = await ExecuteProblemResultAsync(result, services).ConfigureAwait(true);
                ValidateSerializedProblem(
                    doc.RootElement,
                    vocabulary,
                    pinnedV1OnlyTopLevelExtensions,
                    EmptySet,
                    pinnedV1OnlyCategories,
                    pinnedV1OnlyCodes,
                    pinnedV1OnlyClientActions,
                    observedV1TopLevel,
                    observedV1DetailKeys,
                    observedV1Categories,
                    observedV1Codes,
                    observedV1ClientActions,
                    $"ForProviderReadiness({item.Category}/{item.Code})");
            }

            // 5. FolderProblemDetailsFactory.ForOpsConsole across all branches.
            (int Status, string Category, string Code, bool Retryable)[] opsConsoleCases =
            [
                (StatusCodes.Status400BadRequest, "validation_error", "validation_error", false),
            (StatusCodes.Status400BadRequest, "validation_error", "unsafe_correlation_id", false),
            (StatusCodes.Status400BadRequest, "validation_error", "idempotency_key_not_allowed", false),
            (StatusCodes.Status400BadRequest, "validation_error", "unsupported_read_consistency", false),
            (StatusCodes.Status401Unauthorized, "authentication_failure", "authentication_failure", false),
            (StatusCodes.Status403Forbidden, "authorization_denied", "denied_safe", false),
            (StatusCodes.Status404NotFound, "not_found", "not_found", false),
            (StatusCodes.Status409Conflict, "projection_stale", "projection_stale", true),
            (StatusCodes.Status503ServiceUnavailable, "projection_unavailable", "projection_unavailable", true),
            (StatusCodes.Status503ServiceUnavailable, "read_model_unavailable", "read_model_unavailable", true),
        ];
            foreach (var item in opsConsoleCases)
            {
                IResult result = FolderProblemDetailsFactory.ForOpsConsole(
                    item.Status,
                    item.Category,
                    item.Code,
                    item.Retryable,
                    correlationId: "corr_ops_00000000001");
                using JsonDocument doc = await ExecuteProblemResultAsync(result, services).ConfigureAwait(true);
                ValidateSerializedProblem(
                    doc.RootElement,
                    vocabulary,
                    pinnedV1OnlyTopLevelExtensions,
                    EmptySet,
                    pinnedV1OnlyCategories,
                    pinnedV1OnlyCodes,
                    pinnedV1OnlyClientActions,
                    observedV1TopLevel,
                    observedV1DetailKeys,
                    observedV1Categories,
                    observedV1Codes,
                    observedV1ClientActions,
                    $"ForOpsConsole({item.Category}/{item.Code})");
            }

            // 6. FoldersDomainServiceEndpoints.ContentProblem and PrivateContentProblem across every branch.
            string[] contentCodes =
            [
                "resource_unavailable",
            "file_policy_unavailable",
            "range_unsatisfiable",
            "file_content_limit_exceeded",
            "d9_inline_limit_exceeded",
            "path_validation_failed",
            "confidential_operation_not_durable",
            "concurrency_conflict",
            "lock_not_owned",
            "lock_expired",
            "validation_error",
            "content_evidence_invalid",
        ];
            foreach (string code in contentCodes)
            {
                IResult result = FoldersDomainServiceEndpoints.ContentProblem(code, "corr_content_0000001");
                using JsonDocument doc = await ExecuteProblemResultAsync(result, services).ConfigureAwait(true);
                ValidateSerializedProblem(
                    doc.RootElement,
                    vocabulary,
                    EmptySet,
                    EmptySet,
                    EmptySet,
                    pinnedV1OnlyCodes,
                    EmptySet,
                    observedV1TopLevel,
                    observedV1DetailKeys,
                    observedV1Categories,
                    observedV1Codes,
                    observedV1ClientActions,
                    $"ContentProblem({code})");
            }

            string[] privateContentCodes =
            [
                "resource_unavailable",
            "file_policy_unavailable",
            "file_content_limit_exceeded",
            "d9_inline_limit_exceeded",
            "path_validation_failed",
            "confidential_operation_not_durable",
            "native_evidence_changed",
            "native_contention",
            "idempotency_conflict",
            "target_conflict",
            "concurrency_conflict",
            "content_evidence_invalid",
        ];
            foreach (string code in privateContentCodes)
            {
                IResult result = FoldersDomainServiceEndpoints.PrivateContentProblem(
                    code,
                    "corr_private_0000001",
                    "task_000000000000001");
                using JsonDocument doc = await ExecuteProblemResultAsync(result, services).ConfigureAwait(true);
                ValidateSerializedProblem(
                    doc.RootElement,
                    vocabulary,
                    pinnedV1OnlyTopLevelExtensions,
                    EmptySet,
                    EmptySet,
                    pinnedV1OnlyCodes,
                    EmptySet,
                    observedV1TopLevel,
                    observedV1DetailKeys,
                    observedV1Categories,
                    observedV1Codes,
                    observedV1ClientActions,
                    $"PrivateContentProblem({code})");
            }

            // 7. FolderAuthorizationDenialMapper across every LayeredAuthorizationOutcomeCodes branch (DW-39 pinned).
            (string OutcomeCode, bool Retryable)[] authDenialCases =
            [
                (LayeredAuthorizationOutcomeCodes.AuthenticationDenied, false),
            (LayeredAuthorizationOutcomeCodes.SafeNotFound, false),
            (LayeredAuthorizationOutcomeCodes.FolderAclDenied, false),
            (LayeredAuthorizationOutcomeCodes.TenantProjectionUnavailable, true),
            (LayeredAuthorizationOutcomeCodes.TenantProjectionStale, true),
            (LayeredAuthorizationOutcomeCodes.FolderAclUnavailable, true),
            (LayeredAuthorizationOutcomeCodes.FolderAclStale, true),
            (LayeredAuthorizationOutcomeCodes.DaprPolicyDenied, true),
            (LayeredAuthorizationOutcomeCodes.DaprPolicyDenied, false),
            (LayeredAuthorizationOutcomeCodes.ClaimTransformDenied, false),
            (LayeredAuthorizationOutcomeCodes.EventStoreValidatorDenied, true),
            (LayeredAuthorizationOutcomeCodes.EventStoreValidatorDenied, false),
            (LayeredAuthorizationOutcomeCodes.AuthorizationEvidenceMalformed, true),
            (LayeredAuthorizationOutcomeCodes.AuthorizationEvidenceMalformed, false),
            (LayeredAuthorizationOutcomeCodes.TenantAccessDenied, false),
        ];
            foreach (var item in authDenialCases)
            {
                IResult result = FolderAuthorizationDenialMapper.ToHttpResult(
                    CreateAuthorizationDenial(item.OutcomeCode, item.Retryable));
                using JsonDocument doc = await ExecuteProblemResultAsync(result, services).ConfigureAwait(true);
                ValidateSerializedProblem(
                    doc.RootElement,
                    vocabulary,
                    pinnedV1OnlyTopLevelExtensions,
                    pinnedV1OnlyAuthDetailKeys,
                    pinnedV1OnlyCategories,
                    pinnedV1OnlyCodes,
                    EmptySet,
                    observedV1TopLevel,
                    observedV1DetailKeys,
                    observedV1Categories,
                    observedV1Codes,
                    observedV1ClientActions,
                    $"FolderAuthorizationDenialMapper({item.OutcomeCode}, retryable={item.Retryable})");
            }

            // Every pinned v1-only exclusion must be actively observed (zero stale/dead exclusions).
            observedV1TopLevel.SetEquals(pinnedV1OnlyTopLevelExtensions).ShouldBeTrue();
            observedV1DetailKeys.SetEquals(pinnedV1OnlyAuthDetailKeys).ShouldBeTrue();
            observedV1Categories.SetEquals(pinnedV1OnlyCategories).ShouldBeTrue();
            observedV1Codes.SetEquals(pinnedV1OnlyCodes).ShouldBeTrue();
            observedV1ClientActions.SetEquals(pinnedV1OnlyClientActions).ShouldBeTrue();
        }
        finally
        {
            await services.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Negative controls proving the independent closed-vocabulary validator fails whenever an
    /// undeclared top-level field, undeclared <c>details</c> key, undeclared <c>visibility</c>,
    /// undeclared <c>category</c>, undeclared <c>code</c>, undeclared <c>clientAction</c>, or
    /// missing required field is present.
    /// </summary>
    [Theory]
    [InlineData(
        """{"type":"about:blank","title":"T","status":400,"category":"validation_error","code":"validation_error","message":"M","correlationId":"corr_000000000000001","retryable":false,"clientAction":"revise_request","details":{"visibility":"metadata_only"},"unexpectedField":"boom"}""",
        "undeclared top-level field")]
    [InlineData(
        """{"type":"about:blank","title":"T","status":400,"category":"validation_error","code":"validation_error","message":"M","correlationId":"corr_000000000000001","retryable":false,"clientAction":"revise_request","details":{"visibility":"metadata_only","undeclaredDetail":"boom"}}""",
        "undeclared details key")]
    [InlineData(
        """{"type":"about:blank","title":"T","status":400,"category":"validation_error","code":"validation_error","message":"M","correlationId":"corr_000000000000001","retryable":false,"clientAction":"revise_request","details":{"visibility":"public"}}""",
        "undeclared visibility")]
    [InlineData(
        """{"type":"about:blank","title":"T","status":400,"category":"undeclared_category","code":"validation_error","message":"M","correlationId":"corr_000000000000001","retryable":false,"clientAction":"revise_request","details":{"visibility":"metadata_only"}}""",
        "undeclared category")]
    [InlineData(
        """{"type":"about:blank","title":"T","status":400,"category":"validation_error","code":"undeclared_code","message":"M","correlationId":"corr_000000000000001","retryable":false,"clientAction":"revise_request","details":{"visibility":"metadata_only"}}""",
        "undeclared code")]
    [InlineData(
        """{"type":"about:blank","title":"T","status":400,"category":"validation_error","code":"validation_error","message":"M","correlationId":"corr_000000000000001","retryable":false,"clientAction":"fix_request","details":{"visibility":"metadata_only"}}""",
        "undeclared clientAction")]
    [InlineData(
        """{"type":"about:blank","title":"T","status":400,"category":"validation_error","code":"validation_error","message":"M","retryable":false,"clientAction":"revise_request","details":{"visibility":"metadata_only"}}""",
        "missing required property")]
    public void ClosedVocabularyValidatorRejectsUndeclaredFieldsAndTokens(string json, string expectedFailureReason)
    {
        var vocabulary = LoadClosedVocabulary();
        using JsonDocument document = JsonDocument.Parse(json);

        ShouldAssertException exception = Should.Throw<ShouldAssertException>(() =>
            ValidateSerializedProblem(
                document.RootElement,
                vocabulary,
                allowedExtraTopLevel: EmptySet,
                allowedExtraDetailKeys: EmptySet,
                allowedExtraCategories: EmptySet,
                allowedExtraCodes: EmptySet,
                allowedExtraClientActions: EmptySet,
                observedExtraTopLevel: null,
                observedExtraDetailKeys: null,
                observedExtraCategories: null,
                observedExtraCodes: null,
                observedExtraClientActions: null,
                label: expectedFailureReason));

        exception.Message.ShouldContain(expectedFailureReason);
    }

    /// <summary>
    /// Verifies every <c>Results.Problem(</c> call site, every <c>application/problem+json</c>
    /// reference/writer, and any alternate ASP.NET Core Problem Details writer
    /// (<c>TypedResults.Problem(</c>, <c>new ProblemDetails</c>, <c>IProblemDetailsService</c>)
    /// across <c>src/Hexalith.Folders.Server/</c> is accounted for in the conformance inventory
    /// so a newly added ad-hoc Problem Details writer cannot silently bypass closed-vocabulary
    /// verification.
    /// </summary>
    [Fact]
    public void EveryServerResultsProblemAndDirectProblemWriterCallSiteIsAccountedFor()
    {
        // Expected inventory of Results.Problem(...) call sites per server source file:
        // - Authorization/FoldersDomainAuthorizationAdmissionStage.cs (3): internal EventStore /process admission stage (401, 400, SafeAclBootstrapDenial)
        // - FolderAuthorizationDenialMapper.cs (1): v1 layered authorization denial mapper (DW-39 tracked; intercepted on v2)
        // - FolderProblemDetailsFactory.cs (5): ForDomain, ForAudit, ForProviderReadiness, ForOpsConsole, ForConfidentialWithheld
        // - FoldersDomainServiceEndpoints.Content.cs (2): ContentProblem, PrivateContentProblem
        // - FoldersDomainServiceEndpoints.cs (3): /project 503/422 internal callbacks (2) + v1 GetFolderLifecycleStatus freshness 400 (1)
        // - FoldersDomainServiceRequestHandler.cs (2): internal EventStore /process processor cardinality guards (501, 500)
        Dictionary<string, int> expectedResultsProblemCounts = new(StringComparer.Ordinal)
        {
            ["Authorization/FoldersDomainAuthorizationAdmissionStage.cs"] = 3,
            ["FolderAuthorizationDenialMapper.cs"] = 1,
            ["FolderProblemDetailsFactory.cs"] = 5,
            ["FoldersDomainServiceEndpoints.Content.cs"] = 2,
            ["FoldersDomainServiceEndpoints.cs"] = 3,
            ["FoldersDomainServiceRequestHandler.cs"] = 2,
        };

        // Expected inventory of direct ContentType = "application/problem+json" writers:
        // - Pd10V2CandidateCompatibilitySeam.cs (3): WriteProblemAsync, WriteInputLimitProblemAsync, WriteValidationProblemAsync
        Dictionary<string, int> expectedDirectProblemWriters = new(StringComparer.Ordinal)
        {
            ["Pd10V2CandidateCompatibilitySeam.cs"] = 3,
        };

        // Expected inventory of all "application/problem+json" media-type occurrences across server sources:
        // - Pd10V2CandidateCompatibilitySeam.cs (4): 3 direct writers + 1 IsProblemDetailsResponse media-type check
        Dictionary<string, int> expectedProblemMediaTypeReferences = new(StringComparer.Ordinal)
        {
            ["Pd10V2CandidateCompatibilitySeam.cs"] = 4,
        };

        Dictionary<string, int> actualResultsProblemCounts = new(StringComparer.Ordinal);
        Dictionary<string, int> actualDirectProblemWriters = new(StringComparer.Ordinal);
        Dictionary<string, int> actualProblemMediaTypeReferences = new(StringComparer.Ordinal);
        Dictionary<string, int> actualTypedResultsProblemCounts = new(StringComparer.Ordinal);
        Dictionary<string, int> actualNewProblemDetailsCounts = new(StringComparer.Ordinal);
        Dictionary<string, int> actualProblemDetailsServiceCounts = new(StringComparer.Ordinal);

        foreach (string filePath in Directory.EnumerateFiles(ServerSourceRoot, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(ServerSourceRoot, filePath).Replace('\\', '/');
            string[] segments = relativePath.Split('/');
            if (segments.Any(static segment => segment is "bin" or "obj"))
            {
                continue;
            }

            string source = File.ReadAllText(filePath);
            int resultsProblemMatches = Regex.Matches(source, @"\bResults\.Problem\s*\(").Count;
            if (resultsProblemMatches > 0)
            {
                actualResultsProblemCounts[relativePath] = resultsProblemMatches;
            }

            int directWriterMatches = Regex.Matches(source, @"ContentType\s*=\s*""application/problem\+json""").Count;
            if (directWriterMatches > 0)
            {
                actualDirectProblemWriters[relativePath] = directWriterMatches;
            }

            int mediaTypeMatches = Regex.Matches(source, @"application/problem\+json", RegexOptions.IgnoreCase).Count;
            if (mediaTypeMatches > 0)
            {
                actualProblemMediaTypeReferences[relativePath] = mediaTypeMatches;
            }

            int typedResultsMatches = Regex.Matches(source, @"\bTypedResults\.Problem\s*\(").Count;
            if (typedResultsMatches > 0)
            {
                actualTypedResultsProblemCounts[relativePath] = typedResultsMatches;
            }

            int newProblemDetailsMatches = Regex.Matches(
                source,
                @"\bnew\s+(?:[A-Za-z_][A-Za-z0-9_.]*\.)?(?:(?:Http)?Validation)?ProblemDetails\b").Count;
            if (newProblemDetailsMatches > 0)
            {
                actualNewProblemDetailsCounts[relativePath] = newProblemDetailsMatches;
            }

            int problemDetailsServiceMatches = Regex.Matches(source, @"\bIProblemDetailsService\b").Count;
            if (problemDetailsServiceMatches > 0)
            {
                actualProblemDetailsServiceCounts[relativePath] = problemDetailsServiceMatches;
            }
        }

        actualResultsProblemCounts.OrderBy(static pair => pair.Key, StringComparer.Ordinal).ToArray()
            .ShouldBe(expectedResultsProblemCounts.OrderBy(static pair => pair.Key, StringComparer.Ordinal).ToArray());

        actualDirectProblemWriters.OrderBy(static pair => pair.Key, StringComparer.Ordinal).ToArray()
            .ShouldBe(expectedDirectProblemWriters.OrderBy(static pair => pair.Key, StringComparer.Ordinal).ToArray());

        actualProblemMediaTypeReferences.OrderBy(static pair => pair.Key, StringComparer.Ordinal).ToArray()
            .ShouldBe(expectedProblemMediaTypeReferences.OrderBy(static pair => pair.Key, StringComparer.Ordinal).ToArray());

        actualTypedResultsProblemCounts.ShouldBeEmpty("Unexpected TypedResults.Problem(...) writer found outside inventory.");
        actualNewProblemDetailsCounts.ShouldBeEmpty("Unexpected direct ProblemDetails instantiation found outside inventory.");
        actualProblemDetailsServiceCounts.ShouldBeEmpty("Unexpected IProblemDetailsService usage found outside inventory.");
    }

    /// <summary>
    /// Executes and verifies the exact emitted Problem Details payloads for the 3 <c>Results.Problem</c>
    /// call sites in <see cref="FoldersDomainServiceEndpoints"/> (<c>/project</c> 503/422 internal callbacks
    /// and v1/v2 <c>GetFolderLifecycleStatus</c> freshness 400) and all 5 <c>Results.Problem</c> call sites
    /// across <see cref="FoldersDomainAuthorizationAdmissionStage"/> (3) and <see cref="FoldersDomainServiceRequestHandler"/> (2)
    /// (internal EventStore <c>/process</c> callback).
    /// </summary>
    [Fact]
    public async Task InternalProcessAndProjectAndV1LifecycleProblemSitesEmitDocumentedShapesAsync()
    {
        var vocabulary = LoadClosedVocabulary();

        // Part A: Execute all 5 internal /process Results.Problem sites across
        // FoldersDomainAuthorizationAdmissionStage (401, 400, SafeAclBootstrapDenial) and
        // FoldersDomainServiceRequestHandler (501, 500).
        ServiceProvider services = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();
        try
        {
            InMemoryFolderTenantAccessProjectionStore tenantStore = new();
            await tenantStore.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = "tenant-a",
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-a"] = new("user-a", "Administrator"),
                },
                Watermark = 1,
                ProjectionWatermark = "tenant-a:1",
                LastEventTimestamp = ReferenceTimestamp,
            }, TestContext.Current.CancellationToken).ConfigureAwait(true);

            SystemUtcClock clock = new();
            LayeredFolderAuthorizationService authorizer = new(
                new TenantAccessAuthorizer(tenantStore, clock, new TenantAccessOptions()),
                new AllowingTestFolderPermissionEvidenceProvider(),
                new HistoricalMutationAllowingValidator(),
                new HistoricalMutationAllowingDaprPolicy(),
                clock);

            TestTenantContextAccessor identity = new("tenant-a", "user-a");

            CommandEnvelope validCommand = new(
                MessageId: "msg_0000000000000001",
                TenantId: "tenant-a",
                Domain: FoldersServerModule.DomainName,
                AggregateId: "folder_0000000001",
                CommandType: FoldersServerModule.ArchiveFolderCommandType,
                Payload: [],
                CorrelationId: "corr_proc_0000000001",
                CausationId: null,
                UserId: "user-a",
                Extensions: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["taskId"] = "task_000000000000001",
                });

            // 1. Site 1 (401): HumanAuthorityReceiptVerifier rejects unauthenticated /process caller.
            FoldersDomainServiceRequestHandler receiptHandler = new(
                [],
                authorizer,
                identity,
                new TestClaimTransformEvidenceAccessor(identity, requireIdentity: false, validateActionToken: false),
                new FolderCommandActionTokenMapper(),
                new ScopedLayeredFolderAuthorizationResultAccessor(),
                humanReceiptVerifier: new HumanAuthorityReceiptVerifier(
                    new HttpContextAccessor(),
                    new ConfigurationBuilder().Build(),
                    TimeProvider.System));
            IResult receiptDenied = await receiptHandler.ProcessAsync(
                new DomainServiceRequest(validCommand, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            using (JsonDocument doc = await ExecuteProblemResultAsync(receiptDenied, services).ConfigureAwait(true))
            {
                JsonElement root = doc.RootElement;
                root.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status401Unauthorized);
                root.GetProperty("category").GetString().ShouldBe("authentication_failure");
                root.GetProperty("code").GetString().ShouldBe("authentication_failure");
                root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
                root.GetProperty("clientAction").GetString().ShouldBe("authenticate");
                root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
            }

            // 2. Site 2 (400): Malformed process envelope (missing taskId extension).
            FoldersDomainServiceRequestHandler noProcessorHandler = new(
                [],
                authorizer,
                identity,
                new TestClaimTransformEvidenceAccessor(identity, requireIdentity: false, validateActionToken: false),
                new FolderCommandActionTokenMapper(),
                new ScopedLayeredFolderAuthorizationResultAccessor());
            CommandEnvelope invalidEnvelopeCommand = validCommand with { Extensions = null };
            IResult malformedEnvelope = await noProcessorHandler.ProcessAsync(
                new DomainServiceRequest(invalidEnvelopeCommand, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            using (JsonDocument doc = await ExecuteProblemResultAsync(malformedEnvelope, services).ConfigureAwait(true))
            {
                JsonElement root = doc.RootElement;
                root.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status400BadRequest);
                root.GetProperty("category").GetString().ShouldBe("validation_error");
                root.GetProperty("code").GetString().ShouldBe("validation_error");
                root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
                root.GetProperty("clientAction").GetString().ShouldBe("correct_request");
                root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
            }

            // 3. Site 3 (501): No domain processor registered.
            IResult noProcessorResult = await noProcessorHandler.ProcessAsync(
                new DomainServiceRequest(validCommand, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            using (JsonDocument doc = await ExecuteProblemResultAsync(noProcessorResult, services).ConfigureAwait(true))
            {
                JsonElement root = doc.RootElement;
                root.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status501NotImplemented);
                root.GetProperty("title").GetString().ShouldBe("No Folders domain processor is registered.");
            }

            // 4. Site 4 (500): Multiple domain processors registered.
            FoldersDomainServiceRequestHandler multiProcessorHandler = new(
                [new NoOpTestDomainProcessor(), new NoOpTestDomainProcessor()],
                authorizer,
                identity,
                new TestClaimTransformEvidenceAccessor(identity, requireIdentity: false, validateActionToken: false),
                new FolderCommandActionTokenMapper(),
                new ScopedLayeredFolderAuthorizationResultAccessor());
            IResult multiProcessorResult = await multiProcessorHandler.ProcessAsync(
                new DomainServiceRequest(validCommand, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            using (JsonDocument doc = await ExecuteProblemResultAsync(multiProcessorResult, services).ConfigureAwait(true))
            {
                JsonElement root = doc.RootElement;
                root.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status500InternalServerError);
                root.GetProperty("title").GetString().ShouldBe("Multiple Folders domain processors are registered; the dispatcher requires exactly one.");
            }

            // 5. Site 5 (SafeAclBootstrapDenial: 403 permission_denied and 503 authorization_unavailable).
            CommandEnvelope bootstrapMismatchCommand = validCommand with
            {
                TenantId = "other-tenant",
                AggregateId = "other-tenant",
                CommandType = FoldersServerModule.InitializeOrganizationAclBaselineCommandType,
            };
            IResult bootstrapDenied = await noProcessorHandler.ProcessAsync(
                new DomainServiceRequest(bootstrapMismatchCommand, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            using (JsonDocument doc = await ExecuteProblemResultAsync(bootstrapDenied, services).ConfigureAwait(true))
            {
                JsonElement root = doc.RootElement;
                root.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status403Forbidden);
                root.GetProperty("category").GetString().ShouldBe("authorization_denied");
                root.GetProperty("code").GetString().ShouldBe("permission_denied");
                root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
                root.GetProperty("clientAction").GetString().ShouldBe("request_access");
                root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
            }

            IResult malformedCurrentStateDenied = await noProcessorHandler.ProcessAsync(
                new DomainServiceRequest(
                    validCommand,
                    CurrentState: JsonSerializer.SerializeToElement(new { events = "invalid-retained-events", currentSequence = 1 })),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            using (JsonDocument doc = await ExecuteProblemResultAsync(malformedCurrentStateDenied, services).ConfigureAwait(true))
            {
                JsonElement root = doc.RootElement;
                root.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status503ServiceUnavailable);
                root.GetProperty("category").GetString().ShouldBe("authorization_unavailable");
                root.GetProperty("code").GetString().ShouldBe("authorization_unavailable");
                root.GetProperty("retryable").GetBoolean().ShouldBeTrue();
                root.GetProperty("clientAction").GetString().ShouldBe("retry");
                root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
            }
        }
        finally
        {
            await services.DisposeAsync().ConfigureAwait(true);
        }

        // Part B: Execute all 3 Results.Problem sites in FoldersDomainServiceEndpoints.cs.
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddLogging();
        builder.Services.AddProblemDetails();
        builder.Services.AddFoldersServerTestDefaults();
        builder.AddFoldersServerHost();
        builder.Services.PostConfigure<Microsoft.AspNetCore.Authorization.AuthorizationOptions>(static options =>
        {
            options.FallbackPolicy = null;
            options.AddPolicy(
                EventStoreHttpHostSecurityExtensions.HumanPolicy,
                static policy => policy.RequireAssertion(static _ => true));
        });
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton<IFolderTenantAccessProjectionStore, InMemoryFolderTenantAccessProjectionStore>();
        builder.Services.RemoveAll<IEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<InMemoryEffectivePermissionsReadModel>();
        builder.Services.AddSingleton<IEffectivePermissionsReadModel>(static sp =>
            sp.GetRequiredService<InMemoryEffectivePermissionsReadModel>());
        builder.Services.RemoveAll<IFolderPermissionEvidenceProvider>();
        builder.Services.AddSingleton<IFolderPermissionEvidenceProvider, AllowingTestFolderPermissionEvidenceProvider>();
        builder.Services.RemoveAll<IDomainProjectionHandler>();
        builder.Services.AddSingleton<IDomainProjectionHandler, ThrowingTestProjectionHandler>();
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, HistoricalMutationAllowingValidator>();
        builder.Services.RemoveAll<IDaprPolicyEvidenceProvider>();
        builder.Services.AddSingleton<IDaprPolicyEvidenceProvider, HistoricalMutationAllowingDaprPolicy>();
        TestTenantContextAccessor endpointIdentity = new("tenant-a", "user-a");
        builder.Services.RemoveAll<ITenantContextAccessor>();
        builder.Services.AddSingleton<ITenantContextAccessor>(endpointIdentity);
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor(endpointIdentity, requireIdentity: false, validateActionToken: false));
        builder.Services.RemoveAll<HumanAuthorityReceiptVerifier>();
        for (int index = builder.Services.Count - 1; index >= 0; index--)
        {
            if (builder.Services[index].ImplementationType?.Name is "EventStoreHttpHostSecurityStartupValidator"
                or "FoldersAuthSchemeValidator")
            {
                builder.Services.RemoveAt(index);
            }
        }

        WebApplication app = builder.Build();
        try
        {
            InMemoryFolderTenantAccessProjectionStore endpointTenants = (InMemoryFolderTenantAccessProjectionStore)app.Services
                .GetRequiredService<IFolderTenantAccessProjectionStore>();
            await endpointTenants.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = "tenant-a",
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-a"] = new("user-a", "Administrator"),
                },
                Watermark = 1,
                ProjectionWatermark = "tenant-a:1",
                LastEventTimestamp = ReferenceTimestamp,
            }, TestContext.Current.CancellationToken).ConfigureAwait(true);

            InMemoryEffectivePermissionsReadModel endpointPermissions = (InMemoryEffectivePermissionsReadModel)app.Services
                .GetRequiredService<IEffectivePermissionsReadModel>();
            endpointPermissions.Save(new EffectivePermissionsReadModelSnapshot(
                ManagedTenantId: "tenant-a",
                OrganizationId: "organization-a",
                FolderId: "folder_0000000001",
                LifecycleState: EffectivePermissionsFolderLifecycleState.Active,
                EvidenceRows:
                [
                    new EffectivePermissionEvidenceRow(
                        EffectivePermissionEvidenceSource.OrganizationBaselineGrant,
                        EffectivePermissionPrincipal.User("user-a"),
                        "read_metadata",
                        Sequence: 1,
                        EffectiveAt: ReferenceTimestamp),
                ],
                Freshness: new EffectivePermissionsFreshness(
                    ReadConsistency: "read_your_writes",
                    ObservedAt: ReferenceTimestamp,
                    ProjectionWatermark: "permission_watermark_v1",
                    Stale: false,
                    ReasonCode: null),
                RevocationFreshnessEstablished: true,
                TaskScope: null));

            app.UsePd10V2CandidateCompatibilitySeam();
            app.UseRouting();
            app.UseAuthorization();
            app.MapFoldersDomainServiceEndpoints();
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

            HttpClient client = app.GetTestClient();

            // 1. Site 1 (/project 503): projection handler throws OperationalStatusUnavailableException.
            ProjectionRequest unavailableProjection = new(
                TenantId: "tenant-a",
                Domain: FoldersServerModule.DomainName,
                AggregateId: "folder_0000000001",
                Events: []);
            using (HttpRequestMessage request = new(HttpMethod.Post, FoldersServerModule.ProjectRoute)
            {
                Content = new StringContent(JsonSerializer.Serialize(unavailableProjection), Encoding.UTF8, "application/json"),
            })
            using (HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true))
            {
                response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
                response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
                using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
                doc.RootElement.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status503ServiceUnavailable);
                doc.RootElement.GetProperty("category").GetString().ShouldBe("projection_unavailable");
            }

            // 2. Site 2 (/project 422): unrecognized stored event type triggers projection_unreadable.
            ProjectionRequest unreadableProjection = new(
                TenantId: "tenant-a",
                Domain: FoldersServerModule.DomainName,
                AggregateId: "folder_0000000001",
                Events:
                [
                    new ProjectionEventDto(
                        "Unknown.Unregistered.EventType",
                        [],
                        "json",
                        1,
                        ReferenceTimestamp,
                        "corr_proj_0000000001"),
                ]);
            using (HttpRequestMessage request = new(HttpMethod.Post, FoldersServerModule.ProjectRoute)
            {
                Content = new StringContent(JsonSerializer.Serialize(unreadableProjection), Encoding.UTF8, "application/json"),
            })
            using (HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true))
            {
                response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
                response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
                using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
                doc.RootElement.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status422UnprocessableEntity);
                doc.RootElement.GetProperty("category").GetString().ShouldBe("projection_unreadable");
                doc.RootElement.GetProperty("code").GetString().ShouldBe("projection_unreadable");
            }

            // 3. Site 3 (GetFolderLifecycleStatus 400 unsupported_read_consistency): both raw v1 and v2 seam-normalized.
            using (HttpRequestMessage v1FreshnessRequest = new(HttpMethod.Get, "/api/v1/folders/folder_0000000001/lifecycle-status"))
            {
                v1FreshnessRequest.Headers.Add("X-Correlation-Id", "corr_life_0000000001");
                v1FreshnessRequest.Headers.Add("X-Hexalith-Task-Id", "task_000000000000001");
                v1FreshnessRequest.Headers.Add("X-Hexalith-Freshness", "read_your_writes");
                using HttpResponseMessage response = await client.SendAsync(v1FreshnessRequest, TestContext.Current.CancellationToken).ConfigureAwait(true);
                response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
                response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
                using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
                JsonElement root = doc.RootElement;
                root.GetProperty("status").GetInt32().ShouldBe(StatusCodes.Status400BadRequest);
                root.GetProperty("category").GetString().ShouldBe("validation_error");
                root.GetProperty("code").GetString().ShouldBe("unsupported_read_consistency");
                root.GetProperty("retryable").GetBoolean().ShouldBeFalse();
                root.GetProperty("clientAction").GetString().ShouldBe("no_action");
                root.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
            }

            using (HttpRequestMessage v2FreshnessRequest = new(HttpMethod.Get, "/api/v2/folders/folder_0000000001/lifecycle-status"))
            {
                v2FreshnessRequest.Headers.Add("X-Correlation-Id", "corr_life_0000000001");
                v2FreshnessRequest.Headers.Add("X-Hexalith-Freshness", "read_your_writes");
                using HttpResponseMessage response = await client.SendAsync(v2FreshnessRequest, TestContext.Current.CancellationToken).ConfigureAwait(true);
                await AssertStrictV2HttpProblemAsync(
                    response,
                    HttpStatusCode.BadRequest,
                    "GetFolderLifecycleStatus",
                    vocabulary,
                    expectedCategory: "validation_error",
                    expectedCode: "unsupported_read_consistency",
                    expectedClientAction: "revise_request").ConfigureAwait(true);
            }
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static async Task<WebApplication> BuildPd10SeamHostAsync(
        bool includeIdentity,
        bool seedTenantAuthority,
        bool seedFolderAcl,
        Action<WebApplication> mapHistoricalEndpoints,
        bool seedStaleTenantAuthority = false)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddLogging();
        builder.Services.AddProblemDetails();
        builder.Services.AddFoldersLayeredAuthorization();
        builder.Services.AddSingleton<IPd10AuthorizationAuditSink, LoggingPd10AuthorizationAuditSink>();
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, HistoricalMutationAllowingValidator>();
        builder.Services.RemoveAll<IDaprPolicyEvidenceProvider>();
        builder.Services.AddSingleton<IDaprPolicyEvidenceProvider, HistoricalMutationAllowingDaprPolicy>();

        if (includeIdentity)
        {
            TestTenantContextAccessor identity = new("tenant-a", "user-a");
            builder.Services.AddSingleton<ITenantContextAccessor>(identity);
            builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor(identity, requireIdentity: false, validateActionToken: false));
        }
        else
        {
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddOptions<TenantContextOptions>();
            builder.Services.AddSingleton<ITenantContextAccessor, HttpContextTenantContextAccessor>();
            builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor("tenant-a", "user-a", requireIdentity: false, validateActionToken: false));
        }

        WebApplication app = builder.Build();

        if (seedTenantAuthority)
        {
            InMemoryFolderTenantAccessProjectionStore tenants = (InMemoryFolderTenantAccessProjectionStore)app.Services
                .GetRequiredService<IFolderTenantAccessProjectionStore>();
            await tenants.SaveAsync(new FolderTenantAccessProjection
            {
                TenantId = "tenant-a",
                Enabled = true,
                Principals = new Dictionary<string, FolderTenantPrincipalEvidence>(StringComparer.Ordinal)
                {
                    ["user-a"] = new("user-a", "Administrator"),
                },
                Watermark = 1,
                ProjectionWatermark = "tenant-a:1",
                LastEventTimestamp = seedStaleTenantAuthority
                    ? DateTimeOffset.UtcNow.AddDays(-7)
                    : ReferenceTimestamp,
            }, CancellationToken.None).ConfigureAwait(false);
        }

        if (seedFolderAcl)
        {
            InMemoryEffectivePermissionsReadModel permissions = (InMemoryEffectivePermissionsReadModel)app.Services
                .GetRequiredService<IEffectivePermissionsReadModel>();
            string[] actions = Pd10ProtectedOperationCatalog.Descriptors
                .Select(static descriptor => descriptor.ActionToken)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            EffectivePermissionEvidenceRow[] rows = actions
                .Select((action, index) => new EffectivePermissionEvidenceRow(
                    EffectivePermissionEvidenceSource.OrganizationBaselineGrant,
                    EffectivePermissionPrincipal.User("user-a"),
                    action,
                    Sequence: index + 1,
                    EffectiveAt: ReferenceTimestamp))
                .ToArray();

            permissions.Save(new EffectivePermissionsReadModelSnapshot(
                ManagedTenantId: "tenant-a",
                OrganizationId: "organization-a",
                FolderId: "folder_0000000001",
                LifecycleState: EffectivePermissionsFolderLifecycleState.Active,
                EvidenceRows: rows,
                Freshness: new EffectivePermissionsFreshness(
                    ReadConsistency: "read_your_writes",
                    ObservedAt: ReferenceTimestamp,
                    ProjectionWatermark: "permission_watermark_v1",
                    Stale: false,
                    ReasonCode: null),
                RevocationFreshnessEstablished: true,
                TaskScope: null));
        }

        app.UsePd10V2CandidateCompatibilitySeam();
        app.UseRouting();
        app.UsePd10HistoricalRouteRetirement();
        mapHistoricalEndpoints(app);
        await app.StartAsync(CancellationToken.None).ConfigureAwait(false);
        return app;
    }

    private static async Task AssertStrictV2HttpProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string? operationId,
        (HashSet<string> TopLevelProperties,
            HashSet<string> RequiredProperties,
            HashSet<string> Categories,
            HashSet<string> Codes,
            HashSet<string> ClientActions,
            HashSet<string> DetailKeys,
            HashSet<string> VisibilityValues,
            IReadOnlyDictionary<string, HashSet<int>> OperationStatuses,
            IReadOnlyDictionary<string, HashSet<string>> OperationProblemTuples) vocabulary,
        string expectedCategory,
        string expectedCode,
        string expectedClientAction,
        IReadOnlyDictionary<string, string>? expectedDetails = null)
    {
        response.StatusCode.ShouldBe(expectedStatus);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        string body = await response.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false);
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;

        ValidateSerializedProblem(
            root,
            vocabulary,
            allowedExtraTopLevel: EmptySet,
            allowedExtraDetailKeys: EmptySet,
            allowedExtraCategories: EmptySet,
            allowedExtraCodes: EmptySet,
            allowedExtraClientActions: EmptySet,
            observedExtraTopLevel: null,
            observedExtraDetailKeys: null,
            observedExtraCategories: null,
            observedExtraCodes: null,
            observedExtraClientActions: null,
            label: $"{operationId ?? "direct"} {(int)expectedStatus}");

        root.GetProperty("status").GetInt32().ShouldBe((int)expectedStatus);
        root.GetProperty("category").GetString().ShouldBe(expectedCategory);
        root.GetProperty("code").GetString().ShouldBe(expectedCode);
        root.GetProperty("clientAction").GetString().ShouldBe(expectedClientAction);

        if (expectedDetails is not null)
        {
            JsonElement details = root.GetProperty("details");
            foreach ((string key, string expectedValue) in expectedDetails)
            {
                details.TryGetProperty(key, out JsonElement actualElement)
                    .ShouldBeTrue($"{operationId ?? "direct"}: details must include '{key}'");
                actualElement.GetString().ShouldBe(expectedValue, $"{operationId ?? "direct"}: details.{key}");
            }
        }

        if (operationId is not null)
        {
            vocabulary.OperationStatuses[operationId].ShouldContain((int)expectedStatus, operationId);
            string detailKeys = string.Join(
                ',',
                root.GetProperty("details").EnumerateObject()
                    .Select(static property => property.Name)
                    .Order(StringComparer.Ordinal));
            string tuple = string.Join(
                '|',
                root.GetProperty("status").GetInt32(),
                root.GetProperty("category").GetString(),
                root.GetProperty("code").GetString(),
                root.GetProperty("retryable").GetBoolean() ? "true" : "false",
                root.GetProperty("clientAction").GetString(),
                detailKeys);
            vocabulary.OperationProblemTuples[operationId].ShouldContain(tuple, $"{operationId} tuple {tuple}");
        }
    }

    private static async Task<JsonDocument> ExecuteProblemResultAsync(IResult result, IServiceProvider services)
    {
        DefaultHttpContext context = new()
        {
            RequestServices = services,
        };
        using MemoryStream body = new();
        context.Response.Body = body;

        await result.ExecuteAsync(context).ConfigureAwait(false);

        context.Response.StatusCode.ShouldBeGreaterThanOrEqualTo(400);
        context.Response.ContentType.ShouldNotBeNull();
        context.Response.ContentType!.StartsWith("application/problem+json", StringComparison.OrdinalIgnoreCase).ShouldBeTrue();
        body.Position = 0;
        return await JsonDocument.ParseAsync(body).ConfigureAwait(false);
    }

    private static void ValidateSerializedProblem(
        JsonElement root,
        (HashSet<string> TopLevelProperties,
            HashSet<string> RequiredProperties,
            HashSet<string> Categories,
            HashSet<string> Codes,
            HashSet<string> ClientActions,
            HashSet<string> DetailKeys,
            HashSet<string> VisibilityValues,
            IReadOnlyDictionary<string, HashSet<int>> OperationStatuses,
            IReadOnlyDictionary<string, HashSet<string>> OperationProblemTuples) vocabulary,
        IReadOnlySet<string> allowedExtraTopLevel,
        IReadOnlySet<string> allowedExtraDetailKeys,
        IReadOnlySet<string> allowedExtraCategories,
        IReadOnlySet<string> allowedExtraCodes,
        IReadOnlySet<string> allowedExtraClientActions,
        HashSet<string>? observedExtraTopLevel,
        HashSet<string>? observedExtraDetailKeys,
        HashSet<string>? observedExtraCategories,
        HashSet<string>? observedExtraCodes,
        HashSet<string>? observedExtraClientActions,
        string label)
    {
        root.ValueKind.ShouldBe(JsonValueKind.Object, label);

        foreach (string required in vocabulary.RequiredProperties)
        {
            root.TryGetProperty(required, out _).ShouldBeTrue($"{label}: missing required property '{required}'");
        }

        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (vocabulary.TopLevelProperties.Contains(property.Name))
            {
                continue;
            }

            if (allowedExtraTopLevel.Contains(property.Name))
            {
                observedExtraTopLevel?.Add(property.Name);
                continue;
            }

            false.ShouldBeTrue($"{label}: undeclared top-level field '{property.Name}'");
        }

        string category = root.GetProperty("category").GetString() ?? string.Empty;
        if (!vocabulary.Categories.Contains(category))
        {
            if (allowedExtraCategories.Contains(category))
            {
                observedExtraCategories?.Add(category);
            }
            else
            {
                false.ShouldBeTrue($"{label}: undeclared category '{category}'");
            }
        }

        string code = root.GetProperty("code").GetString() ?? string.Empty;
        if (!vocabulary.Codes.Contains(code))
        {
            if (allowedExtraCodes.Contains(code))
            {
                observedExtraCodes?.Add(code);
            }
            else
            {
                false.ShouldBeTrue($"{label}: undeclared code '{code}'");
            }
        }

        string clientAction = root.GetProperty("clientAction").GetString() ?? string.Empty;
        if (!vocabulary.ClientActions.Contains(clientAction))
        {
            if (allowedExtraClientActions.Contains(clientAction))
            {
                observedExtraClientActions?.Add(clientAction);
            }
            else
            {
                false.ShouldBeTrue($"{label}: undeclared clientAction '{clientAction}'");
            }
        }

        JsonElement retryable = root.GetProperty("retryable");
        (retryable.ValueKind is JsonValueKind.True or JsonValueKind.False)
            .ShouldBeTrue($"{label}: retryable must be boolean");

        JsonElement details = root.GetProperty("details");
        details.ValueKind.ShouldBe(JsonValueKind.Object, $"{label}: details must be object");
        details.TryGetProperty("visibility", out JsonElement visibilityElement)
            .ShouldBeTrue($"{label}: details must include visibility");
        string visibility = visibilityElement.GetString() ?? string.Empty;
        vocabulary.VisibilityValues.Contains(visibility)
            .ShouldBeTrue($"{label}: undeclared visibility '{visibility}'");

        foreach (JsonProperty detail in details.EnumerateObject())
        {
            if (vocabulary.DetailKeys.Contains(detail.Name))
            {
                continue;
            }

            if (allowedExtraDetailKeys.Contains(detail.Name))
            {
                observedExtraDetailKeys?.Add(detail.Name);
                continue;
            }

            false.ShouldBeTrue($"{label}: undeclared details key '{detail.Name}'");
        }
    }

    private static LayeredFolderAuthorizationResult CreateAuthorizationDenial(string outcomeCode, bool retryable)
        => LayeredFolderAuthorizationResult.Denied(
            new LayeredFolderAuthorizationDecisionSnapshot(
                TerminalLayer: AuthorizationLayer.FolderAcl,
                OutcomeCode: outcomeCode,
                Retryable: retryable,
                FreshnessClass: "fresh",
                FreshnessWatermark: null,
                CorrelationId: "corr_auth_0000000001",
                TaskId: "task_000000000000001",
                ActorSafeIdentifier: "actor-safe",
                OperationPolicyClass: "mutation",
                TimingBucket: "normal",
                DecidedAt: ReferenceTimestamp),
            [AuthorizationLayer.JwtValidation, AuthorizationLayer.FolderAcl]);

    private static (HashSet<string> TopLevelProperties,
        HashSet<string> RequiredProperties,
        HashSet<string> Categories,
        HashSet<string> Codes,
        HashSet<string> ClientActions,
        HashSet<string> DetailKeys,
        HashSet<string> VisibilityValues,
        IReadOnlyDictionary<string, HashSet<int>> OperationStatuses,
        IReadOnlyDictionary<string, HashSet<string>> OperationProblemTuples) LoadClosedVocabulary()
    {
        YamlStream stream = new();
        using StreamReader reader = File.OpenText(V2ContractPath);
        stream.Load(reader);
        YamlMappingNode root = stream.Documents.Single().RootNode.ShouldBeOfType<YamlMappingNode>();

        YamlMappingNode schemas = Mapping(Mapping(root, "components"), "schemas");
        YamlMappingNode problemDetails = Mapping(schemas, "ProblemDetails");
        Scalar(problemDetails, "additionalProperties").ShouldBe("false");

        YamlMappingNode problemProperties = Mapping(problemDetails, "properties");
        HashSet<string> topLevelProperties = new(problemProperties.Children.Keys.Select(Scalar), StringComparer.Ordinal);
        HashSet<string> requiredProperties = new(Sequence(problemDetails, "required").Children.Select(Scalar), StringComparer.Ordinal);
        HashSet<string> categories = new(Sequence(Mapping(schemas, "CanonicalErrorCategory"), "enum").Children.Select(Scalar), StringComparer.Ordinal);
        HashSet<string> codes = new(Sequence(Mapping(schemas, "CanonicalErrorCode"), "enum").Children.Select(Scalar), StringComparer.Ordinal);
        HashSet<string> clientActions = new(Sequence(Mapping(problemProperties, "clientAction"), "enum").Children.Select(Scalar), StringComparer.Ordinal);

        YamlMappingNode details = Mapping(problemProperties, "details");
        Scalar(details, "additionalProperties").ShouldBe("false");
        YamlMappingNode detailProperties = Mapping(details, "properties");
        HashSet<string> detailKeys = new(detailProperties.Children.Keys.Select(Scalar), StringComparer.Ordinal);
        HashSet<string> visibilityValues = new(Sequence(Mapping(detailProperties, "visibility"), "enum").Children.Select(Scalar), StringComparer.Ordinal);

        Dictionary<string, HashSet<int>> operationStatuses = new(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>> operationProblemTuples = new(StringComparer.Ordinal);
        string[] httpMethods = ["delete", "get", "head", "options", "patch", "post", "put", "trace"];
        foreach (KeyValuePair<YamlNode, YamlNode> pathEntry in Mapping(root, "paths").Children)
        {
            YamlMappingNode pathItem = pathEntry.Value.ShouldBeOfType<YamlMappingNode>();
            foreach (string method in httpMethods)
            {
                if (!pathItem.Children.TryGetValue(new YamlScalarNode(method), out YamlNode? operationNode))
                {
                    continue;
                }

                YamlMappingNode operation = operationNode.ShouldBeOfType<YamlMappingNode>();
                string operationId = Scalar(operation, "operationId");
                HashSet<int> statuses = new(
                    Mapping(operation, "responses").Children.Keys
                        .Select(Scalar)
                        .Where(static status => int.TryParse(status, System.Globalization.CultureInfo.InvariantCulture, out _))
                        .Select(static status => int.Parse(status, System.Globalization.CultureInfo.InvariantCulture)));
                operationStatuses[operationId] = statuses;

                HashSet<string> tuples = new(
                    Sequence(operation, "x-hexalith-runtime-problem-inventory").Children
                        .Cast<YamlMappingNode>()
                        .Select(static entry => string.Join(
                            '|',
                            Scalar(entry, "status"),
                            Scalar(entry, "category"),
                            Scalar(entry, "code"),
                            Scalar(entry, "retryable"),
                            Scalar(entry, "clientAction"),
                            string.Join(',', Sequence(entry, "detailKeys").Children.Select(Scalar).Order(StringComparer.Ordinal)))),
                    StringComparer.Ordinal);
                operationProblemTuples[operationId] = tuples;
            }
        }

        return (
            topLevelProperties,
            requiredProperties,
            categories,
            codes,
            clientActions,
            detailKeys,
            visibilityValues,
            operationStatuses,
            operationProblemTuples);
    }

    private static YamlMappingNode Mapping(YamlMappingNode mapping, string key)
        => mapping.Children[new YamlScalarNode(key)].ShouldBeOfType<YamlMappingNode>();

    private static YamlSequenceNode Sequence(YamlMappingNode mapping, string key)
        => mapping.Children[new YamlScalarNode(key)].ShouldBeOfType<YamlSequenceNode>();

    private static string Scalar(YamlMappingNode mapping, string key)
        => Scalar(mapping.Children[new YamlScalarNode(key)]);

    private static string Scalar(YamlNode node)
        => node.ShouldBeOfType<YamlScalarNode>().Value ?? string.Empty;

    private static string FindRepositoryRoot()
        => RepositoryTestPaths.FindRoot()
            ?? throw new DirectoryNotFoundException("Could not locate Hexalith.Folders repository root.");

    private sealed class AllowingTestFolderPermissionEvidenceProvider : IFolderPermissionEvidenceProvider
    {
        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(FolderPermissionEvidenceResult.Allowed("folder_watermark_v1"));
    }

    private sealed class NoOpTestDomainProcessor : IDomainProcessor
    {
        public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
            => Task.FromResult(DomainResult.NoOp());
    }

    private sealed class ThrowingTestProjectionHandler : IDomainProjectionHandler
    {
        public string Domain => FoldersServerModule.DomainName;

        public ProjectionResponse Project(ProjectionRequest request)
            => throw new OperationalStatusUnavailableException();
    }
}

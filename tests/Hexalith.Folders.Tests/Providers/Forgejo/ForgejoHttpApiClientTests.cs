using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hexalith.Folders.Providers.Abstractions;
using Hexalith.Folders.Providers.Forgejo;
using Hexalith.Folders.Providers.Shared;
using Hexalith.Folders.Providers.RateLimiting;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Providers.Forgejo;

public sealed class ForgejoHttpApiClientTests
{
    [Theory]
    [InlineData(1, "RateLimit")]
    [InlineData(2, "AmbiguousMutationResponse")]
    public async Task QuotaDenialIsDistinctFromAnUnconfirmedWrite(int tenantLimit, string failure)
    {
        using var limiter = ProviderRateLimitChaosTests.CreateLimiter(new() { TenantLimit = tenantLimit });
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        CancellationToken token = TestContext.Current.CancellationToken;
        using HttpClient http = new(new ProviderRateLimitingHandler(handler, limiter, "tenant-a", "forgejo", token));
        ForgejoHttpApiClient client = new(http, new Uri("https://forgejo.example.test/"));
        await using var scope = client.ConfigureAwait(false);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(CreationRequest(), token);
        result.FailureCondition.ToString().ShouldBe(failure);
        handler.Requests.Count.ShouldBe(tenantLimit);
        handler.Requests.Count(request => request.Method == HttpMethod.Post).ShouldBe(tenantLimit - 1);
    }

    [Fact]
    public async Task SingleConcurrencySlotSucceedsAcrossSequentialReadinessBindingAndConflictReconciliation()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using SingleSlotProviderRateLimiter limiter = new();

        RecordingHttpMessageHandler readinessHandler = new(
            JsonResponse(HttpStatusCode.OK, """{"id":7,"login":"forgejo-user"}"""),
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            JsonResponse(HttpStatusCode.OK, """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
            JsonResponse(HttpStatusCode.OK, """{"name":"main","protected":true,"effective_branch_protection_name":"main"}"""),
            JsonResponse(HttpStatusCode.OK, """{"rule_name":"main"}"""));
        using (HttpClient http = new(new ProviderRateLimitingHandler(readinessHandler, limiter, "tenant-a", "forgejo", token)))
        {
            ForgejoHttpApiClient client = new(http, new Uri("https://forgejo.example.test/"));
            await using var scope = client.ConfigureAwait(false);
            ForgejoReadinessResult readiness = await client.GetReadinessAsync(
                new(
                    "tenant-a",
                    "organization-a",
                    "binding-a",
                    ProviderCredentialMode.UserDelegatedReference,
                    ForgejoProviderConstants.ApiSurfaceVersion,
                    "16.0.3",
                    "safe-target",
                    "correlation-a",
                    Target()),
                token);
            readiness.IsSuccess.ShouldBeTrue(readiness.FailureCondition?.ToString());
        }

        readinessHandler.Requests.Count.ShouldBe(6);
        limiter.AvailablePermits.ShouldBe(1);

        RecordingHttpMessageHandler bindingHandler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            JsonResponse(HttpStatusCode.OK, """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
            JsonResponse(HttpStatusCode.OK, """{"name":"main","protected":true,"effective_branch_protection_name":"main"}"""),
            JsonResponse(HttpStatusCode.OK, """{"rule_name":"main"}"""));
        using (HttpClient http = new(new ProviderRateLimitingHandler(bindingHandler, limiter, "tenant-a", "forgejo", token)))
        {
            ForgejoHttpApiClient client = new(http, new Uri("https://forgejo.example.test/"));
            await using var scope = client.ConfigureAwait(false);
            ForgejoRepositoryBindingResult binding = await client.ValidateRepositoryBindingAsync(BindingRequest(), token);
            binding.IsSuccess.ShouldBeTrue(binding.FailureCondition?.ToString());
        }

        bindingHandler.Requests.Count.ShouldBe(4);
        limiter.AvailablePermits.ShouldBe(1);

        RecordingHttpMessageHandler conflictHandler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            new HttpResponseMessage(HttpStatusCode.Conflict),
            JsonResponse(HttpStatusCode.OK, """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""));
        using (HttpClient http = new(new ProviderRateLimitingHandler(conflictHandler, limiter, "tenant-a", "forgejo", token)))
        {
            ForgejoHttpApiClient client = new(http, new Uri("https://forgejo.example.test/"));
            await using var scope = client.ConfigureAwait(false);
            ForgejoRepositoryCreationResult created = await client.CreateRepositoryAsync(
                CreationRequest(Target(expectedCanonicalRepositoryId: "42", equivalentExistingAuthorized: true)),
                token);
            created.IsSuccess.ShouldBeTrue(created.FailureCondition?.ToString());
            created.EquivalentExisting.ShouldBeTrue();
        }

        conflictHandler.Requests.Count.ShouldBe(3);
        limiter.AvailablePermits.ShouldBe(1);
    }

    [Theory]
    [InlineData("available", true)]
    [InlineData("deleted", false)]
    [InlineData("denied", false)]
    [InlineData("wrong-target", false)]
    [InlineData("missing-permission", false)]
    public async Task PreparationRequiresObservationOfExactBoundRepositoryAndContentsPermission(string scenario, bool ready)
    {
        HttpResponseMessage repository = scenario switch
        {
            "deleted" => new(HttpStatusCode.NotFound),
            "denied" => new(HttpStatusCode.Forbidden),
            "wrong-target" => JsonResponse(HttpStatusCode.OK,
                """{"id":42,"name":"different-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
            "missing-permission" => JsonResponse(HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":false,"admin":true}}"""),
            _ => JsonResponse(HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
        };
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"id":7,"login":"forgejo-user"}"""),
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""), repository,
            JsonResponse(HttpStatusCode.OK, """{"name":"main","protected":false}"""));
        await using ForgejoHttpApiClient client = CreateClient(handler);
        var result = await client.GetReadinessAsync(new("tenant-a", "organization-a", "binding-a",
            ProviderCredentialMode.UserDelegatedReference, ForgejoProviderConstants.ApiSurfaceVersion,
            "16.0.3", "safe-target", "correlation-a", Target() with { RequireProtectedRef = false }), TestContext.Current.CancellationToken);
        result.IsSuccess.ShouldBe(ready);
        if (ready)
        {
            result.Permissions!.SupportsWorkspacePreparation.ShouldBeTrue();
            ForgejoReadinessMapper.ToOperationRows(result.Permissions).Single(row => row.OperationId == ProviderOperationCatalog.WorkspacePreparation)
                .Support.ShouldBe(ProviderOperationSupport.Supported);
        }
        handler.Requests[3].Uri.AbsolutePath.ShouldBe("/api/v1/repos/forgejo-owner/forgejo-repository");
        handler.Requests.ShouldAllBe(request => request.Method == HttpMethod.Get
            && request.AuthorizedOrigin == new Uri("https://forgejo.example.test/"));
    }

    [Fact]
    public async Task CreateRepositoryDispatchesOneExactMutationAndReturnsCanonicalIdentity()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(
                HttpStatusCode.Created,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main"}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.EquivalentExisting.ShouldBeFalse();
        result.CanonicalRepositoryId.ShouldBe("42");
        RecordedHttpRequest request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.AuthorizedOrigin.ShouldBe(new Uri("https://forgejo.example.test/"));
        request.Uri.AbsoluteUri.ShouldBe("https://forgejo.example.test/api/v1/orgs/forgejo-owner/repos");
        request.ContentType.ShouldStartWith("application/json");
        using JsonDocument body = JsonDocument.Parse(request.Body.ShouldNotBeNull());
        body.RootElement.GetProperty("name").GetString().ShouldBe("forgejo-repository");
        body.RootElement.GetProperty("private").GetBoolean().ShouldBeTrue();
        body.RootElement.GetProperty("auto_init").GetBoolean().ShouldBeFalse();
        body.RootElement.GetProperty("default_branch").GetString().ShouldBe("main");
        body.RootElement.EnumerateObject().Select(static property => property.Name)
            .ShouldBe(["auto_init", "default_branch", "name", "private"], ignoreOrder: true);
    }

    [Fact]
    public async Task CreateRepositoryCancellationBeforeDispatchMakesNoHttpCall()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.Created, """{"id":42}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(),
            cancellation.Token);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task CreateRejectsLiveVersionMismatchBeforeMutation()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"15.0.7"}"""));
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.VersionIncompatible);
        handler.Requests.ShouldHaveSingleItem().Uri.AbsolutePath.ShouldBe("/api/v1/version");
    }

    [Fact]
    public async Task CreateConflictWithoutAuthorizedObservationDoesNotReadTheRepository()
    {
        RecordingHttpMessageHandler handler = new(new HttpResponseMessage(HttpStatusCode.Conflict));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.RepositoryConflict);
        result.SuppressMutationRetry.ShouldBeTrue();
        handler.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Post);
    }

    [Fact]
    public async Task CreateConflictPerformsOneIdentityObservationAndNeverRetriesMutation()
    {
        RecordingHttpMessageHandler handler = new(
            new HttpResponseMessage(HttpStatusCode.Conflict),
            JsonResponse(
                HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(Target(expectedCanonicalRepositoryId: "42", equivalentExistingAuthorized: true)),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.EquivalentExisting.ShouldBeTrue();
        result.CanonicalRepositoryId.ShouldBe("42");
        handler.Requests.Count.ShouldBe(2);
        handler.Requests.Count(static request => request.Method == HttpMethod.Post).ShouldBe(1);
        handler.Requests[1].Method.ShouldBe(HttpMethod.Get);
        handler.Requests[1].Uri.AbsoluteUri.ShouldBe(
            "https://forgejo.example.test/api/v1/repos/forgejo-owner/forgejo-repository");
    }

    [Fact]
    public async Task DestinationDenialDuringConflictReconciliationSuppressesMutationRetry()
    {
        RecordingHttpMessageHandler handler = new(
            new HttpResponseMessage(HttpStatusCode.Conflict),
            new ProviderDestinationProhibitedException());
        await using ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(Target(expectedCanonicalRepositoryId: "42", equivalentExistingAuthorized: true)),
            TestContext.Current.CancellationToken);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.EndpointDestinationProhibited);
        result.SuppressMutationRetry.ShouldBeTrue();
        handler.Requests.Select(static request => request.Method).ShouldBe([HttpMethod.Post, HttpMethod.Get]);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task ValidationStatusesDoNotReconcileAnAuthorizedExistingIdentity(HttpStatusCode statusCode)
    {
        RecordingHttpMessageHandler handler = new(new HttpResponseMessage(statusCode));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(Target(expectedCanonicalRepositoryId: "42", equivalentExistingAuthorized: true)),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ValidationFailure);
        result.SuppressMutationRetry.ShouldBeTrue();
        handler.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Post);
    }

    [Fact]
    public async Task CreateConflictWithDifferentDefaultBranchDoesNotClaimEquivalence()
    {
        RecordingHttpMessageHandler handler = new(
            new HttpResponseMessage(HttpStatusCode.Conflict),
            JsonResponse(
                HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"trunk","permissions":{"pull":true,"admin":true}}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(Target(expectedCanonicalRepositoryId: "42", equivalentExistingAuthorized: true)),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.DefaultBranchConflict);
        result.SuppressMutationRetry.ShouldBeTrue();
        handler.Requests.Count(static request => request.Method == HttpMethod.Post).ShouldBe(1);
        handler.Requests.Count(static request => request.Method == HttpMethod.Get).ShouldBe(1);
    }

    [Fact]
    public async Task CreateConflictWithDifferentOwnerLoginRemainsConflict()
    {
        RecordingHttpMessageHandler handler = new(
            new HttpResponseMessage(HttpStatusCode.Conflict),
            JsonResponse(
                HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"other-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(Target(expectedCanonicalRepositoryId: "42", equivalentExistingAuthorized: true)),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.RepositoryConflict);
        result.SuppressMutationRetry.ShouldBeTrue();
        handler.Requests.Count(static request => request.Method == HttpMethod.Get).ShouldBe(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AmbiguousMutationResponsesAreUnknownAndNeverRetried(HttpStatusCode statusCode)
    {
        HttpResponseMessage response = new(statusCode);
        response.Headers.TryAddWithoutValidation("Retry-After", "30");
        RecordingHttpMessageHandler handler = new(response);
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.AmbiguousMutationResponse);
        result.RetryAfter.ShouldBe(TimeSpan.FromSeconds(30));
        handler.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Post);
    }

    [Fact]
    public async Task MalformedCreatedResponseIsAmbiguousAndDoesNotLeakOrRetry()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.Created, """{"id":"repo-secret","name":"wrong"}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.AmbiguousMutationResponse);
        JsonSerializer.Serialize(result).ShouldNotContain("repo-secret", Case.Sensitive);
        handler.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Post);
    }

    [Fact]
    public async Task MutationTimeoutAfterDispatchIsUnknownAndNeverRetried()
    {
        RecordingHttpMessageHandler handler = new(new TaskCanceledException("provider-secret-timeout"));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.TimeoutDuringMutation);
        JsonSerializer.Serialize(result).ShouldNotContain("provider-secret-timeout", Case.Sensitive);
        handler.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Post);
    }

    [Fact]
    public async Task ValidateBindingRejectsLiveVersionMismatchBeforeRepositoryObservation()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"15.0.7"}"""));
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.VersionIncompatible);
        handler.Requests.ShouldHaveSingleItem().Uri.AbsolutePath.ShouldBe("/api/v1/version");
    }

    [Fact]
    public async Task ValidateBindingObservesExactRepositoryBranchAndProtection()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(
                HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
            JsonResponse(
                HttpStatusCode.OK,
                """{"name":"release/1.0","protected":true,"effective_branch_protection_name":"release/*"}"""),
            JsonResponse(HttpStatusCode.OK, """{"rule_name":"release/*"}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(Target(
                expectedCanonicalRepositoryId: "42",
                equivalentExistingAuthorized: true,
                selectedRef: "release/1.0")),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.EquivalentExisting.ShouldBeTrue();
        result.CanonicalRepositoryId.ShouldBe("42");
        handler.Requests.Select(static request => request.Method).ShouldAllBe(static method => method == HttpMethod.Get);
        handler.Requests.Select(static request => request.Uri.AbsoluteUri).ShouldBe(
        [
            "https://forgejo.example.test/api/v1/repos/forgejo-owner/forgejo-repository",
            "https://forgejo.example.test/api/v1/repos/forgejo-owner/forgejo-repository/branches/release%2F1.0",
            "https://forgejo.example.test/api/v1/repos/forgejo-owner/forgejo-repository/branch_protections/release%2F%2A",
        ]);
    }

    [Theory]
    [InlineData("16.0.3+gitea-1.22.0", true)]
    [InlineData("15.0.7+gitea-1.22.0", false)]
    [InlineData("16.0.3+unrecognized", false)]
    public async Task BindingVersionPreflightUsesTheExistingSupportedReleaseNormalization(string version, bool accepted)
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new { version })),
            JsonResponse(HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
            JsonResponse(HttpStatusCode.OK, """{"name":"main","protected":false}"""));
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(Target() with { RequireProtectedRef = false }), TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.IsSuccess.ShouldBe(accepted);
        if (accepted) handler.Requests.Count.ShouldBe(3);
        else
        {
            result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.VersionIncompatible);
            handler.Requests.ShouldHaveSingleItem().Uri.AbsolutePath.ShouldBe("/api/v1/version");
        }
    }

    [Theory]
    [InlineData("default", "DefaultBranchConflict")]
    [InlineData("contents", "ContentsPermissionInsufficient")]
    [InlineData("administration", "AdministrationPermissionInsufficient")]
    [InlineData("visibility", "RepositoryConflict")]
    public async Task ValidateBindingFailsClosedOnRepositoryPolicyMismatch(
        string mismatch,
        string expectedFailureName)
    {
        string response = mismatch switch
        {
            "default" => """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"trunk","permissions":{"pull":true,"admin":true}}""",
            "contents" => """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":false,"admin":true}}""",
            "administration" => """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":false}}""",
            _ => """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":false,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}""",
        };
        RecordingHttpMessageHandler handler = new(JsonResponse(HttpStatusCode.OK, response));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(Enum.Parse<ForgejoApiFailureCondition>(expectedFailureName));
        handler.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Get);
    }

    [Fact]
    public async Task UnsupportedRefKindFailsBeforeAnyProviderObservation()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"id":42}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(Target(refKind: ProviderRepositoryRefKind.Tag)),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.UnsupportedRefOperation);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task CrossOriginRedirectIsRejectedWithoutFollowingTheCredential()
    {
        HttpResponseMessage redirect = new(HttpStatusCode.TemporaryRedirect);
        redirect.Headers.Location = new Uri("https://attacker.example.test/api/v1/repositories");
        RecordingHttpMessageHandler handler = new(redirect);
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.RedirectCrossOrigin);
        handler.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Post);
    }

    [Fact]
    public async Task OversizedRepositoryObservationFailsClosedBeforeBranchAccess()
    {
        string oversized = "{\"padding\":\"" + new string('a', (256 * 1024) + 1) + "\"}";
        RecordingHttpMessageHandler handler = new(JsonResponse(HttpStatusCode.OK, oversized));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.MalformedResponse);
        handler.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Get);
    }

    [Fact]
    public async Task ConcreteFactoryAppliesBearerProductHeaderAndCredentialFreeUri()
    {
        const string credential = "provider-secret-bearer-a";
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"id":7,"login":"forgejo-user"}"""),
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""));
        using HttpClient http = new(handler);
        http.DefaultRequestHeaders.Add("X-Ambient", "synthetic-default");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Ambient/1.0");
        ForgejoHttpApiClientFactory factory = new(() => http);
        await using ForgejoCredentialLease lease = ForgejoCredentialLease.CreateForTesting(credential);
        IForgejoApiClient client = await factory.CreateAsync(
            new ForgejoApiClientRequest(
                ForgejoProviderConstants.ProductHeader,
                new Uri("https://forgejo.example.test/"),
                ForgejoProviderConstants.ApiSurfaceVersion,
                ProviderCredentialMode.UserDelegatedReference,
                "binding-a",
                "correlation-a", "tenant-a"),
            lease,
            TestContext.Current.CancellationToken);
        await using var clientScope = client.ConfigureAwait(false);
        http.DefaultRequestHeaders.Select(header => header.Key).ShouldBe(["Authorization", "User-Agent"], ignoreOrder: true);

        ForgejoReadinessResult result = await client.GetReadinessAsync(
            new ForgejoReadinessRequest(
                "tenant-a",
                "organization-a",
                "binding-a",
                ProviderCredentialMode.UserDelegatedReference,
                ForgejoProviderConstants.ApiSurfaceVersion,
                "16.0.3",
                "safe-target-a",
                "correlation-a"),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(2);
        handler.Requests[0].Uri.AbsolutePath.ShouldBe("/api/v1/user");
        RecordedHttpRequest request = handler.Requests[1];
        request.Uri.AbsolutePath.ShouldBe("/api/v1/version");
        request.AuthorizationScheme.ShouldBe("Bearer");
        request.AuthorizationParameter.ShouldBe(credential);
        request.UserAgent.ShouldBe(ForgejoProviderConstants.ProductHeader);
        request.Uri.AbsoluteUri.ShouldNotContain(credential, Case.Sensitive);
        request.Uri.Query.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{\"version\":42}")]
    [InlineData("[]")]
    public async Task ReadinessMapsMalformedVersionEvidenceWithoutThrowing(string responseBody)
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"id":7,"login":"forgejo-user"}"""),
            JsonResponse(HttpStatusCode.OK, responseBody));
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoReadinessResult result = await client.GetReadinessAsync(
            new ForgejoReadinessRequest(
                "tenant-a",
                "organization-a",
                "binding-a",
                ProviderCredentialMode.UserDelegatedReference,
                ForgejoProviderConstants.ApiSurfaceVersion,
                "16.0.3",
                "safe-target-a",
                "correlation-a"),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.MalformedResponse);
        handler.Requests.Count.ShouldBe(2);
        handler.Requests[0].Uri.AbsolutePath.ShouldBe("/api/v1/user");
        handler.Requests[1].Uri.AbsolutePath.ShouldBe("/api/v1/version");
    }

    [Fact]
    public async Task ObservationRequiresExactOkStatus()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(
                HttpStatusCode.Accepted,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.MalformedResponse);
        handler.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task WrongReturnedBranchNameFailsAsMissingBranch()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(
                HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
            JsonResponse(
                HttpStatusCode.OK,
                """{"name":"other","protected":true,"effective_branch_protection_name":"main"}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.MissingBranchOrPath);
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task WrongReturnedProtectionRuleFailsAsProtectionConflict()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(
                HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
            JsonResponse(
                HttpStatusCode.OK,
                """{"name":"main","protected":true,"effective_branch_protection_name":"main"}"""),
            JsonResponse(HttpStatusCode.OK, """{"rule_name":"other"}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.BranchProtectionConflict);
        handler.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task UnboundedProtectionRuleNameFailsBeforeProtectionRequest()
    {
        string unboundedProtectionName = new('x', 257);
        RecordingHttpMessageHandler handler = new(
            JsonResponse(
                HttpStatusCode.OK,
                """{"id":42,"name":"forgejo-repository","owner":{"login":"forgejo-owner"},"private":true,"internal":false,"default_branch":"main","permissions":{"pull":true,"admin":true}}"""),
            JsonResponse(
                HttpStatusCode.OK,
                JsonSerializer.Serialize(new
                {
                    name = "main",
                    @protected = true,
                    effective_branch_protection_name = unboundedProtectionName,
                })));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryBindingResult result = await client.ValidateRepositoryBindingAsync(
            BindingRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.BranchProtectionConflict);
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task InvalidExpectedCanonicalIdentityFailsBeforeCreateDispatch()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.Created, """{"id":42}"""));
        ForgejoHttpApiClient client = CreateClient(handler, synthesizeVersionPreflight: true);

        ForgejoRepositoryCreationResult result = await client.CreateRepositoryAsync(
            CreationRequest(Target(expectedCanonicalRepositoryId: "not-numeric")),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ValidationFailure);
        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task OperationStatusUsesVersionAndExactEscapedRefReads()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            JsonResponse(
                HttpStatusCode.OK,
                """[{"ref":"refs/heads/main","object":{"type":"commit","sha":"2222222222222222222222222222222222222222"}}]"""));
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoOperationStatusResult result = await client.GetOperationStatusAsync(
            OperationStatusRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.FailureCondition.ToString());
        result.Status.ShouldBe(ProviderOperationStatusKind.Confirmed);
        result.ObservedSha.ShouldBe("2222222222222222222222222222222222222222");
        handler.Requests.Select(static request => request.Uri.AbsoluteUri).ShouldBe(
        [
            "https://forgejo.example.test/api/v1/version",
            "https://forgejo.example.test/api/v1/repos/forgejo-owner/forgejo-repository/git/refs/heads%2Fmain",
        ]);
        handler.Requests.Select(static request => request.Method).ShouldAllBe(static method => method == HttpMethod.Get);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OperationStatusReturnsCanonicalObjectIdForLegacyUppercaseEvidence(bool intendedCommitMatches)
    {
        string expectedHead = new('a', 40);
        string intendedCommit = new('b', 40);
        string observedSha = intendedCommitMatches ? intendedCommit : expectedHead;
        ForgejoOperationStatusRequest existing = OperationStatusRequest();
        ForgejoOperationStatusRequest request = existing with
        {
            Target = existing.Target with { ExpectedHeadSha = expectedHead.ToUpperInvariant() },
            IntendedCommitSha = intendedCommit.ToUpperInvariant(),
        };
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new[]
            {
                new { @ref = request.Target.FullRef, @object = new { type = "commit", sha = observedSha.ToUpperInvariant() } },
            })));
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoOperationStatusResult result = await client.GetOperationStatusAsync(request, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue(result.FailureCondition.ToString());
        result.Status.ShouldBe(intendedCommitMatches ? ProviderOperationStatusKind.Confirmed : ProviderOperationStatusKind.NotApplied);
        result.ObservedSha.ShouldBe(observedSha);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "AuthenticationRequired")]
    [InlineData(HttpStatusCode.Forbidden, "PermissionInsufficient")]
    [InlineData(HttpStatusCode.TooManyRequests, "RateLimit")]
    [InlineData(HttpStatusCode.InternalServerError, "ServerUnavailable")]
    public async Task MissingStatusRefPreservesRepositoryObservationFailures(
        HttpStatusCode repositoryStatus,
        string expectedFailureName)
    {
        HttpResponseMessage repositoryResponse = new(repositoryStatus);
        if (repositoryStatus == HttpStatusCode.TooManyRequests)
        {
            repositoryResponse.Headers.TryAddWithoutValidation("Retry-After", "30");
        }
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            new HttpResponseMessage(HttpStatusCode.NotFound),
            repositoryResponse);
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoOperationStatusResult result = await client.GetOperationStatusAsync(
            OperationStatusRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(Enum.Parse<ForgejoApiFailureCondition>(expectedFailureName));
        result.RetryAfter.ShouldBe(repositoryStatus == HttpStatusCode.TooManyRequests
            ? TimeSpan.FromSeconds(30)
            : null);
        handler.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task MissingStatusRefWithVisibleRepositoryIsConflicting()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            new HttpResponseMessage(HttpStatusCode.NotFound),
            JsonResponse(HttpStatusCode.OK, """{"id":42,"name":"forgejo-repository"}"""));
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoOperationStatusResult result = await client.GetOperationStatusAsync(
            OperationStatusRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Status.ShouldBe(ProviderOperationStatusKind.Conflicting);
        handler.Requests.Count.ShouldBe(3);
    }

    [Theory]
    [InlineData(true, "ResponseLimitExceeded")]
    [InlineData(false, "MalformedResponse")]
    public async Task OperationStatusDistinguishesOversizedAndMalformedJson(
        bool oversized,
        string expectedFailureName)
    {
        HttpResponseMessage refResponse = oversized
            ? JsonResponse(HttpStatusCode.OK, "{\"padding\":\"" + new string('x', (256 * 1024) + 1) + "\"}")
            : JsonResponse(HttpStatusCode.OK, "not-json");
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            refResponse);
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoOperationStatusResult result = await client.GetOperationStatusAsync(
            OperationStatusRequest(),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(Enum.Parse<ForgejoApiFailureCondition>(expectedFailureName));
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task MissingStatusRefPreservesMalformedRepositoryObservation()
    {
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            new HttpResponseMessage(HttpStatusCode.NotFound),
            JsonResponse(HttpStatusCode.OK, "not-json"));
        ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoOperationStatusResult result = await client.GetOperationStatusAsync(
            OperationStatusRequest(),
            TestContext.Current.CancellationToken);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.MalformedResponse);
    }

    [Theory]
    [InlineData("version", false, "OperationTimedOut", true)]
    [InlineData("ref", false, "OperationTimedOut", true)]
    [InlineData("version", true, "ObservationCancelled", false)]
    [InlineData("ref", true, "ObservationCancelled", false)]
    public async Task OperationStatusDistinguishesTransportTimeoutFromCallerCancellationAsync(
        string failureStage,
        bool callerCancelled,
        string expectedCondition,
        bool expectedRetryable)
    {
        using CancellationTokenSource callerCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        Func<HttpResponseMessage> failureFactory = () =>
        {
            if (callerCancelled)
            {
                callerCancellation.Cancel();
                throw new OperationCanceledException("caller cancelled status observation", callerCancellation.Token);
            }

            throw new TaskCanceledException("simulated HttpClient timeout during status observation");
        };
        RecordingHttpMessageHandler handler = failureStage == "version"
            ? new RecordingHttpMessageHandler(failureFactory)
            : new RecordingHttpMessageHandler(
                JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
                failureFactory);
        await using ForgejoHttpApiClient client = CreateClient(handler);

        ForgejoOperationStatusResult result = await client.GetOperationStatusAsync(
            OperationStatusRequest(),
            callerCancellation.Token).ConfigureAwait(true);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(Enum.Parse<ForgejoApiFailureCondition>(expectedCondition));
        (ProviderFailureCategory category, _) = ForgejoFailureMapper.ToProviderOperationFailure(result.FailureCondition);
        category.IsRetryableByDefault().ShouldBe(expectedRetryable);
    }

    [Theory]
    [InlineData("stage")]
    [InlineData("commit")]
    [InlineData("status")]
    public async Task VersionRateLimitPreservesRetryAfterForEveryOperation(string operation)
    {
        HttpResponseMessage rateLimited = new(HttpStatusCode.TooManyRequests);
        rateLimited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
        RecordingHttpMessageHandler handler = new(rateLimited);
        ForgejoHttpApiClient client = CreateOperationClient(handler);

        (ForgejoApiFailureCondition Failure, TimeSpan? RetryAfter) outcome = operation switch
        {
            "stage" => await StageVersionFailureAsync(client).ConfigureAwait(true),
            "commit" => await CommitVersionFailureAsync(client).ConfigureAwait(true),
            _ => await StatusVersionFailureAsync(client).ConfigureAwait(true),
        };

        outcome.Failure.ShouldBe(ForgejoApiFailureCondition.RateLimit);
        outcome.RetryAfter.ShouldBe(TimeSpan.FromSeconds(30));
        handler.Requests.ShouldHaveSingleItem().Uri.AbsolutePath.ShouldBe("/api/v1/version");
    }

    [Fact]
    public async Task ReadAuthenticatedUserAndPreflightBodyCancellationReturnTypedFailuresWithoutEscaping()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        // 1. GetReadinessAsync: /api/v1/user body timeout returns retryable ServerUnavailable instead of escaping.
        HttpResponseMessage userTimedOut = new(HttpStatusCode.OK)
        {
            Content = new ForgejoThrowingHttpContent(new OperationCanceledException("transport body timeout")),
        };
        userTimedOut.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        RecordingHttpMessageHandler userHandler = new(userTimedOut);
        await using (ForgejoHttpApiClient userClient = CreateOperationClient(userHandler))
        {
            ForgejoReadinessResult readiness = await userClient.GetReadinessAsync(
                new("tenant-a", "organization-a", "binding-a", ProviderCredentialMode.UserDelegatedReference,
                    ForgejoProviderConstants.ApiSurfaceVersion, "16.0.3", "safe-target-a", "correlation-a"),
                token).ConfigureAwait(true);

            readiness.IsSuccess.ShouldBeFalse();
            readiness.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
            userHandler.Requests.Count.ShouldBe(1);
        }

        // 2. CreateRepositoryAsync: /api/v1/version preflight body timeout returns ServerUnavailable without POST.
        HttpResponseMessage preflightTimedOut = new(HttpStatusCode.OK)
        {
            Content = new ForgejoThrowingHttpContent(new OperationCanceledException("transport body timeout")),
        };
        preflightTimedOut.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        RecordingHttpMessageHandler createTimeoutHandler = new(preflightTimedOut);
        await using (ForgejoHttpApiClient createTimeoutClient = CreateOperationClient(createTimeoutHandler))
        {
            ForgejoRepositoryCreationResult created = await createTimeoutClient.CreateRepositoryAsync(
                CreationRequest(),
                token).ConfigureAwait(true);

            created.IsSuccess.ShouldBeFalse();
            created.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
            createTimeoutHandler.Requests.Count.ShouldBe(1);
        }

        // 3. CreateRepositoryAsync: caller cancellation during /api/v1/version body read returns CancellationBeforeDispatch.
        using CancellationTokenSource callerCancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        HttpResponseMessage preflightCallerCancelled = new(HttpStatusCode.OK)
        {
            Content = new ForgejoThrowingHttpContent(new OperationCanceledException("caller cancelled", callerCancel.Token)),
        };
        preflightCallerCancelled.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        RecordingHttpMessageHandler createCancelHandler = new((Func<HttpResponseMessage>)(() =>
        {
            callerCancel.Cancel();
            return preflightCallerCancelled;
        }));
        await using (ForgejoHttpApiClient createCancelClient = CreateOperationClient(createCancelHandler))
        {
            ForgejoRepositoryCreationResult created = await createCancelClient.CreateRepositoryAsync(
                CreationRequest(),
                callerCancel.Token).ConfigureAwait(true);

            created.IsSuccess.ShouldBeFalse();
            created.FailureCondition.ShouldBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
            createCancelHandler.Requests.Count.ShouldBe(1);
        }

        // 4. ValidateRepositoryBindingAsync: /api/v1/version preflight body timeout returns ServerUnavailable.
        HttpResponseMessage bindingTimedOut = new(HttpStatusCode.OK)
        {
            Content = new ForgejoThrowingHttpContent(new OperationCanceledException("transport body timeout")),
        };
        bindingTimedOut.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        RecordingHttpMessageHandler bindingHandler = new(bindingTimedOut);
        await using (ForgejoHttpApiClient bindingClient = CreateOperationClient(bindingHandler))
        {
            ForgejoRepositoryBindingResult binding = await bindingClient.ValidateRepositoryBindingAsync(
                BindingRequest(),
                token).ConfigureAwait(true);

            binding.IsSuccess.ShouldBeFalse();
            binding.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
            bindingHandler.Requests.Count.ShouldBe(1);
        }
    }

    [Theory]
    [InlineData("request", "ServerUnavailable")]
    [InlineData("timeout", "OperationTimedOut")]
    [InlineData("unexpected", "ServerUnavailable")]
    public async Task CommitAdvertisementTransportFailureIsTypedAsNoDispatch(
        string failureKind,
        string expectedCondition)
    {
        Exception failure = failureKind switch
        {
            "request" => new HttpRequestException("private advertisement transport failure"),
            "timeout" => new TaskCanceledException("private advertisement timeout"),
            _ => new InvalidOperationException("private advertisement failure"),
        };
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            failure);
        ForgejoHttpApiClient client = CreateOperationClient(handler);

        ForgejoCommitResult result = await client.CommitAsync(
            CommitOperationRequest(OperationStatusRequest().Target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.FailureCondition.ShouldBe(Enum.Parse<ForgejoApiFailureCondition>(expectedCondition));
        result.MutationDispatched.ShouldBeFalse();
        JsonSerializer.Serialize(result).ShouldNotContain("private", Case.Sensitive);
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task CommitAdvertisementResponseReadFailureIsTypedAsNoDispatch()
    {
        HttpResponseMessage advertisement = new(HttpStatusCode.OK)
        {
            Content = new ForgejoThrowingHttpContent(new IOException("private response read failure")),
        };
        advertisement.Content.Headers.ContentType = new MediaTypeHeaderValue(
            "application/x-git-upload-pack-advertisement");
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            advertisement);
        ForgejoHttpApiClient client = CreateOperationClient(handler);

        ForgejoCommitResult result = await client.CommitAsync(
            CommitOperationRequest(OperationStatusRequest().Target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ServerUnavailable);
        result.MutationDispatched.ShouldBeFalse();
        JsonSerializer.Serialize(result).ShouldNotContain("private", Case.Sensitive);
        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task CommitAdvertisementCallerCancellationIsTypedAsNoDispatch()
    {
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            (Func<HttpResponseMessage>)(() =>
            {
                cancellation.Cancel();
                throw new OperationCanceledException("private advertisement cancellation", cancellation.Token);
            }));
        ForgejoHttpApiClient client = CreateOperationClient(handler);

        ForgejoCommitResult result = await client.CommitAsync(
            CommitOperationRequest(OperationStatusRequest().Target),
            cancellation.Token).ConfigureAwait(true);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
        result.MutationDispatched.ShouldBeFalse();
        JsonSerializer.Serialize(result).ShouldNotContain("private", Case.Sensitive);
        handler.Requests.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdvertisementBodyCancellationReturnsObservationCancelledWithoutDispatch(bool commit)
    {
        ProviderGitOperationResolvedTarget target = OperationStatusRequest().Target;
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        HttpResponseMessage advertisement = new(HttpStatusCode.OK)
        {
            Content = new ForgejoThrowingHttpContent(
                new OperationCanceledException("private advertisement read cancellation", cancellation.Token)),
        };
        advertisement.Content.Headers.ContentType = new MediaTypeHeaderValue(
            "application/x-git-upload-pack-advertisement");
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            (Func<HttpResponseMessage>)(() =>
            {
                cancellation.Cancel();
                return advertisement;
            }));
        ForgejoHttpApiClient client = CreateOperationClient(handler);

        if (commit)
        {
            ForgejoCommitResult result = await client.CommitAsync(
                CommitOperationRequest(target),
                cancellation.Token).ConfigureAwait(true);

            result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ObservationCancelled);
            result.FailureCondition.ShouldNotBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
            result.MutationDispatched.ShouldBeFalse();
            JsonSerializer.Serialize(result).ShouldNotContain("private", Case.Sensitive);
        }
        else
        {
            ForgejoFileMutationResult result = await client.StageFileChangesAsync(
                FileMutationRequest(target),
                cancellation.Token).ConfigureAwait(true);

            result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ObservationCancelled);
            result.FailureCondition.ShouldNotBe(ForgejoApiFailureCondition.CancellationBeforeDispatch);
            JsonSerializer.Serialize(result).ShouldNotContain("private", Case.Sensitive);
        }

        handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task CommitReceiveAdvertisementRateLimitPreservesBoundedRetryAfter()
    {
        ProviderGitOperationResolvedTarget target = OperationStatusRequest().Target;
        HttpResponseMessage rateLimited = new(HttpStatusCode.TooManyRequests);
        rateLimited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            SmartHttpAdvertisementResponse("git-upload-pack", target, "object-format=sha1"),
            rateLimited);
        ForgejoHttpApiClient client = CreateOperationClient(handler);

        ForgejoCommitResult result = await client.CommitAsync(
            CommitOperationRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.RateLimit);
        result.RetryAfter.ShouldBe(TimeSpan.FromSeconds(30));
        result.MutationDispatched.ShouldBeFalse();
        handler.Requests.Count.ShouldBe(3);
    }

    [Theory]
    [InlineData(".", "forgejo-repository")]
    [InlineData("..", "forgejo-repository")]
    [InlineData("forgejo-owner", ".")]
    [InlineData("forgejo-owner", "..")]
    public async Task DotSegmentRepositoryTargetsFailBeforeBearerAuthenticatedAccess(string owner, string repository)
    {
        RecordingHttpMessageHandler handler = new();
        ForgejoHttpApiClient client = CreateOperationClient(handler);
        ProviderGitOperationResolvedTarget target = OperationStatusRequest().Target with
        {
            Owner = owner,
            RepositoryName = repository,
        };

        ForgejoFileMutationResult stage = await client.StageFileChangesAsync(
            FileMutationRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        ForgejoCommitResult commit = await client.CommitAsync(
            CommitOperationRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        ForgejoOperationStatusResult status = await client.GetOperationStatusAsync(
            OperationStatusRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        stage.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ValidationFailure);
        commit.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ValidationFailure);
        commit.MutationDispatched.ShouldBeFalse();
        status.FailureCondition.ShouldBe(ForgejoApiFailureCondition.ValidationFailure);
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommitCallerConfirmsTheIntendedCommitFromCanonicalizedRef(bool transportRejected)
    {
        const string intendedCommit = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        ProviderGitOperationResolvedTarget target = OperationStatusRequest().Target;
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""),
            JsonResponse(
                HttpStatusCode.OK,
                JsonSerializer.Serialize(new[]
                {
                    new { @ref = target.FullRef, @object = new { type = "commit", sha = intendedCommit.ToUpperInvariant() } },
                })));
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            CommitOperation = async (request, dispatchState, cancellationToken) =>
            {
                (await request.ValidateReservationAsync(cancellationToken).ConfigureAwait(false))
                    .ShouldBe(ForgejoReservationValidationStatus.Valid);
                (await request.RecordCreatedCommitAsync(intendedCommit).ConfigureAwait(false)).ShouldBeTrue();
                dispatchState.RecordCreatedCommit(intendedCommit);
                dispatchState.TryClaimMutationDispatch().ShouldBeTrue();
                return transportRejected
                    ? ForgejoCommitResult.Failure(
                        ForgejoApiFailureCondition.RemoteRejected,
                        observedCommitSha: intendedCommit.ToUpperInvariant(),
                        mutationDispatched: true)
                    : ForgejoCommitResult.Success(intendedCommit);
            },
        };
        await using ForgejoHttpApiClient client = CreateOperationClient(handler, hooks);

        ForgejoCommitResult result = await client.CommitAsync(
            CommitOperationRequest(target),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.IsSuccess.ShouldBeTrue(result.FailureCondition.ToString());
        result.CommitSha.ShouldBe(intendedCommit);
        result.MutationDispatched.ShouldBeTrue();
        handler.Requests.Select(static request => request.Uri.AbsolutePath).ShouldBe(
        [
            "/api/v1/version",
            "/api/v1/repos/forgejo-owner/forgejo-repository/git/refs/heads%2Fmain",
        ]);
    }

    [Theory]
    [InlineData("caller-cancelled", "CancellationBeforeDispatch")]
    [InlineData("timeout", "OperationTimedOut")]
    [InlineData("unexpected", "ServerUnavailable")]
    public async Task CommitTransportFailureBeforeReceivePackDispatchDoesNotReportAmbiguousMutationAsync(
        string failureKind,
        string expectedCondition)
    {
        ProviderGitOperationResolvedTarget target = OperationStatusRequest().Target;
        using CancellationTokenSource callerCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""));
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            CommitOperation = (_, _, _) =>
            {
                if (failureKind == "caller-cancelled")
                {
                    callerCancellation.Cancel();
                    throw new OperationCanceledException("cancelled before receive-pack dispatch", callerCancellation.Token);
                }

                if (failureKind == "timeout")
                {
                    throw new TaskCanceledException("timed out before receive-pack dispatch");
                }

                throw new InvalidOperationException("unexpected failure before receive-pack dispatch");
            },
        };
        await using ForgejoHttpApiClient client = CreateOperationClient(handler, hooks);

        ForgejoCommitResult result = await client.CommitAsync(
            CommitOperationRequest(target),
            callerCancellation.Token).ConfigureAwait(true);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(Enum.Parse<ForgejoApiFailureCondition>(expectedCondition));
        result.FailureCondition.ShouldNotBe(ForgejoApiFailureCondition.AmbiguousMutationResponse);
        result.MutationDispatched.ShouldBeFalse();
        handler.Requests.ShouldHaveSingleItem().Uri.AbsolutePath.ShouldBe("/api/v1/version");
    }

    [Theory]
    [InlineData("caller-cancelled")]
    [InlineData("timeout")]
    [InlineData("unexpected")]
    public async Task CommitTransportFailureAfterReceivePackDispatchReportsAmbiguousMutationAsync(string failureKind)
    {
        const string intendedCommit = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        ProviderGitOperationResolvedTarget target = OperationStatusRequest().Target;
        using CancellationTokenSource callerCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        RecordingHttpMessageHandler handler = new(
            JsonResponse(HttpStatusCode.OK, """{"version":"16.0.3"}"""));
        ForgejoSmartHttpGitTransportTestHooks hooks = new()
        {
            CommitOperation = (_, dispatchState, _) =>
            {
                dispatchState.RecordCreatedCommit(intendedCommit);
                dispatchState.TryClaimMutationDispatch().ShouldBeTrue();
                if (failureKind == "caller-cancelled")
                {
                    callerCancellation.Cancel();
                    throw new OperationCanceledException("cancelled after receive-pack dispatch", callerCancellation.Token);
                }

                if (failureKind == "timeout")
                {
                    throw new TaskCanceledException("timed out after receive-pack dispatch");
                }

                throw new InvalidOperationException("unexpected failure after receive-pack dispatch");
            },
        };
        await using ForgejoHttpApiClient client = CreateOperationClient(handler, hooks);

        ForgejoCommitResult result = await client.CommitAsync(
            CommitOperationRequest(target),
            callerCancellation.Token).ConfigureAwait(true);

        result.IsSuccess.ShouldBeFalse();
        result.FailureCondition.ShouldBe(ForgejoApiFailureCondition.AmbiguousMutationResponse);
        result.MutationDispatched.ShouldBeTrue();
        result.ObservedCommitSha.ShouldBe(intendedCommit);
        handler.Requests.ShouldHaveSingleItem().Uri.AbsolutePath.ShouldBe("/api/v1/version");
    }

    [Fact]
    public void RejectedReceivePackObservationConfirmsIntendedCommitBeforeConsideringConflict()
    {
        ProviderGitOperationResolvedTarget target = OperationStatusRequest().Target;
        const string intendedCommit = "2222222222222222222222222222222222222222";
        ForgejoCommitResult rejected = ForgejoCommitResult.Failure(
            ForgejoApiFailureCondition.RemoteRejected,
            observedCommitSha: intendedCommit,
            mutationDispatched: true);

        ForgejoCommitResult confirmed = ForgejoHttpApiClient.ReconcileRejectedCommit(
            rejected,
            target,
            (null, new ForgejoRefObservation(target.FullRef, "commit", intendedCommit), null));
        ForgejoCommitResult unchanged = ForgejoHttpApiClient.ReconcileRejectedCommit(
            rejected,
            target,
            (null, new ForgejoRefObservation(target.FullRef, "commit", target.ExpectedHeadSha), null));
        ForgejoCommitResult conflicting = ForgejoHttpApiClient.ReconcileRejectedCommit(
            rejected,
            target,
            (null, new ForgejoRefObservation(target.FullRef, "commit", new string('3', 40)), null));
        ForgejoCommitResult unavailable = ForgejoHttpApiClient.ReconcileRejectedCommit(
            rejected,
            target,
            (ForgejoApiFailureCondition.ServerUnavailable, null, null));

        confirmed.IsSuccess.ShouldBeTrue();
        confirmed.CommitSha.ShouldBe(intendedCommit);
        unchanged.ShouldBe(rejected);
        conflicting.FailureCondition.ShouldBe(ForgejoApiFailureCondition.RefHeadConflict);
        unavailable.FailureCondition.ShouldBe(ForgejoApiFailureCondition.AmbiguousMutationResponse);
        unavailable.MutationDispatched.ShouldBeTrue();
    }

    private static ForgejoHttpApiClient CreateClient(HttpMessageHandler handler, bool synthesizeVersionPreflight = false)
    {
        if (synthesizeVersionPreflight && handler is RecordingHttpMessageHandler recording)
        {
            recording.SynthesizedVersion = "16.0.3";
        }

        HttpClient httpClient = new(handler)
        {
            BaseAddress = new Uri("https://forgejo.example.test/"),
        };
        return new ForgejoHttpApiClient(httpClient, httpClient.BaseAddress);
    }

    private static ForgejoHttpApiClient CreateOperationClient(
        HttpMessageHandler handler,
        ForgejoSmartHttpGitTransportTestHooks? hooks = null)
    {
        HttpClient httpClient = new(handler)
        {
            BaseAddress = new Uri("https://forgejo.example.test/"),
        };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "operation-token");
        return new ForgejoHttpApiClient(httpClient, httpClient.BaseAddress, transportTestHooks: hooks);
    }

    private static async Task<(ForgejoApiFailureCondition Failure, TimeSpan? RetryAfter)> StageVersionFailureAsync(
        ForgejoHttpApiClient client)
    {
        ForgejoFileMutationResult result = await client.StageFileChangesAsync(
            FileMutationRequest(OperationStatusRequest().Target),
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return (result.FailureCondition, result.RetryAfter);
    }

    private static async Task<(ForgejoApiFailureCondition Failure, TimeSpan? RetryAfter)> CommitVersionFailureAsync(
        ForgejoHttpApiClient client)
    {
        ForgejoCommitResult result = await client.CommitAsync(
            CommitOperationRequest(OperationStatusRequest().Target),
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return (result.FailureCondition, result.RetryAfter);
    }

    private static async Task<(ForgejoApiFailureCondition Failure, TimeSpan? RetryAfter)> StatusVersionFailureAsync(
        ForgejoHttpApiClient client)
    {
        ForgejoOperationStatusResult result = await client.GetOperationStatusAsync(
            OperationStatusRequest(),
            TestContext.Current.CancellationToken).ConfigureAwait(false);
        return (result.FailureCondition, result.RetryAfter);
    }

    private static ForgejoFileMutationRequest FileMutationRequest(ProviderGitOperationResolvedTarget target)
        => new(
            target,
            OperationStatusRequest().Changes,
            "16.0.3",
            static _ => ValueTask.FromResult(ForgejoReservationValidationStatus.Valid));

    private static ForgejoCommitRequest CommitOperationRequest(ProviderGitOperationResolvedTarget target)
        => new(
            target,
            OperationStatusRequest().Changes,
            new string('b', 40),
            "commit",
            "16.0.3",
            static _ => ValueTask.FromResult(ForgejoReservationValidationStatus.Valid),
            static _ => ValueTask.FromResult(true));

    private static ForgejoOperationStatusRequest OperationStatusRequest(ProviderGitOperationResolvedTarget? target = null)
        => new(
            target ?? new ProviderGitOperationResolvedTarget(
                "forgejo-owner",
                "forgejo-repository",
                "heads/main",
                "1111111111111111111111111111111111111111"),
            "2222222222222222222222222222222222222222",
            [new ProviderResolvedFileChange(
                0,
                ProviderFileChangeKind.Add,
                "file.txt",
                "content"u8.ToArray(),
                ProviderFileContentType.RegularFile)],
            "commit",
            "16.0.3");

    private static ForgejoRepositoryCreationRequest CreationRequest(ProviderRepositoryResolvedTarget? target = null)
        => new(
            "tenant-a",
            "organization-a",
            "binding-a",
            "repository-binding-a",
            target ?? Target(),
            ProviderCredentialMode.UserDelegatedReference,
            ForgejoProviderConstants.ApiSurfaceVersion,
            "16.0.3",
            "safe-target-a",
            "correlation-a",
            "idempotency-a");

    private static ForgejoRepositoryBindingRequest BindingRequest(ProviderRepositoryResolvedTarget? target = null)
        => new(
            "tenant-a",
            "organization-a",
            "binding-a",
            "repository-binding-a",
            target ?? Target(),
            ProviderCredentialMode.UserDelegatedReference,
            ForgejoProviderConstants.ApiSurfaceVersion,
            "16.0.3",
            "safe-target-a",
            "correlation-a",
            "idempotency-a");

    private static ProviderRepositoryResolvedTarget Target(
        string? expectedCanonicalRepositoryId = null,
        bool equivalentExistingAuthorized = false,
        ProviderRepositoryRefKind refKind = ProviderRepositoryRefKind.Branch,
        string selectedRef = "main")
        => new(
            Owner: "forgejo-owner",
            RepositoryName: "forgejo-repository",
            Visibility: ProviderRepositoryVisibility.Private,
            DefaultBranch: "main",
            SelectedRef: selectedRef,
            RequireProtectedRef: true,
            RequireContentsPermission: true,
            RequireAdministrationPermission: true,
            ExpectedCanonicalRepositoryId: expectedCanonicalRepositoryId,
            EquivalentExistingAuthorized: equivalentExistingAuthorized,
            SelectedRefKind: refKind);

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string json)
        => new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage SmartHttpAdvertisementResponse(
        string service,
        ProviderGitOperationResolvedTarget target,
        string capabilities)
    {
        string serviceLine = $"# service={service}\n";
        string refLine = $"{target.ExpectedHeadSha} {target.FullRef}\0{capabilities}\n";
        ByteArrayContent content = new(Encoding.UTF8.GetBytes(
            $"{serviceLine.Length + 4:x4}{serviceLine}0000{refLine.Length + 4:x4}{refLine}0000"));
        content.Headers.ContentType = new MediaTypeHeaderValue($"application/x-{service}-advertisement");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private sealed record RecordedHttpRequest(
        HttpMethod Method,
        Uri Uri,
        string? Body,
        string? ContentType,
        string? AuthorizationScheme,
        string? AuthorizationParameter,
        string? UserAgent,
        Uri? AuthorizedOrigin);

    private sealed class RecordingHttpMessageHandler : HttpMessageHandler
    {
        private readonly Queue<object> _outcomes;

        public RecordingHttpMessageHandler(params object[] outcomes)
        {
            _outcomes = new Queue<object>(outcomes);
        }

        public List<RecordedHttpRequest> Requests { get; } = [];

        public string? SynthesizedVersion { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string? body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (SynthesizedVersion is not null
                && request.RequestUri?.AbsolutePath.EndsWith("/version", StringComparison.Ordinal) == true)
            {
                return JsonResponse(HttpStatusCode.OK, $"{{\"version\":\"{SynthesizedVersion}\"}}");
            }

            _ = request.Options.TryGetValue(ProviderDestinationHttpHandler.RequestOrigin, out Uri? authorizedOrigin);
            Requests.Add(new RecordedHttpRequest(
                request.Method,
                request.RequestUri.ShouldNotBeNull(),
                body,
                request.Content?.Headers.ContentType?.ToString(),
                request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                request.Headers.UserAgent.ToString(),
                authorizedOrigin));

            object outcome = _outcomes.Dequeue();
            return outcome switch
            {
                HttpResponseMessage response => response,
                Exception exception => throw exception,
                Func<HttpResponseMessage> responseFactory => responseFactory(),
                _ => throw new InvalidOperationException("Unsupported HTTP test outcome."),
            };
        }
    }
}

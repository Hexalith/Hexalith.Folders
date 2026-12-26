using System.Diagnostics;
using System.Text.Json;

using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Server.Provisioning;
using Hexalith.Folders.Testing.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests;

public sealed class FoldersDomainServiceRequestHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 18, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyAnActorTurnMaySupplyAclSequenceAndHandOffAuthorization(bool preAdmission)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), token);
        CapturingFolderPermissionEvidenceProvider permission = new();
        ScopedLayeredFolderAuthorizationResultAccessor accessor = new();
        using FoldersDomainAdmissionScope scope = new() { IsPreAdmission = preAdmission };
        if (!preAdmission) scope.OpenAmbientSlots();
        FoldersDomainAuthorizationAdmissionStage stage = new(CreateAuthorizer(store, permission),
            new TestTenantContextAccessor("tenant-a", "user-a"), new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"),
            new FolderCommandActionTokenMapper(), accessor, scope);
        DomainServiceRequest original = CreateRequest("tenant-a", "user-a");
        DomainServiceRequest request = original with
        {
            Command = original.Command with
            {
                AggregateId = "tenant-a",
                CommandType = FoldersServerModule.GrantOrganizationAclPrincipalCommandType,
            },
        };

        (await stage.EvaluateAsync(new(request), token)).IsAccepted.ShouldBeTrue();
        permission.LastRequest.ShouldNotBeNull().ActionToken.ShouldBe("manage_organization_acl");
        permission.HadActorSequence.ShouldBe(!preAdmission);
        (accessor.Current is not null).ShouldBe(!preAdmission);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyAnActorTurnMaySupplyFolderSequenceAndHandOffAuthorization(bool preAdmission)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), token);
        CapturingFolderPermissionEvidenceProvider permission = new();
        ScopedLayeredFolderAuthorizationResultAccessor accessor = new();
        using FoldersDomainAdmissionScope scope = new() { IsPreAdmission = preAdmission };
        if (!preAdmission) scope.OpenAmbientSlots();
        FoldersDomainAuthorizationAdmissionStage stage = new(CreateAuthorizer(store, permission),
            new TestTenantContextAccessor("tenant-a", "user-a"), new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"),
            new FolderCommandActionTokenMapper(), accessor, scope);
        DomainServiceRequest original = CreateRequest("tenant-a", "user-a");
        DomainServiceRequest request = original with
        {
            Command = original.Command with
            {
                AggregateId = "folder-a",
                CommandType = FoldersServerModule.ArchiveFolderCommandType,
            },
        };

        (await stage.EvaluateAsync(new(request), token)).IsAccepted.ShouldBeTrue();
        permission.LastRequest.ShouldNotBeNull().ActionToken.ShouldBe("archive_folder");
        permission.HadFolderActorSequence.ShouldBe(!preAdmission);
        (accessor.Current is not null).ShouldBe(!preAdmission);
    }

    [Fact]
    public async Task PreAdmissionReturns503WithSdkDenialHeaderWhenMutationsAreFrozen()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Provisioning:FreezeMutations"] = "true",
            })
            .Build();
        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton(configuration)
            .AddScoped<FoldersDomainAdmissionScope>()
            .BuildServiceProvider();
        using IServiceScope request = provider.CreateScope();
        DefaultHttpContext context = new() { RequestServices = request.ServiceProvider };
        bool nextCalled = false;

        await FoldersServerHostComposition.AuthorizeBeforeAdmissionAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        context.Response.ContentLength.ShouldBe(0);
        context.Response.Headers[CommandPreAdmissionAuthorizationContract.DenialHeaderName].ToString()
            .ShouldBe(CommandPreAdmissionAuthorizationContract.DenialHeaderValue);
    }

    [Theory]
    [InlineData(401, 401)]
    [InlineData(403, 403)]
    [InlineData(404, 404)]
    [InlineData(503, 503)]
    [InlineData(400, 403)]
    public async Task PreAdmissionDenialsReturnOnlyTheSdkMarkerAndBoundedStatus(int status, int expected)
    {
        using ServiceProvider provider = new ServiceCollection().AddScoped<FoldersDomainAdmissionScope>().BuildServiceProvider();
        using IServiceScope request = provider.CreateScope();
        DefaultHttpContext context = new() { RequestServices = request.ServiceProvider };
        FoldersDomainAdmissionScope scope = request.ServiceProvider.GetRequiredService<FoldersDomainAdmissionScope>();
        await FoldersServerHostComposition.AuthorizeBeforeAdmissionAsync(context, _ =>
        {
            scope.IsPreAdmission.ShouldBeTrue();
            throw new FoldersDomainAdmissionDeniedException(Results.Problem(statusCode: status));
        });

        scope.IsPreAdmission.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(expected);
        context.Response.ContentLength.ShouldBe(0);
        context.Response.Headers[CommandPreAdmissionAuthorizationContract.DenialHeaderName].ToString()
            .ShouldBe(CommandPreAdmissionAuthorizationContract.DenialHeaderValue);
        context.Response.Headers.ContainsKey(CommandPreAdmissionAuthorizationContract.DecisionHeaderName).ShouldBeFalse();
    }

    [Fact]
    public async Task NewProviderBindingUsesOrganizationGrantDespiteItsDedicatedActorId()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true,
            principals: ["user-a"]), TestContext.Current.CancellationToken);
        CapturingFolderPermissionEvidenceProvider permission = new();
        CountingDomainProcessor processor = new();
        TestTenantContextAccessor tenant = new("tenant-a", "user-a");
        FoldersDomainServiceRequestHandler handler = new([processor], CreateAuthorizer(store, permission),
            tenant, new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"),
            new FolderCommandActionTokenMapper(), new ScopedLayeredFolderAuthorizationResultAccessor());
        DomainServiceRequest original = CreateRequest("tenant-a", "user-a");
        DomainServiceRequest binding = original with
        {
            Command = original.Command with
            {
                AggregateId = ProviderBindingActorId.Create("binding-a"),
                CommandType = FoldersServerModule.ConfigureProviderBindingCommandType,
            },
        };

        (await handler.ProcessAsync(binding, TestContext.Current.CancellationToken))
            .ShouldBeOfType<Ok<DomainServiceWireResult>>();
        processor.ProcessCalls.ShouldBe(1);
        permission.LastRequest.ShouldNotBeNull();
        permission.LastRequest.OperationScope.ShouldBe("organization_baseline");
        permission.LastRequest.ActionToken.ShouldBe("configure_provider_binding");
    }

    [Theory]
    [InlineData("tenant-a")]
    [InlineData(FolderStreamName.ReservedOrganizationPermissionScope)]
    [InlineData(ProviderBindingActorId.Prefix + "reserved")]
    public async Task ArchiveCommandRejectsReservedActorBeforePermissionLookupAndReplay(string aggregateId)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), token);
        CapturingFolderPermissionEvidenceProvider permission = new();
        CountingDomainProcessor processor = new();
        FoldersDomainServiceRequestHandler handler = new([processor], CreateAuthorizer(store, permission),
            new TestTenantContextAccessor("tenant-a", "user-a"), new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"),
            new FolderCommandActionTokenMapper(), new ScopedLayeredFolderAuthorizationResultAccessor());
        DomainServiceRequest original = CreateRequest("tenant-a", "user-a");
        DomainServiceRequest archive = original with
        {
            Command = original.Command with { AggregateId = aggregateId, CommandType = FoldersServerModule.ArchiveFolderCommandType },
            CurrentState = JsonSerializer.SerializeToElement(new { events = "invalid-retained-events", currentSequence = 1 }),
        };

        ProblemHttpResult problem = SafeDenialProblem(await handler.ProcessAsync(archive, token));

        problem.StatusCode.ShouldBe(StatusCodes.Status403Forbidden);
        problem.ProblemDetails.Extensions["code"].ShouldBe(LayeredAuthorizationOutcomeCodes.AuthorizationEvidenceMalformed);
        problem.ProblemDetails.Extensions["retryable"].ShouldBe(false);
        permission.LastRequest.ShouldBeNull();
        processor.ProcessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task SafeDenialTransportMarksOnlyTheInvocationResponse()
    {
        DefaultHttpContext context = new();
        using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();
        context.RequestServices = services;
        AuthorizationDenialTransportResult result = new(Results.StatusCode(StatusCodes.Status404NotFound));

        await result.ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        context.Response.Headers[AuthorizationDenialTransportResult.HeaderName].ToString().ShouldBe("v1");
    }

    [Fact]
    public async Task ProcessShouldDenyWhenAuthoritativeTenantIsNotPresentInProjection()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler([], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);

        ProblemHttpResult problem = SafeDenialProblem(result);
        problem.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        problem.ProblemDetails.Extensions["code"].ShouldBe("safe_not_found");
        // Defense in depth: the deny response must not leak tenant or projection metadata.
        problem.ProblemDetails.Extensions.ShouldNotContainKey("tenantId");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("projectionWatermark");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("lastEventTimestamp");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("projectionAge");
    }

    [Fact]
    public async Task ProcessShouldRejectMutationWhenAuthenticatedTenantDiffersFromRequestBodyTenant()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler([], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(CreateRequest(commandTenantId: "tenant-b", userId: "user-a"), TestContext.Current.CancellationToken);

        ProblemHttpResult problem = SafeDenialProblem(result);
        problem.StatusCode.ShouldBe(StatusCodes.Status403Forbidden);
        problem.ProblemDetails.Extensions["code"].ShouldBe("claim_transform_denied");
    }

    [Fact]
    public async Task ProcessShouldDenyWhenAuthoritativeTenantIsMissing()
    {
        TestTenantContextAccessor tenantContext = new(authoritativeTenantId: null, principalId: "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler([], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);

        ProblemHttpResult problem = SafeDenialProblem(result);
        problem.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        problem.ProblemDetails.Extensions["code"].ShouldBe("authentication_denied");
    }

    [Fact]
    public async Task ProcessShouldReturn501WhenNoDomainProcessorIsRegistered()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler([], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);

        ProblemHttpResult problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status501NotImplemented);
    }

    [Fact]
    public async Task ProcessShouldNotInvokeDomainProcessorWhenFolderAclEvidenceDenies()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        CountingDomainProcessor processor = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(
            store,
            new FixedFolderPermissionEvidenceProvider(FolderPermissionEvidenceResult.FromStatus(
                FolderPermissionEvidenceStatus.Denied,
                "folder_watermark_v1")));
        FoldersDomainServiceRequestHandler handler = CreateHandler([processor], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);

        ProblemHttpResult problem = SafeDenialProblem(result);
        problem.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        problem.ProblemDetails.Extensions["code"].ShouldBe("folder_acl_denied");
        problem.ProblemDetails.Extensions["taskId"].ShouldBe("task-a");
        processor.ProcessCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("messageId")]
    [InlineData("correlationId")]
    [InlineData("aggregateId")]
    [InlineData("userId")]
    [InlineData("taskId")]
    public async Task ProcessShouldRejectMalformedEnvelopeBeforeDomainProcessor(string malformedField)
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        CountingDomainProcessor processor = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler([processor], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(
            CreateRequest("tenant-a", "user-a", malformedField: malformedField),
            TestContext.Current.CancellationToken);

        ProblemHttpResult problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        problem.ProblemDetails.Extensions["code"].ShouldBe("validation_error");
        processor.ProcessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task ProcessShouldAdmitCanonicalUppercaseUlidTaskIdAndOpaqueEnvelopeIdentifiers()
    {
        const string opaqueTaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        FolderCanonicalSegmentIdentifier.IsValid(opaqueTaskId).ShouldBeTrue();
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        CountingDomainProcessor processor = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler([processor], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(
            CreateRequest("tenant-a", "user-a", taskIdOverride: opaqueTaskId),
            TestContext.Current.CancellationToken);

        _ = result.ShouldBeOfType<Ok<DomainServiceWireResult>>();
        processor.ProcessCalls.ShouldBe(1);
    }

    [Fact]
    public async Task ProcessShouldRejectMissingTaskExtensionBeforeDomainProcessor()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        CountingDomainProcessor processor = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler([processor], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(
            CreateRequest("tenant-a", "user-a", includeTaskExtension: false),
            TestContext.Current.CancellationToken);

        ProblemHttpResult problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        problem.ProblemDetails.Extensions["code"].ShouldBe("validation_error");
        processor.ProcessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task ProcessShouldRejectMalformedEnvelopeBeforeUnsupportedCommandMapping()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = new(
            [],
            authorizer,
            tenantContext,
            new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"),
            new FolderCommandActionTokenMapper(new Dictionary<string, FolderCommandActionMapping>(StringComparer.Ordinal)),
            new ScopedLayeredFolderAuthorizationResultAccessor());

        IResult result = await handler.ProcessAsync(
            CreateRequest("tenant-a", "user-a", malformedField: "correlationId"),
            TestContext.Current.CancellationToken);

        ProblemHttpResult problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        problem.ProblemDetails.Extensions["code"].ShouldBe("validation_error");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("correlationId");
    }

    [Fact]
    public async Task ProcessShouldPreserveNoOpResultPayloadForReplayEvidence()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler(
            [new PayloadNoOpDomainProcessor("{\"status\":\"accepted\",\"idempotentReplay\":true}")],
            authorizer,
            tenantContext);

        IResult result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);

        Ok<DomainServiceWireResult> ok = result.ShouldBeOfType<Ok<DomainServiceWireResult>>();
        ok.Value.ShouldNotBeNull();
        ok.Value.IsRejection.ShouldBeFalse();
        ok.Value.Events.ShouldBeEmpty();
        ok.Value.ResultPayload.ShouldBe("{\"status\":\"accepted\",\"idempotentReplay\":true}");
    }

    [Fact]
    public async Task ProcessShouldReturn500WhenMultipleDomainProcessorsAreRegistered()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = CreateHandler(
            [new StubDomainProcessor(), new StubDomainProcessor()],
            authorizer,
            tenantContext);

        IResult result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);

        ProblemHttpResult problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public async Task ProcessShouldRejectUnmappedCommandTypeAsMalformedEvidence()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        FoldersDomainServiceRequestHandler handler = new(
            [],
            authorizer,
            tenantContext,
            new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"),
            new FolderCommandActionTokenMapper(new Dictionary<string, FolderCommandActionMapping>(StringComparer.Ordinal)),
            new ScopedLayeredFolderAuthorizationResultAccessor());

        IResult result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);

        ProblemHttpResult problem = SafeDenialProblem(result);
        problem.StatusCode.ShouldBe(StatusCodes.Status403Forbidden);
        problem.ProblemDetails.Extensions["code"].ShouldBe("authorization_evidence_malformed");
    }

    [Theory]
    [InlineData(FoldersServerModule.GrantOrganizationAclPrincipalCommandType)]
    [InlineData(FoldersServerModule.RevokeOrganizationAclPrincipalCommandType)]
    public async Task EmptyBaselineUsesSafeCurrentAuthorizationDenialInsteadOfRetryableOutage(string commandType)
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true,
            principals: ["user-a"]), TestContext.Current.CancellationToken);
        CountingDomainProcessor processor = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store,
            new FixedFolderPermissionEvidenceProvider(FolderPermissionEvidenceResult.FromStatus(
                FolderPermissionEvidenceStatus.NotFoundSafe, null)));
        FoldersDomainServiceRequestHandler handler = new([processor], authorizer,
            new TestTenantContextAccessor("tenant-a", "user-a"), new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"),
            new FolderCommandActionTokenMapper(), new ScopedLayeredFolderAuthorizationResultAccessor());
        DomainServiceRequest source = CreateRequest("tenant-a", "user-a");
        DomainServiceRequest request = source with
        {
            Command = source.Command with { AggregateId = "tenant-a", CommandType = commandType },
            CurrentState = new DomainServiceCurrentState(null, [], 0, 0),
        };
        ProblemHttpResult problem = SafeDenialProblem(await handler.ProcessAsync(request, TestContext.Current.CancellationToken));
        problem.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        problem.ProblemDetails.Extensions["code"].ShouldBe("safe_not_found");
        problem.ProblemDetails.Extensions["retryable"].ShouldBe(false);
        processor.ProcessCalls.ShouldBe(0);
    }

    [Fact]
    public async Task ProcessEntersSingleUseInitialScopeAndReauthorizesLiveWhileRespectingGuards()
    {
        TestTenantContextAccessor tenantContext = new("tenant-a", "user-a");
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]), TestContext.Current.CancellationToken);
        CountingFolderPermissionEvidenceProvider permissions = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store, permissions);
        AuthorizingProbeDomainProcessor processor = new(authorizer);
        FoldersDomainServiceRequestHandler handler = CreateHandler([processor], authorizer, tenantContext);

        IResult result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);

        result.ShouldBeOfType<Ok<DomainServiceWireResult>>();
        // Handler initial AuthorizeAsync = 1; processor initial AuthorizeAsync reuses scope (still 1);
        // processor ReauthorizeMutationAsync runs live = 2.
        permissions.Calls.ShouldBe(2);
        processor.InitialAllowed.ShouldBeTrue();
        processor.ReauthorizedAllowed.ShouldBeTrue();

        // Scope must be torn down after ProcessAsync returns.
        LayeredFolderAuthorizationResult postRequest = await authorizer.AuthorizeAsync(
            processor.LastContext!, TestContext.Current.CancellationToken);
        postRequest.IsAllowed.ShouldBeTrue();
        permissions.Calls.ShouldBe(3);

        // When PreauthorizedRequestContext is already active, ProcessInitialAuthorizationScope is not entered.
        PreauthorizedRequestContext.Begin(new PreauthorizedRequestState(
            "tenant-a", "user-a", "organization_baseline", "wm-pre", "tenant-a", "create_folder", "create_folder", null));
        try
        {
            bool sawScopeDuringPreauthorized = false;
            CapturingScopeProbeProcessor preauthProbe = new(() =>
                sawScopeDuringPreauthorized = ProcessInitialAuthorizationScope.TryConsume(processor.LastContext!, out _));
            FoldersDomainServiceRequestHandler preauthHandler = CreateHandler([preauthProbe], authorizer, tenantContext);
            IResult preauthResult = await preauthHandler.ProcessAsync(CreateRequest("tenant-a", "user-a"), TestContext.Current.CancellationToken);
            preauthResult.ShouldBeOfType<Ok<DomainServiceWireResult>>();
            sawScopeDuringPreauthorized.ShouldBeFalse();
        }
        finally
        {
            PreauthorizedRequestContext.End();
        }
    }

    [Fact]
    public async Task ProcessRoutesThroughEventStoreAdmissionStageAndDisposesAllScopesInReverseOrder()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        List<string> recordedStages = [];
        using ActivityListener listener = new()
        {
            ShouldListenTo = source => source.Name.Contains("folders", StringComparison.OrdinalIgnoreCase),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "eventstore.domain.admission.stage")
                {
                    recordedStages.Add(activity.GetTagItem("eventstore.admission.stage")?.ToString() ?? string.Empty);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        CountingDomainProcessor processor = new();
        ScopedLayeredFolderAuthorizationResultAccessor accessor = new();
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(CreateAuthorizer(store));
        services.AddSingleton<ITenantContextAccessor>(new TestTenantContextAccessor("tenant-a", "user-a"));
        services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"));
        services.AddSingleton<IFolderCommandActionTokenMapper>(new FolderCommandActionTokenMapper(
            new Dictionary<string, FolderCommandActionMapping>(StringComparer.Ordinal)
            {
                ["Hexalith.Folders.Commands.TestCommand"] = new("create_folder", FolderCommandOperationScopeKind.OrganizationBaseline),
            }));
        services.AddScoped<ILayeredFolderAuthorizationResultAccessor>(_ => accessor);
        services.AddScoped<FoldersDomainAdmissionScope>();
        services.AddEventStoreDomainAdmissionStage<FoldersDomainAuthorizationAdmissionStage>();
        services.AddSingleton(new EventStoreDomainDiagnostics(FoldersServerModule.DomainName));
        services.AddScoped<IDomainProcessor>(_ => processor);
        services.AddKeyedScoped<IDomainProcessor>(FoldersServerModule.DomainName, (_, _) => processor);
        services.AddScoped<FoldersDomainServiceRequestHandler>();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        FoldersDomainServiceRequestHandler handler = scope.ServiceProvider.GetRequiredService<FoldersDomainServiceRequestHandler>();

        IResult result = await handler.ProcessAsync(
            CreateRequest("tenant-a", "user-a"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        result.ShouldBeOfType<Ok<DomainServiceWireResult>>();
        processor.ProcessCalls.ShouldBe(1);
        recordedStages.ShouldBe([FoldersDomainAuthorizationAdmissionStage.StageName]);
        accessor.Current.ShouldBeNull();
    }

    [Fact]
    public async Task MidProcessorOrganizationAclDenialMapsToTransportResultAndTearsDownScopes()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        LayeredFolderAuthorizationResult midDenial = LayeredFolderAuthorizationResult.Denied(
            new LayeredFolderAuthorizationDecisionSnapshot(
                TerminalLayer: AuthorizationLayer.FolderAcl,
                OutcomeCode: LayeredAuthorizationOutcomeCodes.SafeNotFound,
                Retryable: false,
                FreshnessClass: "fresh",
                FreshnessWatermark: "wm-1",
                CorrelationId: "corr-1",
                TaskId: "task-a",
                ActorSafeIdentifier: "actor_present",
                OperationPolicyClass: "mutation",
                TimingBucket: "normal",
                DecidedAt: Now),
            [AuthorizationLayer.JwtValidation, AuthorizationLayer.FolderAcl]);

        ScopedLayeredFolderAuthorizationResultAccessor accessor = new();
        ThrowingAclDenialProcessor processor = new(midDenial);
        FoldersDomainServiceRequestHandler handler = new(
            [processor],
            CreateAuthorizer(store),
            new TestTenantContextAccessor("tenant-a", "user-a"),
            new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"),
            new FolderCommandActionTokenMapper(
                new Dictionary<string, FolderCommandActionMapping>(StringComparer.Ordinal)
                {
                    ["Hexalith.Folders.Commands.TestCommand"] = new("create_folder", FolderCommandOperationScopeKind.OrganizationBaseline),
                }),
            accessor);

        IResult result = await handler.ProcessAsync(
            CreateRequest("tenant-a", "user-a"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        ProblemHttpResult problem = SafeDenialProblem(result);
        problem.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        problem.ProblemDetails.Extensions["code"].ShouldBe(LayeredAuthorizationOutcomeCodes.SafeNotFound);
        accessor.Current.ShouldBeNull();
    }

    [Fact]
    public void AdmissionScopeDisposesTrackedScopesInExactReverseEntryOrderAndIsIdempotent()
    {
        List<string> teardownOrder = [];
        TrackingAuthorizationResultAccessor accessor = new(teardownOrder);
        LayeredFolderAuthorizationResult allowed = new(
            IsAllowed: true,
            new LayeredFolderAuthorizationDecisionSnapshot(
                TerminalLayer: AuthorizationLayer.DaprDenyByDefaultPolicy,
                OutcomeCode: LayeredAuthorizationOutcomeCodes.Allowed,
                Retryable: false,
                FreshnessClass: "fresh",
                FreshnessWatermark: "tenant-a:1",
                CorrelationId: "corr-1",
                TaskId: "task-a",
                ActorSafeIdentifier: "actor_present",
                OperationPolicyClass: "mutation",
                TimingBucket: "normal",
                DecidedAt: Now),
            AllowedContext: null,
            [AuthorizationLayer.JwtValidation]);

        FoldersDomainAdmissionScope scope = new();
        scope.EnterHumanAuthorityScope(new ActionDisposable(() => teardownOrder.Add("receipt")));
        scope.EnterActorSequenceScope(new ActionDisposable(() => teardownOrder.Add("actor_sequence")));
        scope.BeginAuthorizationResultScope(accessor, allowed);
        scope.EnterInitialAuthorizationScope(new ActionDisposable(() => teardownOrder.Add("initial_auth")));

        scope.Dispose();
        scope.Dispose();

        teardownOrder.ShouldBe(["initial_auth", "authorization_result", "actor_sequence", "receipt"]);
        accessor.Current.ShouldBeNull();
    }

    [Fact]
    public async Task FreezeMutationsAndProvisionFolderShortCircuitBeforeAdmissionStage()
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        IConfiguration frozenConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Provisioning:FreezeMutations"] = "true",
            })
            .Build();
        CountingAdmissionStage stage = new();
        ServiceCollection services = new();
        services.AddSingleton(frozenConfig);
        services.AddScoped<FoldersDomainAdmissionScope>();
        services.AddScoped<IDomainServiceAdmissionStage>(_ => stage);
        services.AddScoped<IDomainProcessor, CountingDomainProcessor>();
        services.AddKeyedScoped<IDomainProcessor, CountingDomainProcessor>(FoldersServerModule.DomainName);
        services.AddScoped<FoldersDomainServiceRequestHandler>();

        await using ServiceProvider frozenProvider = services.BuildServiceProvider();
        using IServiceScope frozenScope = frozenProvider.CreateScope();
        FoldersDomainServiceRequestHandler frozenHandler = frozenScope.ServiceProvider
            .GetRequiredService<FoldersDomainServiceRequestHandler>();

        IResult frozenResult = await frozenHandler.ProcessAsync(
            CreateRequest("tenant-a", "user-a"),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        AuthorizationDenialTransportResult transport = frozenResult.ShouldBeOfType<AuthorizationDenialTransportResult>();
        transport.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        stage.Calls.ShouldBe(0);

        // Unfrozen ProvisionFolder without provisioning service returns 404 before admission stage.
        ServiceCollection provisioningServices = new();
        provisioningServices.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        provisioningServices.AddScoped<FoldersDomainAdmissionScope>();
        provisioningServices.AddScoped<IDomainServiceAdmissionStage>(_ => stage);
        provisioningServices.AddScoped<IDomainProcessor, CountingDomainProcessor>();
        provisioningServices.AddKeyedScoped<IDomainProcessor, CountingDomainProcessor>(FoldersServerModule.DomainName);
        provisioningServices.AddScoped<FoldersDomainServiceRequestHandler>();

        await using ServiceProvider provisioningProvider = provisioningServices.BuildServiceProvider();
        using IServiceScope provisioningScope = provisioningProvider.CreateScope();
        FoldersDomainServiceRequestHandler provisioningHandler = provisioningScope.ServiceProvider
            .GetRequiredService<FoldersDomainServiceRequestHandler>();
        DomainServiceRequest baseRequest = CreateRequest("tenant-a", "user-a");
        DomainServiceRequest provisionRequest = baseRequest with
        {
            Command = baseRequest.Command with { CommandType = FolderProvisioningContract.CommandType },
        };

        IResult provisionResult = await provisioningHandler.ProcessAsync(
            provisionRequest,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        (provisionResult as IStatusCodeHttpResult)?.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        stage.Calls.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateCancellationAfterFinalizedResultRecoversWithoutHttpContextInDirectAndDiModes(bool useDi)
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        using CancellationTokenSource callback = new();
        FinalizingCancelingDomainProcessor processor = new(
            callback,
            new PayloadNoOpDomainResult("{\"status\":\"accepted\",\"finalized\":true}"));
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        TestTenantContextAccessor tenant = new("tenant-a", "user-a");

        IResult result;
        if (useDi)
        {
            ServiceCollection services = new();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddSingleton(authorizer);
            services.AddSingleton<ITenantContextAccessor>(tenant);
            services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor("tenant-a", "user-a"));
            services.AddSingleton<IFolderCommandActionTokenMapper>(new FolderCommandActionTokenMapper(
                new Dictionary<string, FolderCommandActionMapping>(StringComparer.Ordinal)
                {
                    ["Hexalith.Folders.Commands.TestCommand"] = new("create_folder", FolderCommandOperationScopeKind.OrganizationBaseline),
                }));
            services.AddScoped<ILayeredFolderAuthorizationResultAccessor, ScopedLayeredFolderAuthorizationResultAccessor>();
            services.AddScoped<FoldersDomainAdmissionScope>();
            services.AddEventStoreDomainAdmissionStage<FoldersDomainAuthorizationAdmissionStage>();
            services.AddScoped<IDomainProcessor>(_ => processor);
            services.AddKeyedScoped<IDomainProcessor>(FoldersServerModule.DomainName, (_, _) => processor);
            services.AddKeyedScoped<IAsyncDomainProcessor>(FoldersServerModule.DomainName, (_, _) => processor);
            services.AddScoped<FoldersDomainServiceRequestHandler>();

            await using ServiceProvider provider = services.BuildServiceProvider();
            using IServiceScope scope = provider.CreateScope();
            FoldersDomainServiceRequestHandler handler = scope.ServiceProvider.GetRequiredService<FoldersDomainServiceRequestHandler>();
            result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), callback.Token).ConfigureAwait(true);
        }
        else
        {
            FoldersDomainServiceRequestHandler handler = CreateHandler([processor], authorizer, tenant);
            result = await handler.ProcessAsync(CreateRequest("tenant-a", "user-a"), callback.Token).ConfigureAwait(true);
        }

        callback.IsCancellationRequested.ShouldBeTrue();
        Ok<DomainServiceWireResult> ok = result.ShouldBeOfType<Ok<DomainServiceWireResult>>();
        ok.Value.ShouldNotBeNull();
        ok.Value.ResultPayload.ShouldBe("{\"status\":\"accepted\",\"finalized\":true}");
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "   ")]
    [InlineData(false, "bad domain")]
    [InlineData(true, "")]
    [InlineData(true, "   ")]
    [InlineData(true, "bad domain")]
    public async Task BlankAndMalformedDomainReturnValidationErrorInDirectAndDiModes(bool useDi, string invalidDomain)
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        CountingDomainProcessor processor = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        TestTenantContextAccessor tenant = new("tenant-a", "user-a");
        DomainServiceRequest baseRequest = CreateRequest("tenant-a", "user-a");
        DomainServiceRequest request = baseRequest with
        {
            Command = baseRequest.Command with { Domain = invalidDomain },
        };

        IResult result = await InvokeHandlerAsync(useDi, processor, authorizer, tenant, request).ConfigureAwait(true);

        ProblemHttpResult problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        problem.ProblemDetails.Extensions["code"].ShouldBe("validation_error");
        processor.ProcessCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonFoldersDomainReturnsUnsupportedCommandTypeRejectionInDirectAndDiModes(bool useDi)
    {
        InMemoryFolderTenantAccessProjectionStore store = new();
        await store.SaveAsync(Projection("tenant-a", Now.AddMinutes(-1), enabled: true, principals: ["user-a"]),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        CountingDomainProcessor processor = new();
        LayeredFolderAuthorizationService authorizer = CreateAuthorizer(store);
        TestTenantContextAccessor tenant = new("tenant-a", "user-a");
        DomainServiceRequest baseRequest = CreateRequest("tenant-a", "user-a");
        DomainServiceRequest request = baseRequest with
        {
            Command = baseRequest.Command with { Domain = "other-domain" },
        };

        IResult result = await InvokeHandlerAsync(useDi, processor, authorizer, tenant, request).ConfigureAwait(true);

        Ok<DomainServiceWireResult> ok = result.ShouldBeOfType<Ok<DomainServiceWireResult>>();
        ok.Value.ShouldNotBeNull();
        ok.Value.IsRejection.ShouldBeTrue();
        DomainServiceWireEvent rejectionEvent = ok.Value.Events.ShouldHaveSingleItem();
        rejectionEvent.EventTypeName.ShouldBe(typeof(FolderCommandRejected).FullName);
        using JsonDocument payload = JsonDocument.Parse(rejectionEvent.Payload);
        payload.RootElement.GetProperty("Code").GetString().ShouldBe(FolderResultCode.UnsupportedCommandType.ToString());
        processor.ProcessCalls.ShouldBe(0);
    }

    [Fact]
    public void ActorSequenceAndInitialAuthSlotsGuardDoubleDisposeAndOutOfOrderDisposal()
    {
        // FolderActorSequenceScope: double-dispose and out-of-order dispose must not clobber newer scopes/slots.
        using (IDisposable folderSlot1 = FolderActorSequenceScope.OpenSlot())
        {
            IDisposable outerScope = FolderActorSequenceScope.Enter("tenant-a", "folder-a", 1);
            IDisposable innerScope = FolderActorSequenceScope.Enter("tenant-a", "folder-a", 2);

            // Disposing outer while inner owns the slot must leave inner intact.
            outerScope.Dispose();
            outerScope.Dispose();
            FolderActorSequenceScope.TryGet("tenant-a", "folder-a", out long currentFolderSeq).ShouldBeTrue();
            currentFolderSeq.ShouldBe(2);

            innerScope.Dispose();
            innerScope.Dispose();
            FolderActorSequenceScope.TryGet("tenant-a", "folder-a", out long restoredFolderSeq).ShouldBeTrue();
            restoredFolderSeq.ShouldBe(1);

            IDisposable folderSlot2 = FolderActorSequenceScope.OpenSlot();
            try
            {
                using IDisposable slot2Scope = FolderActorSequenceScope.Enter("tenant-a", "folder-b", 7);
                // Disposing folderSlot1 while folderSlot2 is active must not clobber folderSlot2.
                folderSlot1.Dispose();
                folderSlot1.Dispose();
                FolderActorSequenceScope.TryGet("tenant-a", "folder-b", out long slot2Seq).ShouldBeTrue();
                slot2Seq.ShouldBe(7);
            }
            finally
            {
                folderSlot2.Dispose();
                folderSlot2.Dispose();
            }
        }

        FolderActorSequenceScope.TryGet("tenant-a", "folder-a", out _).ShouldBeFalse();

        // OrganizationActorSequenceScope: same double-dispose and out-of-order ownership guards.
        using (IDisposable orgSlot1 = OrganizationActorSequenceScope.OpenSlot())
        {
            IDisposable outerScope = OrganizationActorSequenceScope.Enter("tenant-a", "tenant-a", 3);
            IDisposable innerScope = OrganizationActorSequenceScope.Enter("tenant-a", "tenant-a", 4);

            outerScope.Dispose();
            outerScope.Dispose();
            OrganizationActorSequenceScope.TryGet("tenant-a", "tenant-a", out long currentOrgSeq).ShouldBeTrue();
            currentOrgSeq.ShouldBe(4);

            innerScope.Dispose();
            innerScope.Dispose();
            OrganizationActorSequenceScope.TryGet("tenant-a", "tenant-a", out long restoredOrgSeq).ShouldBeTrue();
            restoredOrgSeq.ShouldBe(3);

            IDisposable orgSlot2 = OrganizationActorSequenceScope.OpenSlot();
            try
            {
                using IDisposable slot2Scope = OrganizationActorSequenceScope.Enter("tenant-b", "tenant-b", 9);
                orgSlot1.Dispose();
                orgSlot1.Dispose();
                OrganizationActorSequenceScope.TryGet("tenant-b", "tenant-b", out long slot2Seq).ShouldBeTrue();
                slot2Seq.ShouldBe(9);
            }
            finally
            {
                orgSlot2.Dispose();
                orgSlot2.Dispose();
            }
        }

        OrganizationActorSequenceScope.TryGet("tenant-a", "tenant-a", out _).ShouldBeFalse();

        // ProcessInitialAuthorizationScope: out-of-order SlotLease disposal must not clobber newer active slot.
        LayeredFolderAuthorizationContext authContext = new(
            "tenant-a",
            "user-a",
            "user-a",
            FolderCreationService.ActionToken,
            LayeredFolderOperationPolicy.Mutation(),
            EventStoreClaimTransformEvidence.Allowed("tenant-a", "user-a", [FolderCreationService.ActionToken]),
            "organization_baseline",
            "corr-slot",
            "task-slot",
            new Dictionary<string, string?>(StringComparer.Ordinal),
            new Dictionary<string, string?>(StringComparer.Ordinal));
        LayeredFolderAuthorizationResult authResult = new(
            IsAllowed: true,
            new LayeredFolderAuthorizationDecisionSnapshot(
                TerminalLayer: AuthorizationLayer.DaprDenyByDefaultPolicy,
                OutcomeCode: LayeredAuthorizationOutcomeCodes.Allowed,
                Retryable: false,
                FreshnessClass: "fresh",
                FreshnessWatermark: "tenant-a:1",
                CorrelationId: "corr-slot",
                TaskId: "task-slot",
                ActorSafeIdentifier: "actor_present",
                OperationPolicyClass: "mutation",
                TimingBucket: "normal",
                DecidedAt: Now),
            new LayeredFolderAuthorizationAllowedContext(
                "tenant-a",
                "user-a",
                FolderCreationService.ActionToken,
                "organization_baseline",
                "tenant-a:1",
                "folder_wm_1",
                "tenant-a",
                [AuthorizationLayer.JwtValidation]),
            [AuthorizationLayer.JwtValidation]);

        IDisposable initSlot1 = ProcessInitialAuthorizationScope.OpenSlot();
        IDisposable initSlot2 = ProcessInitialAuthorizationScope.OpenSlot();
        try
        {
            using IDisposable initScope = ProcessInitialAuthorizationScope.Enter(authContext, authResult);
            initSlot1.Dispose();
            initSlot1.Dispose();
            ProcessInitialAuthorizationScope.TryConsume(authContext, out LayeredFolderAuthorizationResult? consumed).ShouldBeTrue();
            consumed.ShouldBeSameAs(authResult);
        }
        finally
        {
            initSlot2.Dispose();
            initSlot2.Dispose();
        }
    }

    private static async Task<IResult> InvokeHandlerAsync(
        bool useDi,
        IDomainProcessor processor,
        LayeredFolderAuthorizationService authorizer,
        TestTenantContextAccessor tenant,
        DomainServiceRequest request)
    {
        if (!useDi)
        {
            FoldersDomainServiceRequestHandler directHandler = CreateHandler([processor], authorizer, tenant);
            return await directHandler.ProcessAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(authorizer);
        services.AddSingleton<ITenantContextAccessor>(tenant);
        services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(
            new TestClaimTransformEvidenceAccessor(tenant.AuthoritativeTenantId, tenant.PrincipalId));
        services.AddSingleton<IFolderCommandActionTokenMapper>(new FolderCommandActionTokenMapper(
            new Dictionary<string, FolderCommandActionMapping>(StringComparer.Ordinal)
            {
                ["Hexalith.Folders.Commands.TestCommand"] = new("create_folder", FolderCommandOperationScopeKind.OrganizationBaseline),
            }));
        services.AddScoped<ILayeredFolderAuthorizationResultAccessor, ScopedLayeredFolderAuthorizationResultAccessor>();
        services.AddScoped<FoldersDomainAdmissionScope>();
        services.AddEventStoreDomainAdmissionStage<FoldersDomainAuthorizationAdmissionStage>();
        services.AddScoped<IDomainProcessor>(_ => processor);
        services.AddKeyedScoped<IDomainProcessor>(FoldersServerModule.DomainName, (_, _) => processor);
        services.AddScoped<FoldersDomainServiceRequestHandler>();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        FoldersDomainServiceRequestHandler handler = scope.ServiceProvider.GetRequiredService<FoldersDomainServiceRequestHandler>();
        return await handler.ProcessAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    private sealed class FinalizingCancelingDomainProcessor(
        CancellationTokenSource callback,
        DomainResult finalizedResult) : IDomainProcessor, IAsyncDomainProcessor
    {
        public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
            => ProcessAsync(command, currentState, CancellationToken.None);

        public async Task<DomainResult> ProcessAsync(
            CommandEnvelope command,
            object? currentState,
            CancellationToken cancellationToken)
        {
            FoldersDomainAdmissionScope.RecordCurrentFinalizedResult(finalizedResult);
            await callback.CancelAsync().ConfigureAwait(false);
            return finalizedResult;
        }
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class TrackingAuthorizationResultAccessor(List<string> teardownOrder) : ILayeredFolderAuthorizationResultAccessor
    {
        public LayeredFolderAuthorizationResult? Current { get; private set; }

        public void BeginScope(LayeredFolderAuthorizationResult result) => Current = result;

        public void EndScope()
        {
            Current = null;
            teardownOrder.Add("authorization_result");
        }
    }

    private sealed class ThrowingAclDenialProcessor(LayeredFolderAuthorizationResult denial) : IDomainProcessor
    {
        public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
            => throw new OrganizationAclAuthorizationDeniedException(denial);
    }

    private sealed class CountingAdmissionStage : IDomainServiceAdmissionStage
    {
        public int Calls { get; private set; }

        public string Name => "counting.test";

        public Task<DomainServiceAdmissionResult> EvaluateAsync(
            DomainServiceAdmissionContext context,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(DomainServiceAdmissionResult.Accepted());
        }
    }

    private sealed class CountingFolderPermissionEvidenceProvider : IFolderPermissionEvidenceProvider
    {
        public int Calls { get; private set; }

        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(FolderPermissionEvidenceResult.Allowed($"wm-{Calls}", organizationId: "tenant-a"));
        }
    }

    private sealed class AuthorizingProbeDomainProcessor(LayeredFolderAuthorizationService authorizer) : IDomainProcessor, IAsyncDomainProcessor
    {
        public bool InitialAllowed { get; private set; }

        public bool ReauthorizedAllowed { get; private set; }

        public LayeredFolderAuthorizationContext? LastContext { get; private set; }

        public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
            => ProcessAsync(command, currentState, CancellationToken.None);

        public async Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState, CancellationToken cancellationToken)
        {
            LayeredFolderAuthorizationContext context = new(
                "tenant-a",
                "user-a",
                "user-a",
                FolderCreationService.ActionToken,
                LayeredFolderOperationPolicy.Mutation(),
                EventStoreClaimTransformEvidence.Allowed("tenant-a", "user-a", [FolderCreationService.ActionToken]),
                "organization_baseline",
                command.CorrelationId,
                "task-a",
                new Dictionary<string, string?>(StringComparer.Ordinal),
                new Dictionary<string, string?>(StringComparer.Ordinal));
            LastContext = context;
            LayeredFolderAuthorizationResult initial = await authorizer.AuthorizeAsync(context, cancellationToken).ConfigureAwait(false);
            InitialAllowed = initial.IsAllowed;
            LayeredFolderAuthorizationResult reauth = await authorizer.ReauthorizeMutationAsync(context, includeFolderAcl: true, cancellationToken).ConfigureAwait(false);
            ReauthorizedAllowed = reauth.IsAllowed;
            return DomainResult.NoOp();
        }
    }

    private sealed class CapturingScopeProbeProcessor(Action probe) : IDomainProcessor
    {
        public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
        {
            probe();
            return Task.FromResult(DomainResult.NoOp());
        }
    }

    private static ProblemHttpResult SafeDenialProblem(IResult result)
        => result.ShouldBeOfType<AuthorizationDenialTransportResult>()
            .InnerResult.ShouldBeOfType<ProblemHttpResult>();

    private static LayeredFolderAuthorizationService CreateAuthorizer(
        IFolderTenantAccessProjectionStore store,
        IFolderPermissionEvidenceProvider? folderPermissionEvidenceProvider = null)
        => new(
            new TenantAccessAuthorizer(store, new FixedUtcClock(Now), new TenantAccessOptions()),
            folderPermissionEvidenceProvider ?? new AllowingFolderPermissionEvidenceProvider(),
            new AllowingEventStoreAuthorizationValidator(),
            new ConfigurationDaprPolicyEvidenceProvider(new DaprPolicyEvidenceOptions()),
            new FixedUtcClock(Now));

    private static FoldersDomainServiceRequestHandler CreateHandler(
        IEnumerable<IDomainProcessor> processors,
        LayeredFolderAuthorizationService authorizer,
        TestTenantContextAccessor tenantContext)
    {
        Dictionary<string, FolderCommandActionMapping> mappings = new(StringComparer.Ordinal)
        {
            ["Hexalith.Folders.Commands.TestCommand"] = new("create_folder", FolderCommandOperationScopeKind.OrganizationBaseline),
        };
        return new FoldersDomainServiceRequestHandler(
            processors,
            authorizer,
            tenantContext,
            new TestClaimTransformEvidenceAccessor(tenantContext.AuthoritativeTenantId, tenantContext.PrincipalId),
            new FolderCommandActionTokenMapper(mappings),
            new ScopedLayeredFolderAuthorizationResultAccessor());
    }

    private static FolderTenantAccessProjection Projection(
        string tenantId,
        DateTimeOffset lastEventTimestamp,
        bool enabled,
        params string[] principals)
    {
        Dictionary<string, FolderTenantPrincipalEvidence> principalEvidence = principals.ToDictionary(
            static p => p,
            static p => new FolderTenantPrincipalEvidence(p, "Member"),
            StringComparer.Ordinal);

        return new FolderTenantAccessProjection
        {
            TenantId = tenantId,
            Enabled = enabled,
            Principals = principalEvidence,
            Watermark = 1,
            LastEventTimestamp = lastEventTimestamp,
            ProjectionWatermark = $"{tenantId}:1",
        };
    }

    private static DomainServiceRequest CreateRequest(
        string commandTenantId,
        string userId,
        bool includeTaskExtension = true,
        string? malformedField = null,
        string? taskIdOverride = null)
    {
        string messageId = malformedField == "messageId" ? "bad message" : "01j00000000000000000000001";
        string tenantId = commandTenantId;
        string aggregateId = malformedField == "aggregateId" ? "Agg-1" : "agg-1";
        string correlationId = malformedField == "correlationId" ? "corr secret" : "corr-1";
        string envelopeUserId = malformedField == "userId" ? "user secret" : userId;
        string taskId = taskIdOverride ?? (malformedField == "taskId" ? "task secret" : "task-a");
        Dictionary<string, string>? extensions = includeTaskExtension
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["taskId"] = taskId,
            }
            : null;

        return new(
            new CommandEnvelope(
                MessageId: messageId,
                TenantId: tenantId,
                Domain: FoldersServerModule.DomainName,
                AggregateId: aggregateId,
                CommandType: "Hexalith.Folders.Commands.TestCommand",
                Payload: [0x01],
                CorrelationId: correlationId,
                CausationId: null,
                UserId: envelopeUserId,
                Extensions: extensions),
            CurrentState: null);
    }

    private sealed class StubDomainProcessor : IDomainProcessor
    {
        public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
            => Task.FromResult(DomainResult.NoOp());
    }

    private sealed class CountingDomainProcessor : IDomainProcessor
    {
        public int ProcessCalls { get; private set; }

        public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
        {
            ProcessCalls++;
            return Task.FromResult(DomainResult.NoOp());
        }
    }

    private sealed class PayloadNoOpDomainProcessor(string resultPayload) : IDomainProcessor
    {
        public Task<DomainResult> ProcessAsync(CommandEnvelope command, object? currentState)
            => Task.FromResult<DomainResult>(new PayloadNoOpDomainResult(resultPayload));
    }

    private sealed record PayloadNoOpDomainResult(string Payload) : DomainResult(Array.Empty<IEventPayload>())
    {
        public override string? ResultPayload => Payload;
    }

    private sealed class AllowingFolderPermissionEvidenceProvider : IFolderPermissionEvidenceProvider
    {
        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(FolderPermissionEvidenceResult.Allowed("folder_watermark_v1"));
    }

    private sealed class FixedFolderPermissionEvidenceProvider(FolderPermissionEvidenceResult result) : IFolderPermissionEvidenceProvider
    {
        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(result);
    }

    private sealed class CapturingFolderPermissionEvidenceProvider : IFolderPermissionEvidenceProvider
    {
        public bool HadActorSequence { get; private set; }

        public bool HadFolderActorSequence { get; private set; }

        public FolderPermissionEvidenceRequest? LastRequest { get; private set; }

        public Task<FolderPermissionEvidenceResult> GetEvidenceAsync(
            FolderPermissionEvidenceRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            HadActorSequence = OrganizationActorSequenceScope.TryGet("tenant-a", "tenant-a", out _);
            HadFolderActorSequence = FolderActorSequenceScope.TryGet("tenant-a", "folder-a", out _);
            return Task.FromResult(FolderPermissionEvidenceResult.Allowed("organization_watermark_v1"));
        }
    }
}

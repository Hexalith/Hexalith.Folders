using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.Folders.Aggregates.Folder;
using Hexalith.Folders.Aggregates.Organization;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Projections.TenantAccess;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Testing.Authentication;
using Hexalith.Folders.Testing.Repositories;
using Hexalith.Folders.Testing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Server.Tests;

/// <summary>
/// Verifies DI composition and no-touch tenant-denial behavior for <see cref="OrganizationAclTenantGate"/>
/// on the real <c>/process</c> organization ACL command path.
/// </summary>
public sealed class OrganizationAclTenantGateProcessTests
{
    /// <summary>Checks that a seeded ACL and a replay key remain confined to the same stream.</summary>
    [Fact]
    public void SeededAclAndFingerprintsShouldStayWithinTheirTenant()
    {
        RecordingOrganizationAclRepository repository = InitializedRepository();
        repository.RecordIdempotency("tenant-a", "tenant-a", "key", "fingerprint");

        repository.Load(OrganizationStreamName.Create("tenant-a", "tenant-a")).IsInitialized.ShouldBeTrue();
        repository.Load(OrganizationStreamName.Create("tenant-b", "tenant-a")).IsInitialized.ShouldBeFalse();
        repository.TryGetIdempotencyFingerprint("tenant-a", "tenant-a", "key", out string? fingerprint).ShouldBeTrue();
        fingerprint.ShouldBe("fingerprint");
        repository.TryGetIdempotencyFingerprint("tenant-b", "tenant-a", "key", out _).ShouldBeFalse();
    }

    /// <summary>
    /// Verifies that production host composition registers <see cref="OrganizationAclTenantGate"/>
    /// as a scoped service that resolves cleanly under scope and build validation.
    /// </summary>
    [Fact]
    public void ProductionHostCompositionShouldResolveScopedOrganizationAclTenantGate()
    {
        WebApplicationBuilder builder = FoldersProductionTestHost.CreateBuilder();
        using WebApplication app = builder.Build();

        using IServiceScope scopeA = app.Services.CreateScope();
        using IServiceScope scopeB = app.Services.CreateScope();

        OrganizationAclTenantGate gateA1 = scopeA.ServiceProvider.GetRequiredService<OrganizationAclTenantGate>();
        OrganizationAclTenantGate gateA2 = scopeA.ServiceProvider.GetRequiredService<OrganizationAclTenantGate>();
        OrganizationAclTenantGate gateB = scopeB.ServiceProvider.GetRequiredService<OrganizationAclTenantGate>();

        gateA1.ShouldBeSameAs(gateA2);
        gateA1.ShouldNotBeSameAs(gateB);
    }

    /// <summary>
    /// Verifies that tenant-denial and projection-failure outcomes on <c>/process</c> reject before
    /// touching <see cref="IOrganizationAclRepository"/>.
    /// </summary>
    /// <param name="commandType">The organization ACL command type under test.</param>
    /// <param name="failure">The tenant projection failure mode.</param>
    [Theory]
    [InlineData(FoldersServerModule.InitializeOrganizationAclBaselineCommandType, "disabled")]
    [InlineData(FoldersServerModule.InitializeOrganizationAclBaselineCommandType, "membership")]
    [InlineData(FoldersServerModule.InitializeOrganizationAclBaselineCommandType, "stale")]
    [InlineData(FoldersServerModule.GrantOrganizationAclPrincipalCommandType, "disabled")]
    [InlineData(FoldersServerModule.GrantOrganizationAclPrincipalCommandType, "membership")]
    [InlineData(FoldersServerModule.RevokeOrganizationAclPrincipalCommandType, "disabled")]
    public async Task ProcessRouteTenantDenialShouldNeverTouchOrganizationAclRepository(
        string commandType,
        string failure)
    {
        RecordingOrganizationAclRepository repository = InitializedRepository();
        await using WebApplication app = CreateApp(
            new ChangingTenantAccessProjectionStore(failure, failureRead: 1),
            repository);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
            CommandEnvelope envelope = CreateCommand(commandType, tenantId: "tenant-a", aggregateId: "tenant-a");

            using HttpResponseMessage response = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(envelope, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            response.StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.ServiceUnavailable);
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            repository.IdempotencyLookups.ShouldBe(0);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Verifies that cross-tenant envelope mismatches and aggregate-id mismatches on <c>/process</c>
    /// never touch <see cref="IOrganizationAclRepository"/>.
    /// </summary>
    /// <param name="commandType">The organization ACL command type under test.</param>
    /// <param name="envelopeTenantId">The envelope tenant identifier.</param>
    /// <param name="aggregateId">The envelope aggregate identifier.</param>
    [Theory]
    [InlineData(FoldersServerModule.InitializeOrganizationAclBaselineCommandType, "tenant-b", "tenant-b")]
    [InlineData(FoldersServerModule.GrantOrganizationAclPrincipalCommandType, "tenant-b", "tenant-b")]
    [InlineData(FoldersServerModule.RevokeOrganizationAclPrincipalCommandType, "tenant-b", "tenant-b")]
    [InlineData(FoldersServerModule.InitializeOrganizationAclBaselineCommandType, "tenant-a", "tenant-b")]
    [InlineData(FoldersServerModule.GrantOrganizationAclPrincipalCommandType, "tenant-a", "tenant-b")]
    [InlineData(FoldersServerModule.RevokeOrganizationAclPrincipalCommandType, "tenant-a", "tenant-b")]
    public async Task ProcessRouteTenantOrAggregateMismatchShouldNeverTouchOrganizationAclRepository(
        string commandType,
        string envelopeTenantId,
        string aggregateId)
    {
        RecordingOrganizationAclRepository repository = InitializedRepository();
        await using WebApplication app = CreateApp(
            new ChangingTenantAccessProjectionStore("valid", failureRead: 99),
            repository);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
            CommandEnvelope envelope = CreateCommand(commandType, tenantId: envelopeTenantId, aggregateId: aggregateId);

            using HttpResponseMessage response = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(envelope, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            repository.IdempotencyLookups.ShouldBe(0);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Verifies that direct <see cref="FolderDomainProcessor"/> invocations with missing allowed context,
    /// tenant mismatch, or aggregate-id mismatch reject with <see cref="FolderResultCode.TenantMismatch"/>
    /// and never touch <see cref="IOrganizationAclRepository"/>.
    /// </summary>
    /// <param name="scenario">The direct denial scenario.</param>
    [Theory]
    [InlineData("missing_allowed_context")]
    [InlineData("tenant_mismatch")]
    [InlineData("aggregate_id_mismatch")]
    public async Task DirectDomainProcessorDenialsShouldRejectWithoutTouchingRepository(string scenario)
    {
        RecordingOrganizationAclRepository repository = InitializedRepository();
        await using WebApplication app = CreateApp(
            new ChangingTenantAccessProjectionStore("valid", failureRead: 99),
            repository);
        using IServiceScope scope = app.Services.CreateScope();
        FolderDomainProcessor processor = scope.ServiceProvider
            .GetServices<IDomainProcessor>()
            .OfType<FolderDomainProcessor>()
            .Single();
        ILayeredFolderAuthorizationResultAccessor accessor = scope.ServiceProvider
            .GetRequiredService<ILayeredFolderAuthorizationResultAccessor>();

        CommandEnvelope envelope = scenario switch
        {
            "missing_allowed_context" => CreateCommand(FoldersServerModule.GrantOrganizationAclPrincipalCommandType, "tenant-a", "tenant-a"),
            "tenant_mismatch" => CreateCommand(FoldersServerModule.GrantOrganizationAclPrincipalCommandType, "tenant-b", "tenant-b"),
            "aggregate_id_mismatch" => CreateCommand(FoldersServerModule.GrantOrganizationAclPrincipalCommandType, "tenant-a", "tenant-b"),
            _ => throw new InvalidOperationException($"Unknown scenario: {scenario}"),
        };

        bool scopeStarted = false;
        if (scenario != "missing_allowed_context")
        {
            accessor.BeginScope(CreateAllowedAuthorization("tenant-a", "user-a"));
            scopeStarted = true;
        }

        try
        {
            DomainResult result = await processor.ProcessAsync(envelope, currentState: null).ConfigureAwait(true);

            result.IsRejection.ShouldBeTrue();
            FolderCommandRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>();
            rejection.Code.ShouldBe(nameof(FolderResultCode.TenantMismatch));
            repository.StreamNamesConstructed.ShouldBe(0);
            repository.StreamsLoaded.ShouldBe(0);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
            repository.IdempotencyLookups.ShouldBe(0);
        }
        finally
        {
            if (scopeStarted)
            {
                accessor.EndScope();
            }
        }
    }

    /// <summary>
    /// Verifies that when <see cref="LayeredFolderAuthorizationService.ReauthorizeOrganizationAclMutationAsync"/>
    /// denies after aggregate evaluation, <c>/process</c> denies the request and never calls
    /// <see cref="IOrganizationAclRepository.AppendIfFingerprintAbsent"/>.
    /// </summary>
    [Fact]
    public async Task ProcessRouteDeniedReauthorizationShouldNeverCallAppendIfFingerprintAbsent()
    {
        RecordingOrganizationAclRepository repository = InitializedRepository();
        ChangingOrganizationAclPermissionEvidenceProvider evidence = new();
        await using WebApplication app = CreateApp(
            new ChangingTenantAccessProjectionStore("valid", failureRead: 99),
            repository,
            evidence);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
            CommandEnvelope envelope = CreateCommand(
                FoldersServerModule.GrantOrganizationAclPrincipalCommandType,
                tenantId: "tenant-a",
                aggregateId: "tenant-a");

            using HttpResponseMessage response = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(envelope, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            evidence.Reads.ShouldBe(2);
            repository.StreamNamesConstructed.ShouldBe(1);
            repository.StreamsLoaded.ShouldBe(1);
            repository.AppendsAttempted.ShouldBe(0);
            repository.EventsAppended.ShouldBe(0);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Verifies that mutating an uninitialized organization baseline rejects with
    /// <see cref="FolderResultCode.FolderAclDenied"/> without appending, and that
    /// <see cref="OrganizationAclAppendOutcome.FingerprintMatched"/> and
    /// <see cref="OrganizationAclAppendOutcome.FingerprintConflict"/> map cleanly through the gate.
    /// </summary>
    [Fact]
    public async Task ProcessRoutePreservesUninitializedGuardAndAppendIdempotencyOutcomesThroughGate()
    {
        RecordingOrganizationAclRepository uninitializedRepo = new();
        await using (WebApplication app = CreateApp(
            new ChangingTenantAccessProjectionStore("valid", failureRead: 99),
            uninitializedRepo))
        {
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            try
            {
                using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
                CommandEnvelope grant = CreateCommand(
                    FoldersServerModule.GrantOrganizationAclPrincipalCommandType,
                    tenantId: "tenant-a",
                    aggregateId: "tenant-a");

                using HttpResponseMessage response = await client.PostAsJsonAsync(
                    FoldersServerModule.ProcessRoute,
                    new DomainServiceRequest(grant, CurrentState: null),
                    TestContext.Current.CancellationToken).ConfigureAwait(true);

                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                    TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                wire.IsRejection.ShouldBeTrue();
                JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                    .GetProperty("Code").GetString().ShouldBe(nameof(FolderResultCode.FolderAclDenied));
                uninitializedRepo.StreamsLoaded.ShouldBe(1);
                uninitializedRepo.AppendsAttempted.ShouldBe(0);
            }
            finally
            {
                await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            }
        }

        RecordingOrganizationAclRepository raceRepo = InitializedRepository();
        await using (WebApplication app = CreateApp(
            new ChangingTenantAccessProjectionStore("valid", failureRead: 99),
            raceRepo))
        {
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            try
            {
                using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
                CommandEnvelope grant = CreateCommand(
                    FoldersServerModule.GrantOrganizationAclPrincipalCommandType,
                    tenantId: "tenant-a",
                    aggregateId: "tenant-a");

                raceRepo.ForcedAppendOutcome = OrganizationAclAppendOutcome.FingerprintMatched;
                using (HttpResponseMessage replayResponse = await client.PostAsJsonAsync(
                    FoldersServerModule.ProcessRoute,
                    new DomainServiceRequest(grant, CurrentState: null),
                    TestContext.Current.CancellationToken).ConfigureAwait(true))
                {
                    replayResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
                    DomainServiceWireResult wire = (await replayResponse.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                        TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                    wire.IsRejection.ShouldBeFalse();
                    wire.Events.ShouldBeEmpty();
                    using JsonDocument doc = JsonDocument.Parse(wire.ResultPayload.ShouldNotBeNull());
                    doc.RootElement.GetProperty("idempotentReplay").GetBoolean().ShouldBeTrue();
                }

                raceRepo.ForcedAppendOutcome = OrganizationAclAppendOutcome.FingerprintConflict;
                using (HttpResponseMessage conflictResponse = await client.PostAsJsonAsync(
                    FoldersServerModule.ProcessRoute,
                    new DomainServiceRequest(grant, CurrentState: null),
                    TestContext.Current.CancellationToken).ConfigureAwait(true))
                {
                    conflictResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
                    DomainServiceWireResult wire = (await conflictResponse.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                        TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                    wire.IsRejection.ShouldBeTrue();
                    JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                        .GetProperty("Code").GetString().ShouldBe(nameof(FolderResultCode.IdempotencyConflict));
                }

                raceRepo.AppendsAttempted.ShouldBe(2);
                raceRepo.EventsAppended.ShouldBe(0);
            }
            finally
            {
                await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="FolderDomainProcessor.MapOrganizationAclResultCode"/> preserves distinct
    /// <see cref="FolderResultCode.ReplayConflict"/>, <see cref="FolderResultCode.DisabledTenant"/>, and
    /// <see cref="FolderResultCode.UnknownTenant"/> codes and aligns with <see cref="FolderCanonicalErrorMapper.ForDomain"/>.
    /// </summary>
    /// <param name="sourceCode">The organization ACL result code.</param>
    /// <param name="expectedFolderCode">The expected mapped <see cref="FolderResultCode"/>.</param>
    /// <param name="expectedStatusCode">The expected Domain HTTP status code.</param>
    /// <param name="expectedCategory">The expected canonical error category.</param>
    /// <param name="expectedRetryable">Whether the canonical error is retryable.</param>
    /// <param name="expectedClientAction">The expected canonical client action.</param>
    [Theory]
    [InlineData(OrganizationAclResultCode.ReplayConflict, FolderResultCode.ReplayConflict, StatusCodes.Status409Conflict, "repository_conflict", false, "no_action")]
    [InlineData(OrganizationAclResultCode.IdempotencyConflict, FolderResultCode.IdempotencyConflict, StatusCodes.Status409Conflict, "idempotency_conflict", false, "no_action")]
    [InlineData(OrganizationAclResultCode.DisabledTenant, FolderResultCode.DisabledTenant, StatusCodes.Status403Forbidden, "tenant_access_denied", false, "no_action")]
    [InlineData(OrganizationAclResultCode.UnknownTenant, FolderResultCode.UnknownTenant, StatusCodes.Status403Forbidden, "tenant_access_denied", false, "no_action")]
    [InlineData(OrganizationAclResultCode.TenantAccessDenied, FolderResultCode.TenantAccessDenied, StatusCodes.Status403Forbidden, "tenant_access_denied", false, "no_action")]
    [InlineData(OrganizationAclResultCode.MissingEntry, FolderResultCode.MissingEntry, StatusCodes.Status404NotFound, "not_found", false, "no_action")]
    [InlineData(OrganizationAclResultCode.DuplicateEntry, FolderResultCode.DuplicateEntry, StatusCodes.Status409Conflict, "duplicate_binding", false, "no_action")]
    [InlineData(OrganizationAclResultCode.UnsupportedAction, FolderResultCode.UnsupportedAction, StatusCodes.Status403Forbidden, "unsupported_command_type", false, "no_action")]
    [InlineData(OrganizationAclResultCode.InvalidPrincipal, FolderResultCode.InvalidPrincipal, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationAclResultCode.StaleProjection, FolderResultCode.StaleProjection, StatusCodes.Status503ServiceUnavailable, "projection_stale", true, "retry")]
    [InlineData(OrganizationAclResultCode.UnavailableProjection, FolderResultCode.UnavailableProjection, StatusCodes.Status503ServiceUnavailable, "projection_unavailable", true, "retry")]
    [InlineData(OrganizationAclResultCode.TenantMismatch, FolderResultCode.TenantMismatch, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationAclResultCode.MissingAuthoritativeTenant, FolderResultCode.MissingAuthoritativeTenant, StatusCodes.Status401Unauthorized, "authentication_failure", false, "no_action")]
    [InlineData(OrganizationAclResultCode.MalformedEvidence, FolderResultCode.MalformedEvidence, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationAclResultCode.InvalidOrganization, FolderResultCode.ValidationFailed, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationAclResultCode.InvalidTenant, FolderResultCode.InvalidTenant, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    [InlineData(OrganizationAclResultCode.ReservedTenant, FolderResultCode.ReservedTenant, StatusCodes.Status400BadRequest, "validation_error", false, "no_action")]
    public void MapOrganizationAclResultCodeShouldPreserveDistinctResultCodes(
        OrganizationAclResultCode sourceCode,
        FolderResultCode expectedFolderCode,
        int expectedStatusCode,
        string expectedCategory,
        bool expectedRetryable,
        string expectedClientAction)
    {
        FolderResultCode mapped = FolderDomainProcessor.MapOrganizationAclResultCode(sourceCode);
        mapped.ShouldBe(expectedFolderCode);

        (int statusCode, string category, bool retryable, string clientAction) =
            FolderCanonicalErrorMapper.ForDomain(mapped);
        statusCode.ShouldBe(expectedStatusCode);
        category.ShouldBe(expectedCategory);
        retryable.ShouldBe(expectedRetryable);
        clientAction.ShouldBe(expectedClientAction);
    }

    /// <summary>
    /// Verifies that an unrecognized <see cref="OrganizationAclResultCode"/> falls back to
    /// <see cref="FolderResultCode.ValidationFailed"/> and stamps
    /// <see cref="FolderDomainProcessor.UnknownOrganizationAclResultCodeTag"/> on the active
    /// <see cref="Activity"/>, whereas explicit codes do not stamp the unknown-code tag.
    /// </summary>
    [Fact]
    public void MapOrganizationAclResultCodeShouldTagUnknownResultCodeOnCurrentActivity()
    {
        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            FolderDomainProcessor.MapOrganizationAclResultCode(OrganizationAclResultCode.InvalidTenant)
                .ShouldBe(FolderResultCode.InvalidTenant);
            FolderDomainProcessor.MapOrganizationAclResultCode(OrganizationAclResultCode.ReservedTenant)
                .ShouldBe(FolderResultCode.ReservedTenant);
            FolderDomainProcessor.MapOrganizationAclResultCode(OrganizationAclResultCode.InvalidOrganization)
                .ShouldBe(FolderResultCode.ValidationFailed);
            activity.GetTagItem(FolderDomainProcessor.UnknownOrganizationAclResultCodeTag).ShouldBeNull();

            OrganizationAclResultCode unknownCode = (OrganizationAclResultCode)9999;
            FolderDomainProcessor.MapOrganizationAclResultCode(unknownCode)
                .ShouldBe(FolderResultCode.ValidationFailed);
            activity.GetTagItem(FolderDomainProcessor.UnknownOrganizationAclResultCodeTag).ShouldBe("9999");
        }
    }

    /// <summary>
    /// Verifies that <see cref="FolderDomainProcessor.RejectOrganizationAcl"/> emits a
    /// <see cref="FolderCommandRejected"/> event and OpenTelemetry <c>hexalith.folders.rejection.result_code</c>
    /// tag carrying the distinct <see cref="FolderResultCode"/> string for <see cref="OrganizationAclResultCode.ReplayConflict"/>,
    /// <see cref="OrganizationAclResultCode.DisabledTenant"/>, <see cref="OrganizationAclResultCode.UnknownTenant"/>,
    /// <see cref="OrganizationAclResultCode.IdempotencyConflict"/>, and <see cref="OrganizationAclResultCode.TenantAccessDenied"/>.
    /// </summary>
    /// <param name="sourceCode">The organization ACL rejection code.</param>
    /// <param name="expectedFolderCode">The expected distinct <see cref="FolderResultCode"/>.</param>
    /// <param name="expectedStatusCode">The expected HTTP status code from <see cref="FolderCanonicalErrorMapper.ForDomain"/>.</param>
    /// <param name="expectedCategory">The expected canonical category from <see cref="FolderCanonicalErrorMapper.ForDomain"/>.</param>
    [Theory]
    [InlineData(OrganizationAclResultCode.ReplayConflict, FolderResultCode.ReplayConflict, StatusCodes.Status409Conflict, "repository_conflict")]
    [InlineData(OrganizationAclResultCode.IdempotencyConflict, FolderResultCode.IdempotencyConflict, StatusCodes.Status409Conflict, "idempotency_conflict")]
    [InlineData(OrganizationAclResultCode.DisabledTenant, FolderResultCode.DisabledTenant, StatusCodes.Status403Forbidden, "tenant_access_denied")]
    [InlineData(OrganizationAclResultCode.UnknownTenant, FolderResultCode.UnknownTenant, StatusCodes.Status403Forbidden, "tenant_access_denied")]
    [InlineData(OrganizationAclResultCode.TenantAccessDenied, FolderResultCode.TenantAccessDenied, StatusCodes.Status403Forbidden, "tenant_access_denied")]
    public void RejectOrganizationAclShouldEmitDistinctFolderCommandRejectedCodeAndOtelTag(
        OrganizationAclResultCode sourceCode,
        FolderResultCode expectedFolderCode,
        int expectedStatusCode,
        string expectedCategory)
    {
        CommandEnvelope envelope = CreateCommand(
            FoldersServerModule.GrantOrganizationAclPrincipalCommandType,
            tenantId: "tenant-a",
            aggregateId: "tenant-a");

        (ActivitySource source, ActivityListener listener, Activity activity) = StartIsolatedActivity();
        using (source)
        using (listener)
        using (activity)
        {
            DomainResult result = FolderDomainProcessor.RejectOrganizationAcl(envelope, sourceCode);

            result.IsRejection.ShouldBeTrue();
            FolderCommandRejected rejection = result.Events.ShouldHaveSingleItem().ShouldBeOfType<FolderCommandRejected>();
            rejection.Code.ShouldBe(expectedFolderCode.ToString());
            rejection.CommandType.ShouldBe(envelope.CommandType);
            rejection.CorrelationId.ShouldBe(envelope.CorrelationId);
            rejection.TaskId.ShouldBe("task-a");
            rejection.IdempotencyKey.ShouldBe(envelope.MessageId);
            activity.GetTagItem("hexalith.folders.rejection.result_code").ShouldBe(expectedFolderCode.ToString());
        }

        (int statusCode, string category, bool retryable, string clientAction) =
            FolderCanonicalErrorMapper.ForDomain(expectedFolderCode);
        statusCode.ShouldBe(expectedStatusCode);
        category.ShouldBe(expectedCategory);
        retryable.ShouldBeFalse();
        clientAction.ShouldBe("no_action");
    }

    /// <summary>
    /// Verifies on the real <c>/process</c> HTTP pipeline that organization ACL rejections emit their
    /// exact <see cref="FolderCommandRejected.Code"/> and <c>hexalith.folders.rejection.result_code</c>
    /// OpenTelemetry tag, keeping <see cref="OrganizationAclAppendOutcome.FingerprintConflict"/> mapped to
    /// <see cref="FolderResultCode.IdempotencyConflict"/> (distinct from <see cref="FolderResultCode.ReplayConflict"/>).
    /// </summary>
    [Fact]
    public async Task ProcessRouteOrganizationAclRejectionsShouldEmitExpectedWireCodeAndOtelTag()
    {
        List<object?> observedTags = [];
        RecordingOrganizationAclRepository repository = InitializedRepository();
        string sourceName = $"Hexalith.Folders.Server.Tests.OrganizationAclProcess.{Guid.NewGuid():N}";
        using ActivitySource source = new(sourceName);
        using ActivityListener listener = new()
        {
            ShouldListenTo = candidate => string.Equals(candidate.Name, sourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);

        await using WebApplication app = CreateApp(
            new ChangingTenantAccessProjectionStore("valid", failureRead: 99),
            repository,
            configurePipeline: webApp => webApp.Use(async (_, next) =>
            {
                using Activity? requestActivity = source.StartActivity("organization-acl-process-test");
                await next().ConfigureAwait(false);
                observedTags.Add(requestActivity?.GetTagItem("hexalith.folders.rejection.result_code"));
            }));
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };

            repository.ForcedAppendOutcome = OrganizationAclAppendOutcome.FingerprintConflict;
            CommandEnvelope grantConflict = CreateCommand(
                FoldersServerModule.GrantOrganizationAclPrincipalCommandType,
                tenantId: "tenant-a",
                aggregateId: "tenant-a");
            using (HttpResponseMessage response = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(grantConflict, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true))
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                    TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                wire.IsRejection.ShouldBeTrue();
                string? code = JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                    .GetProperty("Code").GetString();
                code.ShouldBe(nameof(FolderResultCode.IdempotencyConflict));
                code.ShouldNotBe(nameof(FolderResultCode.ReplayConflict));
            }

            repository.ForcedAppendOutcome = null;
            CommandEnvelope duplicateBaseline = CreateCommand(
                FoldersServerModule.InitializeOrganizationAclBaselineCommandType,
                tenantId: "tenant-a",
                aggregateId: "tenant-a") with
            {
                MessageId = "message-duplicate-baseline",
            };
            using (HttpResponseMessage response = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(duplicateBaseline, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true))
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                    TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                wire.IsRejection.ShouldBeTrue();
                JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                    .GetProperty("Code").GetString().ShouldBe(nameof(FolderResultCode.DuplicateEntry));
            }

            CommandEnvelope missingRevoke = new(
                "message-missing-revoke",
                "tenant-a",
                FoldersServerModule.DomainName,
                "tenant-a",
                FoldersServerModule.RevokeOrganizationAclPrincipalCommandType,
                JsonSerializer.SerializeToUtf8Bytes(new
                {
                    operations = new[]
                    {
                        new
                        {
                            principalKind = "User",
                            principalId = "user-a",
                            action = "bind_repository",
                        },
                    },
                }),
                "correlation-a",
                null,
                "user-a",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["taskId"] = "task-a" });
            using (HttpResponseMessage response = await client.PostAsJsonAsync(
                FoldersServerModule.ProcessRoute,
                new DomainServiceRequest(missingRevoke, CurrentState: null),
                TestContext.Current.CancellationToken).ConfigureAwait(true))
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                DomainServiceWireResult wire = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                    TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
                wire.IsRejection.ShouldBeTrue();
                JsonSerializer.Deserialize<JsonElement>(wire.Events.ShouldHaveSingleItem().Payload)
                    .GetProperty("Code").GetString().ShouldBe(nameof(FolderResultCode.MissingEntry));
            }

            observedTags.ShouldBe(
            [
                nameof(FolderResultCode.IdempotencyConflict),
                nameof(FolderResultCode.DuplicateEntry),
                nameof(FolderResultCode.MissingEntry),
            ]);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }

    private static (ActivitySource Source, ActivityListener Listener, Activity Activity) StartIsolatedActivity()
    {
        string sourceName = $"Hexalith.Folders.Server.Tests.OrganizationAclRejection.{Guid.NewGuid():N}";
        ActivitySource source = new(sourceName);
        ActivityListener listener = new()
        {
            ShouldListenTo = candidate => string.Equals(candidate.Name, sourceName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        try
        {
            Activity activity = source.StartActivity("organization-acl-rejection-test").ShouldNotBeNull();
            return (source, listener, activity);
        }
        catch
        {
            listener.Dispose();
            source.Dispose();
            throw;
        }
    }

    private static WebApplication CreateApp(
        IFolderTenantAccessProjectionStore tenants,
        RecordingOrganizationAclRepository repository,
        IFolderPermissionEvidenceProvider? evidence = null,
        Action<WebApplication>? configurePipeline = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.Configuration["urls"] = "http://127.0.0.1:0";
        builder.Services.AddFoldersServerTestDefaults();
        builder.Services.AddFoldersServer();
        builder.Services.AddInMemoryFolderRepository();
        builder.Services.RemoveAll<ITenantContextAccessor>();
        builder.Services.AddSingleton<ITenantContextAccessor>(new TestTenantContextAccessor("tenant-a", "user-a"));
        builder.Services.RemoveAll<IEventStoreClaimTransformEvidenceAccessor>();
        builder.Services.AddSingleton<IEventStoreClaimTransformEvidenceAccessor>(new TestClaimTransformEvidenceAccessor("tenant-a", "user-a", requireIdentity: false, validateActionToken: false));
        builder.Services.RemoveAll<IFolderTenantAccessProjectionStore>();
        builder.Services.AddSingleton(tenants);
        builder.Services.RemoveAll<IEventStoreAuthorizationValidator>();
        builder.Services.AddSingleton<IEventStoreAuthorizationValidator, AllowingEventStoreAuthorizationValidator>();
        if (evidence is null)
        {
            InMemoryEffectivePermissionsReadModel permissions = new();
            permissions.Save(new EffectivePermissionsReadModelSnapshot(
                "tenant-a",
                "tenant-a",
                "organization_baseline",
                EffectivePermissionsFolderLifecycleState.Active,
                [new(EffectivePermissionEvidenceSource.OrganizationBaselineGrant,
                    EffectivePermissionPrincipal.User("user-a"), "manage_organization_acl", 1, DateTimeOffset.UtcNow)],
                new("read_your_writes", DateTimeOffset.UtcNow, "2", false, null),
                true,
                null));
            builder.Services.RemoveAll<IEffectivePermissionsReadModel>();
            builder.Services.AddSingleton<IEffectivePermissionsReadModel>(permissions);
        }
        else
        {
            builder.Services.RemoveAll<IFolderPermissionEvidenceProvider>();
            builder.Services.AddSingleton(evidence);
        }

        builder.Services.RemoveAll<IOrganizationAclRepository>();
        builder.Services.AddSingleton<IOrganizationAclRepository>(repository);
        builder.Services.AddOrganizationAclTenantGate();

        WebApplication app = builder.Build();
        configurePipeline?.Invoke(app);
        app.MapFoldersServerEndpoints();
        return app;
    }

    private static RecordingOrganizationAclRepository InitializedRepository()
    {
        RecordingOrganizationAclRepository repository = new();
        repository.Seed(OrganizationStreamName.Create("tenant-a", "tenant-a"), InitializedState());
        return repository;
    }

    private static OrganizationState InitializedState()
        => OrganizationState.Empty.Apply(
        [
            new OrganizationAclBaselineInitialized(
                "tenant-a",
                "tenant-a",
                "correlation-old",
                "task-old",
                "key-old",
                "fingerprint-old"),
            new OrganizationAclPrincipalGranted(
                "tenant-a",
                "tenant-a",
                OrganizationAclPrincipalKind.User,
                "user-a",
                "create_folder",
                "correlation-old",
                "task-old",
                "key-old",
                "fingerprint-old"),
        ]);

    private static CommandEnvelope CreateCommand(string commandType, string tenantId, string aggregateId)
        => new(
            "message-gate-test",
            tenantId,
            FoldersServerModule.DomainName,
            aggregateId,
            commandType,
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                operations = new[]
                {
                    new
                    {
                        principalKind = "User",
                        principalId = "user-a",
                        action = commandType == FoldersServerModule.RevokeOrganizationAclPrincipalCommandType
                            ? "create_folder"
                            : "bind_repository",
                    },
                },
            }),
            "correlation-a",
            null,
            "user-a",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["taskId"] = "task-a" });

    private static LayeredFolderAuthorizationResult CreateAllowedAuthorization(string tenantId, string principalId)
    {
        AuthorizationLayer[] layers =
        [
            AuthorizationLayer.JwtValidation,
            AuthorizationLayer.EventStoreClaimTransform,
            AuthorizationLayer.TenantAccessFreshness,
            AuthorizationLayer.FolderAcl,
            AuthorizationLayer.EventStoreValidator,
            AuthorizationLayer.DaprDenyByDefaultPolicy,
        ];

        return new(
            IsAllowed: true,
            new LayeredFolderAuthorizationDecisionSnapshot(
                TerminalLayer: AuthorizationLayer.DaprDenyByDefaultPolicy,
                OutcomeCode: LayeredAuthorizationOutcomeCodes.Allowed,
                Retryable: false,
                FreshnessClass: "fresh",
                FreshnessWatermark: $"{tenantId}:1",
                CorrelationId: "correlation-a",
                TaskId: "task-a",
                ActorSafeIdentifier: principalId,
                OperationPolicyClass: "mutation",
                TimingBucket: "fast",
                DecidedAt: DateTimeOffset.UtcNow),
            new LayeredFolderAuthorizationAllowedContext(
                AuthoritativeTenantId: tenantId,
                ActorSafeIdentifier: principalId,
                ActionToken: "manage_organization_acl",
                OperationScope: FolderStreamName.ReservedOrganizationPermissionScope,
                CorrelationId: "correlation-a",
                TaskId: "task-a",
                FreshnessWatermark: $"{tenantId}:1",
                PolicyLayers: layers)
            {
                OrganizationId = tenantId,
                PrincipalId = principalId,
            },
            layers);
    }
}

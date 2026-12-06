using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService;
using Hexalith.Folders.Authorization;
using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Server.Authorization;
using Hexalith.Folders.Server.Provisioning;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hexalith.Folders.Server;

/// <summary>
/// Handles <c>POST /process</c> callbacks by delegating pre-commit admission and processor
/// dispatch to EventStore's <see cref="DomainServiceRequestRouter"/> while preserving Folders'
/// bounded Problem Details transport, freeze/provisioning guards, and deterministic scope teardown.
/// </summary>
public sealed class FoldersDomainServiceRequestHandler
{
    private readonly IServiceProvider? _serviceProvider;
    private readonly FoldersDomainAdmissionScope _admissionScope;
    private readonly FoldersDomainAuthorizationAdmissionStage? _directAdmissionStage;
    private readonly IEnumerable<IDomainProcessor> _processors;
    private readonly IConfiguration? _configuration;

    /// <summary>Initializes a new instance for dependency-injected server hosts.</summary>
    /// <param name="serviceProvider">The scoped request service provider.</param>
    /// <param name="admissionScope">The scoped admission teardown tracker.</param>
    /// <param name="processors">The registered domain processors.</param>
    /// <param name="configuration">Optional host configuration.</param>
    [ActivatorUtilitiesConstructor]
    public FoldersDomainServiceRequestHandler(
        IServiceProvider serviceProvider,
        FoldersDomainAdmissionScope admissionScope,
        IEnumerable<IDomainProcessor> processors,
        IConfiguration? configuration = null)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _admissionScope = admissionScope ?? throw new ArgumentNullException(nameof(admissionScope));
        _processors = processors ?? throw new ArgumentNullException(nameof(processors));
        _configuration = configuration;
    }

    /// <summary>Initializes a new instance for direct unit-test construction using the identical router pipeline.</summary>
    /// <param name="processors">The domain processor(s) supplied to the handler.</param>
    /// <param name="authorizer">The layered folder authorization service.</param>
    /// <param name="tenantContext">The authoritative tenant context accessor.</param>
    /// <param name="claimTransformEvidenceAccessor">The claim-transform evidence accessor.</param>
    /// <param name="actionTokenMapper">The command action-token mapper.</param>
    /// <param name="authorizationResultAccessor">The scoped authorization-result accessor.</param>
    /// <param name="humanReceiptVerifier">Optional human authority receipt verifier.</param>
    /// <param name="configuration">Optional host configuration.</param>
    internal FoldersDomainServiceRequestHandler(
        IEnumerable<IDomainProcessor> processors,
        LayeredFolderAuthorizationService authorizer,
        ITenantContextAccessor tenantContext,
        IEventStoreClaimTransformEvidenceAccessor claimTransformEvidenceAccessor,
        IFolderCommandActionTokenMapper actionTokenMapper,
        ILayeredFolderAuthorizationResultAccessor authorizationResultAccessor,
        HumanAuthorityReceiptVerifier? humanReceiptVerifier = null,
        IConfiguration? configuration = null)
    {
        _processors = processors ?? throw new ArgumentNullException(nameof(processors));
        _admissionScope = new FoldersDomainAdmissionScope();
        _directAdmissionStage = new FoldersDomainAuthorizationAdmissionStage(
            authorizer,
            tenantContext,
            claimTransformEvidenceAccessor,
            actionTokenMapper,
            authorizationResultAccessor,
            _admissionScope,
            humanReceiptVerifier);
        _configuration = configuration;
    }

    /// <summary>Processes a domain service command request through EventStore admission and routing.</summary>
    /// <param name="request">The incoming domain service request.</param>
    /// <param name="cancellationToken">The request cancellation token.</param>
    /// <returns>The HTTP result for the callback.</returns>
    public Task<IResult> ProcessAsync(DomainServiceRequest request, CancellationToken cancellationToken = default)
        => ProcessAsync(request, provisioning: null, cancellationToken);

    /// <summary>Processes a domain service command request with optional create-only provisioning support.</summary>
    /// <param name="request">The incoming domain service request.</param>
    /// <param name="provisioning">Optional provisioning service.</param>
    /// <param name="cancellationToken">The request cancellation token.</param>
    /// <returns>The HTTP result for the callback.</returns>
    internal async Task<IResult> ProcessAsync(
        DomainServiceRequest request,
        FolderProvisioningService? provisioning,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (FolderProvisioningService.MutationsFrozen(_configuration))
        {
            return new AuthorizationDenialTransportResult(Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
        }

        if (request.Command.CommandType == FolderProvisioningContract.CommandType)
        {
            return provisioning is null
                ? Results.NotFound()
                : await provisioning.ProcessAsync(request, cancellationToken).ConfigureAwait(false);
        }

        List<IDomainProcessor> processorList = [.. _processors];
        using ServiceProvider? temporaryRouterServices = BuildTemporaryRouterServiceProvider(processorList);
        IServiceProvider routerServices = temporaryRouterServices ?? _serviceProvider!;

        _admissionScope.OpenAmbientSlots();
        try
        {
            DomainServiceWireResult wireResult = await DomainServiceRequestRouter
                .ProcessAsync(routerServices, request, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(wireResult);
        }
        catch (FoldersDomainAdmissionDeniedException denial)
        {
            return denial.DenialResult;
        }
        catch (OrganizationAclAuthorizationDeniedException denial)
        {
            return FolderAuthorizationDenialMapper.ToHttpResult(denial.Authorization, trustedEventStoreInvocation: true);
        }
        catch (OperationCanceledException) when (_admissionScope.FinalizedDomainResult is { } finalizedResult)
        {
            return Results.Ok(DomainServiceWireResult.FromDomainResult(finalizedResult));
        }
        finally
        {
            _admissionScope.Dispose();
        }
    }

    private ServiceProvider? BuildTemporaryRouterServiceProvider(
        List<IDomainProcessor> processorList)
    {
        if (_serviceProvider is not null && processorList.Count == 1)
        {
            return null;
        }

        ServiceCollection services = new();
        if (_serviceProvider is not null)
        {
            foreach (IDomainServiceAdmissionStage stage in _serviceProvider.GetServices<IDomainServiceAdmissionStage>())
            {
                services.AddSingleton(stage);
            }

            foreach (EventStoreDomainDiagnostics diagnostics in _serviceProvider.GetServices<EventStoreDomainDiagnostics>())
            {
                services.AddSingleton(diagnostics);
            }

            if (_serviceProvider.GetService<IConfiguration>() is { } configuration)
            {
                services.AddSingleton(configuration);
            }

            if (_serviceProvider.GetService<IHttpContextAccessor>() is { } httpContextAccessor)
            {
                services.AddSingleton(httpContextAccessor);
            }

            if (_serviceProvider.GetService<TimeProvider>() is { } timeProvider)
            {
                services.AddSingleton(timeProvider);
            }
        }
        else
        {
            services.AddSingleton<IDomainServiceAdmissionStage>(_directAdmissionStage!);
            if (_configuration is not null)
            {
                services.AddSingleton(_configuration);
            }
        }

        if (processorList.Count == 1)
        {
            IDomainProcessor processor = processorList[0];
            if (processor is IAsyncDomainProcessor asyncProcessor)
            {
                services.AddKeyedSingleton<IAsyncDomainProcessor>(FoldersServerModule.DomainName, asyncProcessor);
            }

            services.AddKeyedSingleton<IDomainProcessor>(FoldersServerModule.DomainName, processor);
        }
        else
        {
            IResult cardinalityProblem = CreateProcessorCardinalityProblem(processorList.Count);
            services.AddKeyedSingleton<IAsyncDomainProcessor>(
                FoldersServerModule.DomainName,
                (_, _) => throw new FoldersDomainAdmissionDeniedException(cardinalityProblem));
            services.AddKeyedSingleton<IDomainProcessor>(
                FoldersServerModule.DomainName,
                (_, _) => throw new FoldersDomainAdmissionDeniedException(cardinalityProblem));
        }

        return services.BuildServiceProvider();
    }

    private static IResult CreateProcessorCardinalityProblem(int processorCount)
        => processorCount == 0
            ? Results.Problem(
                title: "No Folders domain processor is registered.",
                statusCode: StatusCodes.Status501NotImplemented)
            : Results.Problem(
                title: "Multiple Folders domain processors are registered; the dispatcher requires exactly one.",
                statusCode: StatusCodes.Status500InternalServerError);
}

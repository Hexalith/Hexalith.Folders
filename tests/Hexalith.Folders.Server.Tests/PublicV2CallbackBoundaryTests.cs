using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.Folders.Server;
using Hexalith.Folders.Testing.Paths;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Shouldly;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace Hexalith.Folders.Server.Tests;

/// <summary>Distinguishes the PD10 public REST candidate from the EventStore catalog and callback surfaces.</summary>
public sealed class PublicV2CallbackBoundaryTests
{
    /// <summary>Keeps the canonical public folder ACL operations distinct from organization ACL catalog commands.</summary>
    [Fact]
    public void CandidateDeclaresFolderAclOperationsWithoutExportingOrganizationAclCommands()
    {
        YamlMappingNode paths = LoadV2Paths();
        OperationId(paths, "/api/v2/folders/{folderId}/acl", "get").ShouldBe("ListFolderAclEntries");
        OperationId(paths, "/api/v2/folders/{folderId}/acl/{aclEntryId}", "put").ShouldBe("UpdateFolderAclEntry");

        string[] operationIds = paths.Children.Values
            .OfType<YamlMappingNode>()
            .SelectMany(static path => path.Children.Values)
            .OfType<YamlMappingNode>()
            .Select(static candidate => candidate.Children.TryGetValue(new YamlScalarNode("operationId"), out YamlNode? value)
                ? value : null)
            .OfType<YamlScalarNode>()
            .Select(static operation => operation.Value.ShouldNotBeNull())
            .ToArray();

        foreach (string command in new[]
        {
            FoldersServerModule.InitializeOrganizationAclBaselineCommandType,
            FoldersServerModule.GrantOrganizationAclPrincipalCommandType,
            FoldersServerModule.RevokeOrganizationAclPrincipalCommandType,
        })
        {
            FoldersRuntimeCatalogDeclarations.Operations.ShouldContain(
                operation => operation.Kind == "command" && operation.MessageType == command);
            operationIds.ShouldNotContain(command);
            operationIds.ShouldNotContain(command[(command.LastIndexOf('.') + 1)..]);
        }
    }

    /// <summary>Requires the actual SDK callback at its workload-protected route without exporting it from the candidate spine.</summary>
    [Theory]
    [InlineData("/query", EventStoreWorkloadOperations.DomainServiceQuery)]
    [InlineData("/admin/operational-index-metadata", EventStoreWorkloadOperations.DomainServiceMetadata)]
    public void ProductionCallbacksRemainWorkloadProtectedAndOutsideThePublicSpine(string route, string operation)
    {
        YamlMappingNode paths = LoadV2Paths();
        paths.Children.ContainsKey(new YamlScalarNode(route)).ShouldBeFalse();
        paths.Children.ContainsKey(new YamlScalarNode("/api/v2" + route)).ShouldBeFalse();

        using WebApplication app = FoldersProductionTestHost.CreateBuilder().Build();
        app.UseFoldersServerPipeline();
        RouteEndpoint callback = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(endpoint => endpoint.RoutePattern.RawText == route);
        callback.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods.ShouldBe([HttpMethods.Post]);
        callback.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        string policy = EventStoreWorkloadAuthenticationDefaults.OperationPolicy(
            EventStoreWorkloadAuthenticationDefaults.WorkloadScheme,
            operation);
        callback.Metadata.GetOrderedMetadata<IAuthorizeData>().ShouldContain(data => data.Policy == policy);
    }

    private static string OperationId(YamlMappingNode paths, string route, string method)
    {
        var path = (YamlMappingNode)paths.Children[new YamlScalarNode(route)];
        var operation = (YamlMappingNode)path.Children[new YamlScalarNode(method)];
        return ((YamlScalarNode)operation.Children[new YamlScalarNode("operationId")]).Value.ShouldNotBeNull();
    }

    private static YamlMappingNode LoadV2Paths()
    {
        string root = RepositoryTestPaths.FindRootFromAppBaseOrCurrentDirectory().ShouldNotBeNull();
        using StreamReader reader = File.OpenText(Path.Combine(
            root, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml"));
        YamlStream stream = new();
        stream.Load(reader);
        var document = (YamlMappingNode)stream.Documents.Single().RootNode;
        return (YamlMappingNode)document.Children[new YamlScalarNode("paths")];
    }
}

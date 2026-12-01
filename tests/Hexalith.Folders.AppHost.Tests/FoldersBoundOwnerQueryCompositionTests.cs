using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

using Hexalith.Folders.Aspire;
using Hexalith.Folders.Contracts;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.AppHost.Tests;

/// <summary>Verifies that the real AppHost wires the Story 6.1 EventStore bound-owner-query allowlist.</summary>
public sealed class FoldersBoundOwnerQueryCompositionTests
{
    /// <summary>Pins the EventStore allowlist key and exact Story 6.1 query discriminator in the composed AppHost.</summary>
    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task EventStoreResourceReceivesProjectsBoundOwnerQueryAllowlist(string enableKeycloak)
    {
        string[] args = enableKeycloak == "true"
            ? ["--EnableKeycloak=true", "--KeycloakPersistent=false"]
            : ["--EnableKeycloak=false"];
        IDistributedApplicationTestingBuilder builder = await DistributedApplicationTestingBuilder
            .CreateAsync<Projects.Hexalith_Folders_AppHost>(args, TestContext.Current.CancellationToken)
            .ConfigureAwait(true);
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable builderScope = builder.ConfigureAwait(true);

        IResource eventStore = builder.Resources.Single(
            static resource => resource.Name == FoldersAspireModule.EventStoreAppId);

        foreach (DistributedApplicationOperation operation in new[]
        {
            DistributedApplicationOperation.Run,
            DistributedApplicationOperation.Publish,
        })
        {
            Dictionary<string, object> environment = await EnvironmentAsync(eventStore, operation).ConfigureAwait(true);

            environment.ShouldContainKey(FoldersAspireModule.EventStoreBoundOwnerQueryProjectsAllowlistKey);
            string configured = environment[FoldersAspireModule.EventStoreBoundOwnerQueryProjectsAllowlistKey]
                .ShouldBeOfType<string>();
            configured.ShouldBe(FoldersAspireModule.ProjectsBoundOwnerReadAllowedQueries);
            configured.ShouldBe(FolderOwnerReadQuery.QueryType);

            string[] permitted = configured.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            permitted.ShouldBe([FolderOwnerReadQuery.QueryType]);
            permitted.ShouldNotContain(FolderFileOwnerReadQuery.QueryType);
            permitted.ShouldNotContain(FolderFileReferenceReadQuery.QueryType);
        }
    }

    /// <summary>Rejects a null EventStore resource builder before mutating the AppHost model.</summary>
    [Fact]
    public void WithFoldersBoundOwnerQueryAllowlistGuardsNullBuilder()
    {
        ArgumentNullException exception = Should.Throw<ArgumentNullException>(
            static () => _ = FoldersAspireModule.WithFoldersBoundOwnerQueryAllowlist(null!));

        exception.ParamName.ShouldBe("eventStore");
    }

    private static async Task<Dictionary<string, object>> EnvironmentAsync(
        IResource resource,
        DistributedApplicationOperation operation)
    {
        Dictionary<string, object> values = new(StringComparer.Ordinal);
        EnvironmentCallbackContext context = new(
            new DistributedApplicationExecutionContext(operation),
            resource,
            values,
            TestContext.Current.CancellationToken);
        foreach (EnvironmentCallbackAnnotation annotation in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await annotation.Callback(context).ConfigureAwait(true);
        }

        return values;
    }
}

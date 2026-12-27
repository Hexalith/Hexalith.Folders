using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Testing.Tests;

public sealed class ScaffoldContractTests
{
    private static readonly string[] GitEnvironmentOverrideVariables =
    [
        "GIT_DIR",
        "GIT_WORK_TREE",
        "GIT_INDEX_FILE",
        "GIT_COMMON_DIR",
        "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES",
    ];

    // Build/test helper projects intentionally omitted from Hexalith.Folders.slnx, while still
    // tracked in git and governed by tests/fixtures/scaffold-project-references.xml.
    private static readonly HashSet<string> NonSolutionHelperProjects = new(StringComparer.Ordinal)
    {
        "src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj",
        "tests/tools/Task36FoldObserver/Task36FoldObserver.csproj",
    };

    // Standalone client-generation projects that may declare <TargetFramework> locally only when it
    // matches the root Directory.Build.props <TargetFramework> value.
    private static readonly HashSet<string> StandaloneCodegenProjects = new(StringComparer.Ordinal)
    {
        "src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj",
        "src/Hexalith.Folders.Client/Generation/Shared/Hexalith.Folders.Client.Generation.Shared.csproj",
    };

    private static readonly string[] RequiredAppHostNoWarnTokens =
    [
        "$(NoWarn)",
        "ASPIRE010",
        "ASPIRE012",
        "CS0618",
    ];

    // Settings the root Directory.Build.props owns and projects must not override locally.
    // IsPackable/IsPublishable are deliberately excluded: they are opt-in per project.
    private static readonly string[] RootOwnedProjectSettings =
    [
        "TargetFramework",
        "TargetFrameworks",
        "Nullable",
        "ImplicitUsings",
        "LangVersion",
        "TreatWarningsAsErrors",
        "Deterministic",
        "ContinuousIntegrationBuild",
    ];

    private static readonly HashSet<string> AllowedPackageVersionExceptionAlignmentRules = new(StringComparer.Ordinal)
    {
        "exact-catalog-package",
        "exact-manifest",
    };

    private static readonly Regex NonPrereleaseSdkVersionPattern = new(
        @"^(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex RootTargetFrameworkPattern = new(
        @"^net\d+\.\d+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex CanonicalRootSubmodulePathPattern = new(
        @"^references/[^/]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex DirectedRecursiveSubmoduleProhibitionPattern = new(
        @"\b(?:do\s+not|don't|never|avoid|must\s+not|should\s+not|forbid(?:s|den)?|prohibit(?:s|ed)?)\b[^\r\n.;]*\brecursive\b(?:\s+or\s+[A-Za-z0-9_-]+)?\s+submodules?\s+(?:initializ(?:e|ed|es|ing|ation)|updat(?:e|ed|es|ing))\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DisplayedRecursiveCommandProhibitionPattern = new(
        @"^(?:do\s+not|don't|never|must\s+not|should\s+not)\s+(?:run|use|execute)(?:\s+(?:this|the)\s+(?:command|setup))?(?:\s*:|\s*$)|^avoid\s+(?:running|using|executing)(?:\s+(?:this|the)\s+(?:command|setup))?(?:\s*:|\s*$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InverseRecursiveSubmoduleProhibitionPattern = new(
        @"^(?:do\s+not|don't|never|must\s+not|should\s+not)\s+(?:avoid|forbid(?:s|den)?|prohibit(?:s|ed)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    [Fact]
    public void SolutionContainsOnlyCanonicalBuildableProjects()
    {
        string root = RepositoryRoot();
        string[] policyProjects = ScaffoldProjectReferencePolicy.ReadPolicyProjectPaths(root);
        string[] discoveredProjects = ScaffoldProjectReferencePolicy.DiscoverRepositoryProjectPaths(root);
        string[] trackedProjects = ReadTrackedRepositoryProjectPaths(root);
        string[] solutionProjects = ReadSolutionProjectPaths(root, "Hexalith.Folders.slnx");
        string[] ciSolutionProjects = ReadSolutionProjectPaths(root, "Hexalith.Folders.CI.slnx");
        string[] declaredSubmodules = ReadAndValidateRootSubmodulePaths(Path.Combine(root, ".gitmodules"));

        ValidateSolutionAndProjectInventory(
            policyProjects,
            discoveredProjects,
            trackedProjects,
            solutionProjects,
            ciSolutionProjects,
            declaredSubmodules);
    }

    [Fact]
    public void SolutionAndProjectInventoryRejectsUndeclaredMissingOrphanedAndNestedProjects()
    {
        string[] declaredSubmodules = ["references/Hexalith.Commons", "references/Hexalith.Tenants"];
        string[] policyProjects =
        [
            "src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj",
            "src/Hexalith.Folders/Hexalith.Folders.csproj",
            "tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj",
            "tests/tools/Task36FoldObserver/Task36FoldObserver.csproj",
        ];
        string[] ciSolutionProjects =
        [
            "src/Hexalith.Folders/Hexalith.Folders.csproj",
            "tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj",
        ];
        string[] solutionProjects =
        [
            "references/Hexalith.Commons/src/libraries/Hexalith.Commons.UniqueIds/Hexalith.Commons.UniqueIds.csproj",
            .. ciSolutionProjects,
        ];

        // Valid baseline passes.
        Should.NotThrow(() => ValidateSolutionAndProjectInventory(
            policyProjects,
            policyProjects,
            policyProjects,
            solutionProjects,
            ciSolutionProjects,
            declaredSubmodules));

        // 1. Undeclared .csproj on disk or tracked in git (missing from scaffold-project-references.xml) fails closed.
        string[] withUndeclared = [.. policyProjects, "src/Hexalith.Folders.Rogue/Hexalith.Folders.Rogue.csproj"];
        Should.Throw<ShouldAssertException>(() => ValidateSolutionAndProjectInventory(
            policyProjects,
            withUndeclared,
            withUndeclared,
            solutionProjects,
            ciSolutionProjects,
            declaredSubmodules));

        // 2. Policy project omitted from Hexalith.Folders.slnx fails closed.
        string[] missingSolutionEntry =
        [
            "references/Hexalith.Commons/src/libraries/Hexalith.Commons.UniqueIds/Hexalith.Commons.UniqueIds.csproj",
            "src/Hexalith.Folders/Hexalith.Folders.csproj",
        ];
        Should.Throw<ShouldAssertException>(() => ValidateSolutionAndProjectInventory(
            policyProjects,
            policyProjects,
            policyProjects,
            missingSolutionEntry,
            ["src/Hexalith.Folders/Hexalith.Folders.csproj"],
            declaredSubmodules));

        // 3. Orphaned project present in Hexalith.Folders.slnx but absent from policy fails closed.
        string[] withOrphanSolutionEntry =
        [
            .. solutionProjects,
            "src/Hexalith.Folders.Orphan/Hexalith.Folders.Orphan.csproj",
        ];
        Should.Throw<ShouldAssertException>(() => ValidateSolutionAndProjectInventory(
            policyProjects,
            policyProjects,
            policyProjects,
            withOrphanSolutionEntry,
            [.. ciSolutionProjects, "src/Hexalith.Folders.Orphan/Hexalith.Folders.Orphan.csproj"],
            declaredSubmodules));

        // 4. Unauthorized submodule or nested submodule reference in Hexalith.Folders.slnx fails closed.
        Should.Throw<ShouldAssertException>(() => ValidateSolutionAndProjectInventory(
            policyProjects,
            policyProjects,
            policyProjects,
            [.. solutionProjects, "references/Hexalith.Undeclared/src/Foo/Foo.csproj"],
            ciSolutionProjects,
            declaredSubmodules));

        Should.Throw<ShouldAssertException>(() => ValidateSolutionAndProjectInventory(
            policyProjects,
            policyProjects,
            policyProjects,
            [.. solutionProjects, "references/Hexalith.Tenants/references/Hexalith.Builds/Foo.csproj"],
            ciSolutionProjects,
            declaredSubmodules));

        // 5. Drifted Hexalith.Folders.CI.slnx (missing Folders project or containing submodule references) fails closed.
        Should.Throw<ShouldAssertException>(() => ValidateSolutionAndProjectInventory(
            policyProjects,
            policyProjects,
            policyProjects,
            solutionProjects,
            ["src/Hexalith.Folders/Hexalith.Folders.csproj"],
            declaredSubmodules));

        Should.Throw<ShouldAssertException>(() => ValidateSolutionAndProjectInventory(
            policyProjects,
            policyProjects,
            policyProjects,
            solutionProjects,
            solutionProjects,
            declaredSubmodules));
    }

    [Fact]
    public void ScaffoldProjectDiscoveryStaysInsideScaffoldRoots()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"folders-scaffold-{Guid.NewGuid():N}");
        try
        {
            string scaffoldProject = Path.Combine(tempRoot, "src", "Hexalith.Folders", "Hexalith.Folders.csproj");
            string siblingProject = Path.Combine(tempRoot, "Hexalith.Tenants", "src", "Hexalith.Folders.NotOurs", "Hexalith.Folders.NotOurs.csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(scaffoldProject)!);
            Directory.CreateDirectory(Path.GetDirectoryName(siblingProject)!);
            File.WriteAllText(scaffoldProject, "<Project />");
            File.WriteAllText(siblingProject, "<Project />");

            string[] discovered = ScaffoldProjectReferencePolicy.DiscoverRepositoryProjectPaths(tempRoot);

            discovered.ShouldBe(["src/Hexalith.Folders/Hexalith.Folders.csproj"]);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void ProjectReferencesFollowAllowedDependencyDirection()
    {
        ScaffoldProjectReferencePolicy.VerifyRepository(RepositoryRoot());
    }

    [Fact]
    public void PrivateEventStoreProofReferenceRequiresDebugSourceAndOptIn()
    {
        XElement reference = FindUniqueProjectReference(
            "src/Hexalith.Folders.EventStore/Hexalith.Folders.EventStore.csproj",
            "Hexalith.EventStore.Testing");

        XElement group = reference.Parent.ShouldNotBeNull();
        group.Name.LocalName.ShouldBe("ItemGroup");
        ((string?)group.Attribute("Condition")).ShouldBe(
            "'$(Configuration)' == 'Debug' and '$(EnablePrivateCatalogInvocationProof)' == 'true' and '$(HexalithEventStoreFromSource)' == 'true'");
    }

    [Fact]
    public void AppHostTestsTenantsReferenceIsBuildOnly()
    {
        XElement reference = FindUniqueProjectReference(
            "tests/Hexalith.Folders.AppHost.Tests/Hexalith.Folders.AppHost.Tests.csproj",
            "Hexalith.Tenants");

        ((string?)reference.Attribute("ReferenceOutputAssembly")).ShouldBe("false");
        ((string?)reference.Attribute("IsAspireProjectResource")).ShouldBe("false");
        ((string?)reference.Attribute("SetConfiguration")).ShouldBe("Configuration=$(Configuration)");
        foreach (string name in new[] { "ReferenceOutputAssembly", "IsAspireProjectResource", "SetConfiguration" })
        {
            DescendantsByLocalName(reference, name).ShouldBeEmpty($"The build-only edge must not redefine {name} via child metadata.");
        }
    }

    [Fact]
    public void ProjectReferencePolicyDiscoversNonstandardProjectsAndPrunesBuildOutput()
    {
        string root = Path.Combine(Path.GetTempPath(), $"folders-reference-policy-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "samples"));
            WriteProjectFile("tests/fixtures/scaffold-project-references.xml", """
                <projectReferences>
                    <project path="src/tools/nested/DeveloperHelper.csproj" />
                </projectReferences>
                """);
            WriteProjectFile("src/tools/nested/DeveloperHelper.csproj", "<Project />");
            WriteProjectFile("src/tools/Bin/nested/Generated.csproj", "not a project");
            WriteProjectFile("tests/oBj/nested/Generated.csproj", "not a project");

            ScaffoldProjectReferencePolicy.VerifyRepository(root);

            WriteProjectFile("src/tools/nested/UnlistedHelper.csproj", "<Project />");
            Should.Throw<ShouldAssertException>(() => ScaffoldProjectReferencePolicy.VerifyRepository(root))
                .Message.ShouldContain("UnlistedHelper.csproj");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }

        void WriteProjectFile(string path, string content)
        {
            string fullPath = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ProjectReferencePolicyRejectsUnlistedOrMissingProjects(bool addUnlisted, bool omitRequired)
    {
        var projects = new Dictionary<string, XDocument>(StringComparer.Ordinal)
        {
            ["src/A.csproj"] = XDocument.Parse("<Project />"),
        };
        if (addUnlisted)
        {
            projects.Add("tests/B.csproj", XDocument.Parse("<Project />"));
        }

        if (omitRequired)
        {
            projects.Remove("src/A.csproj");
        }

        XDocument policy = XDocument.Parse("""<projectReferences><project path="src/A.csproj" /></projectReferences>""");
        Should.Throw<ShouldAssertException>(() => ScaffoldProjectReferencePolicy.Verify(policy, projects))
            .Message.ShouldContain("project inventory differs");
    }

    [Fact]
    public void ProjectReferencePolicyRejectsDuplicateProjectEntriesInFixture()
    {
        XDocument policy = XDocument.Parse("""
            <projectReferences>
                <project path="src/A.csproj" />
                <project path="src/A.csproj" />
            </projectReferences>
            """);
        var projects = new Dictionary<string, XDocument>(StringComparer.Ordinal)
        {
            ["src/A.csproj"] = XDocument.Parse("<Project />"),
        };

        Should.Throw<ShouldAssertException>(() => ScaffoldProjectReferencePolicy.Verify(policy, projects))
            .Message.ShouldContain("Duplicate project in scaffold reference policy");
    }

    [Theory]
    [InlineData("", "references drifted")]
    [InlineData("""<ItemGroup Condition="debug"><ProjectReference Include="../B.csproj" Condition="source" /><ProjectReference Include="../C.csproj" /></ItemGroup>""", "references drifted")]
    [InlineData("""<ItemGroup Condition="debug"><ProjectReference Include="../B.csproj" Condition="source" /><projectreference Include="../C.csproj" /></ItemGroup>""", "references drifted")]
    [InlineData("""<ItemGroup Condition="debug"><ProjectReference Include="../B.csproj" Condition="source" /><ProjectReference Include="../B.csproj" Condition="source" /></ItemGroup>""", "Duplicate project reference")]
    [InlineData("""<ItemGroup Condition="debug"><ProjectReference Include="elsewhere/B.csproj" Condition="source" /></ItemGroup>""", "references drifted")]
    [InlineData("""<ItemGroup><ProjectReference Include="../B.csproj" Condition="source" /></ItemGroup>""", "references drifted")]
    [InlineData("""<ItemGroup Condition="debug"><ProjectReference Include="../B.csproj" /></ItemGroup>""", "references drifted")]
    [InlineData("""<ItemGroup Condition="debug"><ProjectReference Include="../B.csproj" Condition="source" Exclude="../B.csproj" /></ItemGroup>""", "unsupported Exclude")]
    public void ProjectReferencePolicyRejectsChangedMissingOrDuplicateEdges(string projectItems, string diagnostic)
    {
        XDocument policy = XDocument.Parse("""
            <projectReferences>
                <project path="src/A.csproj">
                    <reference include="../B.csproj" groupCondition="debug" condition="source" />
                </project>
            </projectReferences>
            """);
        var projects = new Dictionary<string, XDocument>(StringComparer.Ordinal)
        {
            ["src/A.csproj"] = XDocument.Parse($"<Project>{projectItems}</Project>"),
        };

        Should.Throw<ShouldAssertException>(() => ScaffoldProjectReferencePolicy.Verify(policy, projects))
            .Message.ShouldContain(diagnostic);
    }

    [Fact]
    public void ForbiddenReferencesAreNotIntroduced()
    {
        string root = RepositoryRoot();
        Dictionary<string, HashSet<string>> references = BuildProjectReferenceMap(root)
            .ToDictionary(
                kv => kv.Key,
                kv => new HashSet<string>(kv.Value, StringComparer.Ordinal),
                StringComparer.Ordinal);

        ValidateForbiddenReferences(references);
    }

    [Fact]
    public void ForbiddenReferencesRejectsDisallowedContractClientAdapterAndMemoriesEdges()
    {
        static Dictionary<string, HashSet<string>> CreateCleanGraph() => new(StringComparer.Ordinal)
        {
            ["Hexalith.Folders.Contracts"] = [],
            ["Hexalith.Folders"] = ["Hexalith.Folders.Contracts"],
            ["Hexalith.Folders.Client"] = ["Hexalith.Folders.Contracts"],
            ["Hexalith.Folders.Cli"] = ["Hexalith.Folders.Client"],
            ["Hexalith.Folders.Mcp"] = ["Hexalith.Folders.Client"],
            ["Hexalith.Folders.UI"] = ["Hexalith.Folders.Client"],
            ["Hexalith.Folders.Testing"] = ["Hexalith.Folders.Contracts", "Hexalith.Folders"],
            ["Hexalith.Folders.Aspire"] = [],
            ["Hexalith.Folders.AppHost"] = ["Hexalith.Folders.Aspire", "Hexalith.Folders.Server", "Hexalith.Folders.UI", "Hexalith.Folders.Workers"],
        };

        Should.NotThrow(() => ValidateForbiddenReferences(CreateCleanGraph()));

        foreach ((string project, string disallowedTarget) in new[]
                 {
                     ("Hexalith.Folders.Contracts", "Hexalith.Folders.Server"),
                     ("Hexalith.Folders.Client", "Hexalith.Folders.Server"),
                     ("Hexalith.Folders.UI", "Hexalith.Folders.Server"),
                     ("Hexalith.Folders.UI", "Hexalith.Memories.Contracts"),
                     ("Hexalith.Folders.Cli", "Hexalith.Memories.Client.Rest"),
                 })
        {
            Dictionary<string, HashSet<string>> poisoned = CreateCleanGraph();
            poisoned[project].Add(disallowedTarget);
            Should.Throw<ShouldAssertException>(() => ValidateForbiddenReferences(poisoned));
        }
    }

    [Fact]
    public void RootBuildConfigurationOwnsTargetFrameworkAndPackageVersions()
    {
        string root = RepositoryRoot();
        using JsonDocument globalJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "global.json")));
        XDocument buildProps = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        XDocument packagesProps = XDocument.Load(Path.Combine(root, "Directory.Packages.props"));
        string buildsRoot = BuildsRepositoryRoot(root);
        XDocument catalogProps = XDocument.Load(Path.Combine(buildsRoot, "Props", "Directory.Packages.props"));
        XDocument appHostProject = XDocument.Load(Path.Combine(root, "src", "Hexalith.Folders.AppHost", "Hexalith.Folders.AppHost.csproj"));
        using JsonDocument exceptionInventory = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(buildsRoot, "Tools", "package-version-exceptions.json")));
        string[] policyProjects = ScaffoldProjectReferencePolicy.ReadPolicyProjectPaths(root);
        string[] projectsWithInlineVersions = policyProjects
            .Select(project => Path.Combine(root, project.Replace('/', Path.DirectorySeparatorChar)))
            .Where(ProjectHasPackageReferenceVersion)
            .Select(path => Normalize(Path.GetRelativePath(root, path)))
            .ToArray();

        string rootTargetFramework = ValidateRootBuildPropsPolicy(buildProps);
        ValidateGlobalJsonSdkPolicy(globalJson.RootElement, rootTargetFramework);
        DescendantsByLocalName(packagesProps, "ManagePackageVersionsCentrally").Single().Value.ShouldBe("true");
        projectsWithInlineVersions.ShouldBeEmpty();

        string aspireHostingVersion = ResolveCatalogPackageVersion(catalogProps, "Aspire.Hosting");
        string appHostSdk = ((string?)appHostProject.Root?.Attribute("Sdk")).ShouldNotBeNull();
        appHostSdk.ShouldBe($"Aspire.AppHost.Sdk/{aspireHostingVersion}");
        XElement aspireUseCliBundle = DescendantsByLocalName(appHostProject, "AspireUseCliBundle").Single();
        aspireUseCliBundle.Value.ShouldBe("true");
        aspireUseCliBundle.Attribute("Condition").ShouldBeNull();
        aspireUseCliBundle.Parent.ShouldNotBeNull().Attribute("Condition").ShouldBeNull();

        ValidateAppHostNoWarnPolicy(appHostProject);

        XElement suppressSdkObsolete = DescendantsByLocalName(appHostProject, "SuppressAspireAppHostSdkObsoleteWarning").Single();
        suppressSdkObsolete.Value.ShouldBe("true");
        suppressSdkObsolete.Attribute("Condition").ShouldBeNull();
        suppressSdkObsolete.Parent.ShouldNotBeNull().Attribute("Condition").ShouldBeNull();

        ValidateFoldersPackageVersionExceptions(exceptionInventory.RootElement, root, catalogProps);
    }

    [Fact]
    public void RootBuildConfigurationGuardsRejectUnsafeNoWarnPrereleaseSdkLocalOverridesAndInvalidExceptions()
    {
        // (a) <NoWarn> token-set behavioral guard: any token order passes when exact required tokens exist;
        // dropping $(NoWarn) or any required warning ID, adding extra unauthorized tokens, comma-smuggling,
        // duplicating/empty tokens, or scoping <NoWarn> behind a Condition fails closed.
        Should.NotThrow(() => ValidateAppHostNoWarnPolicy(XDocument.Parse("""
            <Project>
              <PropertyGroup>
                <NoWarn>CS0618;ASPIRE012;$(NoWarn);ASPIRE010</NoWarn>
              </PropertyGroup>
            </Project>
            """)));

        foreach (string missingToken in RequiredAppHostNoWarnTokens)
        {
            string remaining = string.Join(
                ';',
                RequiredAppHostNoWarnTokens.Where(token => !string.Equals(token, missingToken, StringComparison.Ordinal)));
            Should.Throw<ShouldAssertException>(() => ValidateAppHostNoWarnPolicy(XDocument.Parse($"""
                <Project>
                  <PropertyGroup>
                    <NoWarn>{remaining}</NoWarn>
                  </PropertyGroup>
                </Project>
                """)))
                .Message.ShouldContain(missingToken);
        }

        foreach (string unsafeNoWarn in new[]
                 {
                     "$(NoWarn);ASPIRE010;ASPIRE012;CS0618;NU1903",
                     "$(NoWarn);ASPIRE010;ASPIRE012;CS0618;CUSTOM001",
                     "$(NoWarn);ASPIRE010,NU1903;ASPIRE012;CS0618",
                     "$(NoWarn);ASPIRE010;ASPIRE010;ASPIRE012;CS0618",
                     "$(NoWarn);;ASPIRE010;ASPIRE012;CS0618",
                 })
        {
            Should.Throw<ShouldAssertException>(() => ValidateAppHostNoWarnPolicy(XDocument.Parse($"""
                <Project>
                  <PropertyGroup>
                    <NoWarn>{unsafeNoWarn}</NoWarn>
                  </PropertyGroup>
                </Project>
                """)));
        }

        Should.Throw<ShouldAssertException>(() => ValidateAppHostNoWarnPolicy(XDocument.Parse("""
            <Project>
              <PropertyGroup Condition="'$(Configuration)' == 'Debug'">
                <NoWarn>$(NoWarn);ASPIRE010;ASPIRE012;CS0618</NoWarn>
              </PropertyGroup>
            </Project>
            """)));

        // (b) global.json SDK behavioral guard: allowPrerelease=true, prerelease SDK version, non-latestPatch
        // rollForward, or SDK major.minor mismatch against root Directory.Build.props <TargetFramework> fails closed.
        using (JsonDocument validGlobal = JsonDocument.Parse("""{"sdk":{"version":"12.0.200","rollForward":"latestPatch","allowPrerelease":false}}"""))
        {
            Should.NotThrow(() => ValidateGlobalJsonSdkPolicy(validGlobal.RootElement, "net12.0"));
        }

        foreach ((string unsafeGlobalJson, string targetFramework) in new[]
                 {
                     ("""{"sdk":{"version":"11.0.100","rollForward":"latestPatch","allowPrerelease":true}}""", "net11.0"),
                     ("""{"sdk":{"version":"11.0.100-preview.1","rollForward":"latestPatch","allowPrerelease":false}}""", "net11.0"),
                     ("""{"sdk":{"version":"11.0.100","rollForward":"latestMajor","allowPrerelease":false}}""", "net11.0"),
                     ("""{"sdk":{"version":"10.0.100","rollForward":"latestPatch","allowPrerelease":false}}""", "net11.0"),
                 })
        {
            using JsonDocument invalidGlobal = JsonDocument.Parse(unsafeGlobalJson);
            Should.Throw<ShouldAssertException>(() => ValidateGlobalJsonSdkPolicy(invalidGlobal.RootElement, targetFramework));
        }

        // (c) Local project overrides guard: overriding TargetFramework locally fails closed (and standalone codegen
        // projects fail closed if their TargetFramework drifts from the root Directory.Build.props value).
        string[] normalProjectViolations = FindLocalRootSettingOverrides(
            "src/Hexalith.Folders/Hexalith.Folders.csproj",
            XDocument.Parse("""<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"""),
            RootOwnedProjectSettings).ToArray();
        normalProjectViolations.ShouldContain(v => v.Contains("<TargetFramework>", StringComparison.Ordinal));

        string[] driftedCodegenViolations = FindLocalRootSettingOverrides(
            "src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj",
            XDocument.Parse("""<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"""),
            RootOwnedProjectSettings,
            allowedMatchingTargetFramework: "net11.0").ToArray();
        driftedCodegenViolations.ShouldContain(v => v.Contains("<TargetFramework>", StringComparison.Ordinal));

        // (d) Package-version exceptions guard: missing rationale/fields, version drift against catalog, unknown
        // alignmentRule, apphost-sdk using non-exact-catalog-package rule, or exact-manifest drift fails closed,
        // while multiple well-formed Folders exceptions pass without a hardcoded count pin.
        string root = RepositoryRoot();
        string buildsRoot = BuildsRepositoryRoot(root);
        XDocument catalogProps = XDocument.Load(Path.Combine(buildsRoot, "Props", "Directory.Packages.props"));
        string aspireHostingVersion = ResolveCatalogPackageVersion(catalogProps, "Aspire.Hosting");

        string syntheticRoot = Path.Combine(Path.GetTempPath(), $"folders-pkg-exceptions-{Guid.NewGuid():N}");
        try
        {
            string syntheticAppHostPath = Path.Combine(syntheticRoot, "src", "Hexalith.Folders.AppHost", "Hexalith.Folders.AppHost.csproj");
            string syntheticToolManifestPath = Path.Combine(syntheticRoot, ".config", "dotnet-tools.json");
            Directory.CreateDirectory(Path.GetDirectoryName(syntheticAppHostPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(syntheticToolManifestPath)!);
            File.WriteAllText(syntheticAppHostPath, $"<Project Sdk=\"Aspire.AppHost.Sdk/{aspireHostingVersion}\" />");
            File.WriteAllText(syntheticToolManifestPath, """
                {
                  "version": 1,
                  "isRoot": true,
                  "tools": {
                    "example.tool": {
                      "version": "1.0.0",
                      "commands": [
                        "example"
                      ]
                    }
                  }
                }
                """);

            using (JsonDocument multiValidExceptions = JsonDocument.Parse($$"""
                {
                  "exceptions": [
                    {
                      "kind": "apphost-sdk",
                      "owner": "Hexalith.Folders",
                      "path": "src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj",
                      "id": "Aspire.AppHost.Sdk",
                      "version": "{{aspireHostingVersion}}",
                      "rationale": "NuGet CPM cannot provide an MSBuild project SDK resolver version.",
                      "alignmentRule": "exact-catalog-package",
                      "catalogPackage": "Aspire.Hosting"
                    },
                    {
                      "kind": "dotnet-tool",
                      "owner": "Hexalith.Folders",
                      "path": ".config/dotnet-tools.json",
                      "id": "example.tool",
                      "version": "1.0.0",
                      "rationale": "Local manifest cannot participate in NuGet CPM.",
                      "alignmentRule": "exact-manifest"
                    }
                  ]
                }
                """))
            {
                Should.NotThrow(() => ValidateFoldersPackageVersionExceptions(multiValidExceptions.RootElement, syntheticRoot, catalogProps));
            }

            foreach (string invalidExceptionsJson in new[]
                     {
                         $$"""{"exceptions":[{"kind":"apphost-sdk","owner":"Hexalith.Folders","path":"src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj","id":"Aspire.AppHost.Sdk","version":"{{aspireHostingVersion}}","rationale":"","alignmentRule":"exact-catalog-package","catalogPackage":"Aspire.Hosting"}]}""",
                         """{"exceptions":[{"kind":"apphost-sdk","owner":"Hexalith.Folders","path":"src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj","id":"Aspire.AppHost.Sdk","version":"0.0.1","rationale":"Drifted version.","alignmentRule":"exact-catalog-package","catalogPackage":"Aspire.Hosting"}]}""",
                         $$"""{"exceptions":[{"kind":"apphost-sdk","owner":"Hexalith.Folders","path":"src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj","id":"Aspire.AppHost.Sdk","version":"{{aspireHostingVersion}}","rationale":"Missing catalogPackage.","alignmentRule":"exact-catalog-package"}]}""",
                         $$"""{"exceptions":[{"kind":"apphost-sdk","owner":"Hexalith.Folders","path":"src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj","id":"Aspire.AppHost.Sdk","version":"{{aspireHostingVersion}}","rationale":"Unknown rule.","alignmentRule":"manual"}]}""",
                         $$"""{"exceptions":[{"kind":"apphost-sdk","owner":"Hexalith.Folders","path":"src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj","id":"Aspire.AppHost.Sdk","version":"{{aspireHostingVersion}}","rationale":"Wrong rule for apphost-sdk.","alignmentRule":"exact-manifest"}]}""",
                         $$"""{"exceptions":[{"kind":"apphost-sdk","owner":"Hexalith.Folders","path":"src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj","id":"Aspire.AppHost.Sdk","version":"{{aspireHostingVersion}}","rationale":"Valid AppHost SDK.","alignmentRule":"exact-catalog-package","catalogPackage":"Aspire.Hosting"},{"kind":"dotnet-tool","owner":"Hexalith.Folders","path":".config/dotnet-tools.json","id":"example.tool","version":"2.0.0","rationale":"Version drift against manifest.","alignmentRule":"exact-manifest"}]}""",
                         $$"""{"exceptions":[{"kind":"apphost-sdk","owner":"Hexalith.Folders","path":"src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj","id":"Aspire.AppHost.Sdk","version":"{{aspireHostingVersion}}","rationale":"Valid AppHost SDK.","alignmentRule":"exact-catalog-package","catalogPackage":"Aspire.Hosting"},{"kind":"dotnet-tool","owner":"Hexalith.Folders","path":".config/dotnet-tools.json","id":"missing.tool","version":"1.0.0","rationale":"Missing tool in manifest.","alignmentRule":"exact-manifest"}]}""",
                     })
            {
                using JsonDocument invalidDoc = JsonDocument.Parse(invalidExceptionsJson);
                Should.Throw<ShouldAssertException>(() => ValidateFoldersPackageVersionExceptions(invalidDoc.RootElement, syntheticRoot, catalogProps));
            }
        }
        finally
        {
            if (Directory.Exists(syntheticRoot))
            {
                Directory.Delete(syntheticRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void FrontComposerTestingDependencyFailsClosedOnPartialSourceCheckout()
    {
        string root = RepositoryRoot();
        XDocument buildProps = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        XElement testingSourceFlag = DescendantsByLocalName(buildProps, "HexalithFrontComposerTestingFromSource").Single();
        string sourceFlagCondition = ((string?)testingSourceFlag.Attribute("Condition")).ShouldNotBeNull();

        sourceFlagCondition.ShouldContain("'$(UseHexalithProjectReferences)' == 'true'", Case.Sensitive);
        sourceFlagCondition.ShouldContain("Hexalith.FrontComposer.Testing\\Hexalith.FrontComposer.Testing.csproj", Case.Sensitive);

        XDocument uiTestsProject = XDocument.Load(Path.Combine(root, "tests", "Hexalith.Folders.UI.Tests", "Hexalith.Folders.UI.Tests.csproj"));
        XElement testingProjectReference = DescendantsByLocalName(uiTestsProject, "ProjectReference")
            .Single(reference => ((string?)reference.Attribute("Include"))?.Contains("Hexalith.FrontComposer.Testing", StringComparison.Ordinal) == true);
        ((string?)testingProjectReference.Attribute("Condition")).ShouldBe("'$(HexalithFrontComposerTestingFromSource)' == 'true'");

        XElement testingPackageReference = DescendantsByLocalName(uiTestsProject, "PackageReference")
            .Single(reference => string.Equals((string?)reference.Attribute("Include"), "Hexalith.FrontComposer.Testing", StringComparison.Ordinal));
        ((string?)testingPackageReference.Attribute("Condition")).ShouldBe("'$(HexalithFrontComposerFromSource)' != 'true'");

        XElement validationTarget = DescendantsByLocalName(uiTestsProject, "Target")
            .Single(target => string.Equals((string?)target.Attribute("Name"), "ValidateFrontComposerTestingSourceAvailability", StringComparison.Ordinal));
        string validationCondition = ((string?)validationTarget.Attribute("Condition")).ShouldNotBeNull();
        validationCondition.ShouldContain("'$(UseHexalithProjectReferences)' == 'true'", Case.Sensitive);
        validationCondition.ShouldContain("'$(HexalithFrontComposerFromSource)' == 'true'", Case.Sensitive);
        validationCondition.ShouldContain("'$(HexalithFrontComposerTestingFromSource)' != 'true'", Case.Sensitive);
        DescendantsByLocalName(validationTarget, "Error").Single().Attribute("Text")?.Value
            .ShouldContain("complete root FrontComposer submodule checkout", Case.Sensitive);
    }

    [Fact]
    public void ProjectsDoNotOverrideRootBuildConfigurationLocally()
    {
        string root = RepositoryRoot();
        XDocument buildProps = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        string rootTargetFramework = ValidateRootBuildPropsPolicy(buildProps);
        string[] policyProjects = ScaffoldProjectReferencePolicy.ReadPolicyProjectPaths(root);

        string[] violations = policyProjects
            .SelectMany(relative =>
            {
                string fullPath = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                XDocument project = XDocument.Load(fullPath);
                string? allowedTargetFramework = StandaloneCodegenProjects.Contains(relative) ? rootTargetFramework : null;
                return FindLocalRootSettingOverrides(relative, project, RootOwnedProjectSettings, allowedTargetFramework);
            })
            .ToArray();

        violations.ShouldBeEmpty();
    }

    [Fact]
    public void RequiredRootConfigurationFilesExist()
    {
        string root = RepositoryRoot();
        string[] requiredFiles =
        [
            ".editorconfig",
            ".gitmodules",
            "Directory.Build.props",
            "Directory.Packages.props",
            "Hexalith.Folders.slnx",
            "global.json",
            "nuget.config"
        ];

        string[] missingOrEmpty = requiredFiles
            .Select(file => (FileName: file, Path: Path.Combine(root, file)))
            .Where(entry => !File.Exists(entry.Path) || new FileInfo(entry.Path).Length == 0)
            .Select(entry => entry.FileName)
            .ToArray();

        missingOrEmpty.ShouldBeEmpty();
    }

    [Fact]
    public void NuGetConfigurationUsesPublicSourceWithoutCredentials()
    {
        string root = RepositoryRoot();
        string nugetConfigPath = Path.Combine(root, "nuget.config");
        string content = File.ReadAllText(nugetConfigPath);
        XDocument nugetConfig = XDocument.Parse(content);

        string[] sourceUrls = DescendantsByLocalName(nugetConfig, "packageSources")
            .SelectMany(packageSources => DescendantsByLocalName(packageSources, "add"))
            .Select(source => ((string?)source.Attribute("value")) ?? string.Empty)
            .ToArray();

        sourceUrls.ShouldBe(["https://api.nuget.org/v3/index.json"]);

        // Forbid any element that carries credentials or per-feed authentication.
        DescendantsByLocalName(nugetConfig, "packageSourceCredentials").ShouldBeEmpty();
        DescendantsByLocalName(nugetConfig, "apikeys").ShouldBeEmpty();
        DescendantsByLocalName(nugetConfig, "clientCertificates").ShouldBeEmpty();

        // Forbid inline user:password@ credentials in any source URL.
        Regex inlineUrlCredentials = new(@"://[^/@\s]+:[^@\s]+@", RegexOptions.Compiled);
        foreach (string url in sourceUrls)
        {
            inlineUrlCredentials.IsMatch(url).ShouldBeFalse($"NuGet source URL embeds credentials: {url}");
        }

        // Forbid machine-specific path interpolation that would tie the config to one developer's machine.
        string[] machinePathMarkers = ["%APPDATA%", "%LOCALAPPDATA%", "%USERPROFILE%", "$HOME"];
        foreach (string marker in machinePathMarkers)
        {
            content.ShouldNotContain(marker, Case.Insensitive);
        }
    }

    [Fact]
    public void SubmodulePolicyIsDiscoverableAndForbidsRecursiveDefaultSetup()
    {
        string root = RepositoryRoot();
        string[] declaredRootSubmodules = ReadAndValidateRootSubmodulePaths(Path.Combine(root, ".gitmodules"));
        string[] trackedGitlinks = ReadTrackedGitlinkPaths(root);
        ValidateGitlinksMatchGitmodules(declaredRootSubmodules, trackedGitlinks);

        // Every root submodule parsed from .gitmodules must be consistently excluded from policy-document scanning.
        foreach (string submodule in declaredRootSubmodules)
        {
            string sampleSubmoduleDoc = Path.Combine(root, submodule.Replace('/', Path.DirectorySeparatorChar), "README.md");
            IsPolicyDocument(root, sampleSubmoduleDoc, declaredRootSubmodules)
                .ShouldBeFalse($"Declared root submodule '{submodule}' must be excluded from Folders policy document scanning.");
        }

        string[] universalPolicyDocuments =
        [
            "AGENTS.md",
            "CLAUDE.md",
            ".github/copilot-instructions.md",
        ];
        string[] repositorySetupDocuments =
        [
            "README.md",
            "tests/README.md",
        ];

        foreach (string document in universalPolicyDocuments)
        {
            string path = Path.Combine(root, document.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(path).ShouldBeTrue($"{document} should exist at the repository root or under tests/.");

            string content = File.ReadAllText(path);
            ContainsFoldersSpecificInitCommand(content, declaredRootSubmodules).ShouldBeFalse(
                $"{document} is a universal entry point and must not document the Folders-specific root submodule init command.");
            ContainsRecursiveInitProhibition(content).ShouldBeTrue(
                $"{document} must document that recursive submodule init is forbidden by default.");
        }

        foreach (string document in repositorySetupDocuments)
        {
            string path = Path.Combine(root, document.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(path).ShouldBeTrue($"{document} should exist at the repository root or under tests/.");

            string content = File.ReadAllText(path);
            ContainsCanonicalInitCommand(content, declaredRootSubmodules).ShouldBeTrue(
                $"{document} must document the canonical root submodule init command listing all of: {string.Join(", ", declaredRootSubmodules)}.");
            ContainsRecursiveInitProhibition(content).ShouldBeTrue(
                $"{document} must document that recursive submodule init is forbidden by default.");
        }

        string[] violations = PolicyDocumentPaths(root, declaredRootSubmodules)
            .SelectMany(path => RecursiveDefaultSetupViolations(path)
                .Select(line => $"{Normalize(Path.GetRelativePath(root, path))}:{line.LineNumber}: {line.Text}"))
            .ToArray();

        violations.ShouldBeEmpty();
    }

    [Fact]
    public void SubmodulePolicyGuardsRejectNestedSubmodulesMissingGitlinksAndForbiddenRecursiveDirectives()
    {
        // 1. Nested, non-references, traversal, duplicate, or empty .gitmodules paths fail closed.
        Should.Throw<ShouldAssertException>(() => ValidateRootSubmodulePaths([]));
        Should.Throw<ShouldAssertException>(() => ValidateRootSubmodulePaths(["references/Hexalith.Tenants/references/Hexalith.Builds"]));
        Should.Throw<ShouldAssertException>(() => ValidateRootSubmodulePaths(["Hexalith.Outside"]));
        Should.Throw<ShouldAssertException>(() => ValidateRootSubmodulePaths(["references/../Hexalith.Outside"]));
        Should.Throw<ShouldAssertException>(() => ValidateRootSubmodulePaths(["references/Hexalith.Builds", "references/hexalith.builds"]));

        // 2. Missing root submodule or undeclared gitlink fails closed.
        string[] declared = ["references/Hexalith.Builds", "references/Hexalith.McpCli"];
        Should.NotThrow(() => ValidateGitlinksMatchGitmodules(declared, declared));
        Should.Throw<ShouldAssertException>(() => ValidateGitlinksMatchGitmodules(declared, ["references/Hexalith.Builds"]));
        Should.Throw<ShouldAssertException>(() => ValidateGitlinksMatchGitmodules(
            declared,
            ["references/Hexalith.Builds", "references/Hexalith.McpCli", "references/Hexalith.Rogue"]));

        // 3. Dynamic .gitmodules exclusion excludes every declared references/<submodule>/ while catching
        //    forbidden --recursive directives in Folders policy documents.
        string tempRoot = Path.Combine(Path.GetTempPath(), $"folders-submodule-guard-{Guid.NewGuid():N}");
        try
        {
            string[] syntheticSubmodules = ["references/Hexalith.CiCd", "references/Hexalith.McpCli"];
            string docsDir = Path.Combine(tempRoot, "docs");
            string mcpCliDir = Path.Combine(tempRoot, "references", "Hexalith.McpCli");
            Directory.CreateDirectory(docsDir);
            Directory.CreateDirectory(mcpCliDir);

            string badPolicyDoc = Path.Combine(docsDir, "setup.md");
            File.WriteAllLines(badPolicyDoc,
            [
                "# Developer Setup",
                "git submodule update --init --recursive",
            ]);
            string submoduleDoc = Path.Combine(mcpCliDir, "README.md");
            File.WriteAllLines(submoduleDoc,
            [
                "# Submodule doc",
                "git submodule update --init --recursive",
            ]);

            IsPolicyDocument(tempRoot, submoduleDoc, syntheticSubmodules).ShouldBeFalse();
            IsPolicyDocument(tempRoot, badPolicyDoc, syntheticSubmodules).ShouldBeTrue();

            string[] violations = PolicyDocumentPaths(tempRoot, syntheticSubmodules)
                .SelectMany(path => RecursiveDefaultSetupViolations(path)
                    .Select(line => $"{Normalize(Path.GetRelativePath(tempRoot, path))}:{line.LineNumber}: {line.Text}"))
                .ToArray();

            violations.ShouldBe(["docs/setup.md:2: git submodule update --init --recursive"]);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void RecursiveSubmoduleViolationDetectionDoesNotTreatBroadNearbyWordingAsExemption()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"submodule-policy-{Guid.NewGuid():N}.md");
        try
        {
            File.WriteAllLines(tempPath,
            [
                "# Setup",
                "Nested submodules exist in some sibling modules.",
                "Run this default setup command:",
                "git submodule update --init --recursive",
            ]);

            RecursiveDefaultSetupViolations(tempPath)
                .Select(violation => violation.LineNumber)
                .ShouldContain(4);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Theory]
    [InlineData("```", "", true)]
    [InlineData("~~~", "", true)]
    [InlineData("```", "Run this default setup command:\n", false)]
    [InlineData("```", "Avoid large downloads during setup.\n", false)]
    public void DisplayedRecursiveCommandRequiresAnAdjacentWarning(string fence, string interveningProse, bool hasWarning)
    {
        string content = $"# Setup\nDo not use:\n{interveningProse}\n{fence}text\ngit submodule update --init --recursive\n{fence}\n";
        string tempPath = Path.Combine(Path.GetTempPath(), $"submodule-policy-{Guid.NewGuid():N}.md");
        try
        {
            File.WriteAllText(tempPath, content);

            ContainsRecursiveInitProhibition(content).ShouldBe(hasWarning);
            RecursiveDefaultSetupViolations(tempPath).Count().ShouldBe(hasWarning ? 0 : 1);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    [Fact]
    public void CanonicalInitCommandSupportsBashPowerShellAndCmdContinuations()
    {
        string[] declaredRootSubmodules = ReadAndValidateRootSubmodulePaths(Path.Combine(RepositoryRoot(), ".gitmodules"));

        foreach (char marker in new[] { '\\', '`', '^' })
        {
            ContainsCanonicalInitCommand(CanonicalInitCommandWithContinuation(declaredRootSubmodules, marker), declaredRootSubmodules)
                .ShouldBeTrue($"Continuation marker '{marker}' should preserve the canonical command.");
        }

        string fencedCommand = $"```text\n{CanonicalInitCommand(declaredRootSubmodules)}\n```";
        ContainsCanonicalInitCommand(fencedCommand, declaredRootSubmodules)
            .ShouldBeTrue("Markdown fences must not be joined as PowerShell continuations.");

        string reversedCommand = CanonicalInitCommand(declaredRootSubmodules.Reverse());
        ContainsCanonicalInitCommand(reversedCommand, declaredRootSubmodules)
            .ShouldBeTrue("Canonical root operands are order-insensitive.");

        string quotedCommand = CanonicalInitCommand(declaredRootSubmodules.Select(module => $"\"{module}\""));
        ContainsCanonicalInitCommand(quotedCommand, declaredRootSubmodules)
            .ShouldBeTrue("Unambiguous quoted root operands should be normalized.");
    }

    [Fact]
    public void CanonicalInitCommandRejectsUnsafeAndNonCanonicalVariants()
    {
        string[] declaredRootSubmodules = ReadAndValidateRootSubmodulePaths(Path.Combine(RepositoryRoot(), ".gitmodules"));
        string operands = string.Join(" ", declaredRootSubmodules);
        string canonical = CanonicalInitCommand(declaredRootSubmodules);
        string nestedOperands = string.Join(
            " ",
            declaredRootSubmodules.Select((module, index) => index == 0 ? $"{module}/nested" : module));
        string trailingSlashOperands = string.Join(" ", declaredRootSubmodules.Select(module => $"{module}/"));
        string[] unsafeCommands =
        [
            $"git submodule update --init {operands}",
            $"git submodule update --init --CHECKOUT {operands}",
            $"git submodule update --init {operands} --checkout",
            $"{canonical} --checkout",
            $"git submodule update --init --checkout {operands} --checkout",
            $"{canonical} --remote",
            $"{canonical} --recursive",
            $"{canonical} --recurse-submodules",
            $"{canonical} --merge",
            $"{canonical} --rebase",
            $"{canonical} --init",
            $"{canonical} {declaredRootSubmodules[0]}",
            $"git submodule update --init --checkout {nestedOperands}",
            $"git submodule update --init --checkout {trailingSlashOperands}",
            $"git submodule update --init --remote {operands}",
            $"git submodule update --init --recursive {operands}",
            $"git submodule update --init --recurse-submodules {operands}",
            $"git submodule update --init submodule.recurse=true {operands}",
            $"git -c submodule.recurse=true submodule update --init {operands}",
            $"git submodule update --init arbitrary-operand {operands}",
            $"{canonical} references/Hexalith.Extra",
            $"git submodule update --init {nestedOperands}",
            $"git submodule update --init {trailingSlashOperands}",
            $"{canonical} # setup comment",
            $"Run {canonical}",
            $"{canonical}; echo done",
            $"git submodule update --init\n{operands}",
        ];

        foreach (string command in unsafeCommands)
        {
            ContainsCanonicalInitCommand(command, declaredRootSubmodules)
                .ShouldBeFalse($"Strict canonical detection accepted: {command}");
        }
    }

    [Fact]
    public void FoldersSpecificInitCommandDetectionFindsCommandsWithInvalidExtras()
    {
        string[] declaredRootSubmodules = ReadAndValidateRootSubmodulePaths(Path.Combine(RepositoryRoot(), ".gitmodules"));
        string withExtraPath = $"{CanonicalInitCommand(declaredRootSubmodules)} references/Hexalith.Extra";
        string trailingSlashOperands = string.Join(" ", declaredRootSubmodules.Select(module => $"{module}/"));
        string withOptionsAndOperands =
            $"git submodule update --remote --init arbitrary-operand {trailingSlashOperands} references/Invalid.Extra";
        string withGitConfigOption =
            $"git -c submodule.recurse=true submodule update --init {string.Join(" ", declaredRootSubmodules)}";

        ContainsFoldersSpecificInitCommand(withExtraPath, declaredRootSubmodules).ShouldBeTrue();
        ContainsFoldersSpecificInitCommand(withOptionsAndOperands, declaredRootSubmodules).ShouldBeTrue();
        ContainsFoldersSpecificInitCommand(withGitConfigOption, declaredRootSubmodules).ShouldBeTrue();
        ContainsFoldersSpecificInitCommand($"Run {withExtraPath}", declaredRootSubmodules).ShouldBeTrue();
        ContainsFoldersSpecificInitCommand($"- {withExtraPath}", declaredRootSubmodules).ShouldBeTrue();
        ContainsFoldersSpecificInitCommand($"sudo {withExtraPath}", declaredRootSubmodules).ShouldBeTrue();
        ContainsFoldersSpecificInitCommand($"# {withExtraPath}", declaredRootSubmodules).ShouldBeTrue();
        ContainsCanonicalInitCommand(withExtraPath, declaredRootSubmodules).ShouldBeFalse();
        ContainsCanonicalInitCommand(withOptionsAndOperands, declaredRootSubmodules).ShouldBeFalse();
        ContainsCanonicalInitCommand(withGitConfigOption, declaredRootSubmodules).ShouldBeFalse();
    }

    [Fact]
    public void RecursiveInitProhibitionRequiresDirectedSubmoduleWarning()
    {
        string[] accepted =
        [
            "Never use recursive or remote submodule updates by default.",
            "Do not run recursive submodule initialization unless nested submodule work is explicitly requested.",
            "Do not use:\n\n```text\ngit submodule update --init --recursive\n```",
        ];
        string[] rejected =
        [
            "Never initialize submodules without --recursive.",
            "Never initialize a submodule without --recursive.",
            "Do not avoid recursive submodule initialization.",
            "Never prohibit recursive submodule updates.",
            "Never use recursive algorithms when selecting a submodule.",
            "Never expose credentials\nRecursive submodule updates are supported.",
            "Never use recursive filesystem scans.\ngit submodule update --init --recursive",
            "Recursive submodule updates can be slow.",
            "git submodule update --init --recursive",
        ];

        foreach (string content in accepted)
        {
            ContainsRecursiveInitProhibition(content).ShouldBeTrue($"Expected a directed prohibition: {content}");
        }
        foreach (string content in rejected)
        {
            ContainsRecursiveInitProhibition(content).ShouldBeFalse($"Expected no directed prohibition: {content}");
        }
    }

    [Fact]
    public void CopilotUnsafeRecursiveCommandRemainsViolationDespiteLaterProhibition()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"copilot-submodule-policy-{Guid.NewGuid():N}");
        try
        {
            string copilotDirectory = Path.Combine(tempRoot, ".github");
            Directory.CreateDirectory(copilotDirectory);
            string copilotPath = Path.Combine(copilotDirectory, "copilot-instructions.md");
            File.WriteAllLines(copilotPath,
            [
                "# Setup",
                "git submodule update --init --recursive",
                string.Empty,
                "Never use recursive or remote submodule updates by default.",
            ]);

            ContainsRecursiveInitProhibition(File.ReadAllText(copilotPath)).ShouldBeTrue();
            string[] violations = PolicyDocumentPaths(tempRoot, [])
                .SelectMany(path => RecursiveDefaultSetupViolations(path)
                    .Select(line => $"{Normalize(Path.GetRelativePath(tempRoot, path))}:{line.LineNumber}: {line.Text}"))
                .ToArray();

            violations.Any(violation => violation.StartsWith(".github/copilot-instructions.md:2:", StringComparison.OrdinalIgnoreCase))
                .ShouldBeTrue("A later prohibition must not exempt an earlier unsafe Copilot setup command.");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// Ensures that the tracked Git inventory does not re-accrete forbidden local cache, temporary, or BMAD backup litter.
    /// </summary>
    [Fact]
    public void TrackedRepositoryInventoryContainsNoForbiddenLitter()
    {
        string root = RepositoryRoot();
        string[] trackedPaths = ReadTrackedRepositoryPaths(root);
        trackedPaths.ShouldNotBeEmpty("git ls-files -z returned an empty tracked inventory.");

        string[] violations = FindForbiddenTrackedLitterPaths(trackedPaths);

        violations.ShouldBeEmpty(
            $"Tracked repository inventory contains forbidden litter paths: {string.Join(", ", violations)}");
    }

    /// <summary>
    /// Verifies that forbidden tracked litter detection flags synthetic litter across all guarded patterns while allowing normal files.
    /// </summary>
    [Fact]
    public void ForbiddenTrackedLitterDetectionFlagsSyntheticLitterAndAllowsNormalFiles()
    {
        string[] syntheticInventory =
        [
            "src/foo.lscache",
            "tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj.LSCACHE",
            "_tmp-scratch.txt",
            "_tmp_review_1_11_followup.diff",
            "sub/_tmp_out/a.log",
            "docs/_TMP_notes/draft.md",
            "_bmad/config.bak",
            "_bmad/nested/file.bak",
            "_bmad/deep/sub/config.BAK",
            "src/Hexalith.Folders/Foo.cs",
            "src/Hexalith.Folders/Foo_tmp.cs",
            "_bmad/core/config.yaml",
            "_bmad-output/notes.bak",
            "docs/tmp/design.md",
        ];

        string[] flagged = FindForbiddenTrackedLitterPaths(syntheticInventory);

        flagged.ShouldBe(
        [
            "_bmad/config.bak",
            "_bmad/deep/sub/config.BAK",
            "_bmad/nested/file.bak",
            "_tmp-scratch.txt",
            "_tmp_review_1_11_followup.diff",
            "docs/_TMP_notes/draft.md",
            "src/foo.lscache",
            "sub/_tmp_out/a.log",
            "tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj.LSCACHE",
        ]);
    }

    private static void ValidateSolutionAndProjectInventory(
        IReadOnlyCollection<string> policyProjects,
        IReadOnlyCollection<string> discoveredProjects,
        IReadOnlyCollection<string> trackedProjects,
        IReadOnlyCollection<string> solutionProjects,
        IReadOnlyCollection<string> ciSolutionProjects,
        IReadOnlyCollection<string> declaredSubmodules)
    {
        string[] orderedPolicy = policyProjects.Order(StringComparer.Ordinal).ToArray();
        orderedPolicy.ShouldNotBeEmpty("tests/fixtures/scaffold-project-references.xml must declare at least one project.");
        orderedPolicy.Distinct(StringComparer.Ordinal).Count().ShouldBe(
            orderedPolicy.Length,
            "Authoritative project inventory must not contain duplicate paths.");
        orderedPolicy.ShouldAllBe(path =>
            (path.StartsWith("samples/", StringComparison.Ordinal)
                || path.StartsWith("src/", StringComparison.Ordinal)
                || path.StartsWith("tests/", StringComparison.Ordinal))
            && path.EndsWith(".csproj", StringComparison.Ordinal));

        discoveredProjects.Order(StringComparer.Ordinal).ToArray().ShouldBe(
            orderedPolicy,
            "Every .csproj on disk under samples/, src/, and tests/ must match tests/fixtures/scaffold-project-references.xml.");
        trackedProjects.Order(StringComparer.Ordinal).ToArray().ShouldBe(
            orderedPolicy,
            "Every tracked .csproj under samples/, src/, and tests/ must match tests/fixtures/scaffold-project-references.xml.");

        string[] orderedSolution = solutionProjects.Order(StringComparer.Ordinal).ToArray();
        orderedSolution.Distinct(StringComparer.Ordinal).Count().ShouldBe(
            orderedSolution.Length,
            "Hexalith.Folders.slnx must not contain duplicate project entries.");
        orderedSolution.ShouldAllBe(path =>
            !string.IsNullOrWhiteSpace(path)
            && !path.Contains("..", StringComparison.Ordinal)
            && path.EndsWith(".csproj", StringComparison.Ordinal));

        string[] solutionSubmoduleProjects = orderedSolution
            .Where(static path => path.StartsWith("references/", StringComparison.Ordinal))
            .ToArray();
        string[] solutionFoldersProjects = orderedSolution
            .Where(static path => !path.StartsWith("references/", StringComparison.Ordinal))
            .ToArray();

        string[] declaredPrefixes = declaredSubmodules
            .Select(static submodule => $"{submodule}/")
            .ToArray();
        foreach (string submoduleProject in solutionSubmoduleProjects)
        {
            declaredPrefixes.Any(prefix => submoduleProject.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ShouldBeTrue($"Solution project '{submoduleProject}' does not belong to a root submodule declared in .gitmodules.");
            submoduleProject.Contains("/references/", StringComparison.OrdinalIgnoreCase)
                .ShouldBeFalse($"Solution project '{submoduleProject}' must not point into a nested submodule.");
        }

        foreach (string helper in NonSolutionHelperProjects)
        {
            orderedPolicy.ShouldContain(helper, $"Documented non-solution helper '{helper}' must remain declared in scaffold-project-references.xml.");
            solutionFoldersProjects.ShouldNotContain(helper, $"Non-solution helper '{helper}' is now in Hexalith.Folders.slnx; remove it from NonSolutionHelperProjects.");
        }

        string[] expectedSolutionFoldersProjects = orderedPolicy
            .Where(path => !NonSolutionHelperProjects.Contains(path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        solutionFoldersProjects.ShouldBe(
            expectedSolutionFoldersProjects,
            "Folders-owned projects in Hexalith.Folders.slnx must match tests/fixtures/scaffold-project-references.xml (excluding documented non-solution helpers) with zero missing or orphaned entries.");

        string[] orderedCiSolution = ciSolutionProjects.Order(StringComparer.Ordinal).ToArray();
        orderedCiSolution.ShouldAllBe(path => !path.StartsWith("references/", StringComparison.Ordinal));
        orderedCiSolution.ShouldBe(
            solutionFoldersProjects,
            "Hexalith.Folders.CI.slnx must match the Folders-owned project inventory in Hexalith.Folders.slnx.");
    }

    private static void ValidateForbiddenReferences(IReadOnlyDictionary<string, HashSet<string>> references)
    {
        string[] forbiddenFromContracts =
        [
            "Hexalith.Folders",
            "Hexalith.Folders.Server",
            "Hexalith.Folders.Client",
            "Hexalith.Folders.Cli",
            "Hexalith.Folders.Mcp",
            "Hexalith.Folders.UI",
            "Hexalith.Folders.Workers",
            "Hexalith.Folders.Aspire",
            "Hexalith.Folders.AppHost",
            "Hexalith.Folders.Testing",
        ];
        HashSet<string> contractsRefs = RequireReferences(references, "Hexalith.Folders.Contracts");
        foreach (string forbidden in forbiddenFromContracts)
        {
            contractsRefs.ShouldNotContain(forbidden);
        }

        string[] forbiddenFromClient =
        [
            "Hexalith.Folders.Server",
            "Hexalith.Folders.UI",
            "Hexalith.Folders.Cli",
            "Hexalith.Folders.Mcp",
            "Hexalith.Folders.Workers",
            "Hexalith.Folders.AppHost",
        ];
        HashSet<string> clientRefs = RequireReferences(references, "Hexalith.Folders.Client");
        foreach (string forbidden in forbiddenFromClient)
        {
            clientRefs.ShouldNotContain(forbidden);
        }

        foreach (string adapter in new[] { "Hexalith.Folders.Cli", "Hexalith.Folders.Mcp", "Hexalith.Folders.UI" })
        {
            HashSet<string> adapterRefs = RequireReferences(references, adapter);
            adapterRefs.ShouldNotContain("Hexalith.Folders");
            adapterRefs.ShouldNotContain("Hexalith.Folders.Server");
            adapterRefs.ShouldNotContain("Hexalith.Folders.Workers");
            adapterRefs.ShouldNotContain("Hexalith.Folders.AppHost");
        }

        // Story 10.5 (Option B): Hexalith.Folders.Server is the ONE non-Worker project allowed to reference the
        // Memories client/contracts, for the authorized read-only search facade (mirrors Hexalith.Tenants.UI).
        // Every other Folders project stays Memories-free and reaches the facade only through the generated SDK.
        string[] foldersProjectsForbiddenFromMemoriesClient =
        [
            "Hexalith.Folders.Contracts",
            "Hexalith.Folders",
            "Hexalith.Folders.Client",
            "Hexalith.Folders.Cli",
            "Hexalith.Folders.Mcp",
            "Hexalith.Folders.UI",
            "Hexalith.Folders.Testing",
            "Hexalith.Folders.Aspire",
            "Hexalith.Folders.AppHost",
        ];
        string[] forbiddenMemoriesClientReferences =
        [
            "Hexalith.Memories.Client.Rest",
            "Hexalith.Memories.Contracts",
        ];
        foreach (string project in foldersProjectsForbiddenFromMemoriesClient)
        {
            HashSet<string> projectRefs = RequireReferences(references, project);
            foreach (string forbidden in forbiddenMemoriesClientReferences)
            {
                projectRefs.ShouldNotContain(forbidden, $"{project} must not reference {forbidden}; Memories client dependencies are isolated to Hexalith.Folders.Workers (producer) and Hexalith.Folders.Server (Story 10.5 read facade).");
            }
        }
    }

    private static void ValidateGlobalJsonSdkPolicy(JsonElement rootElement, string expectedTargetFramework)
    {
        JsonElement sdk = rootElement.GetProperty("sdk");
        string? version = sdk.GetProperty("version").GetString();
        version.ShouldNotBeNullOrWhiteSpace("global.json must pin an explicit .NET SDK version.");
        Match sdkMatch = NonPrereleaseSdkVersionPattern.Match(version!);
        sdkMatch.Success
            .ShouldBeTrue($"global.json SDK version '{version}' must be a non-prerelease MAJOR.MINOR.PATCH version.");
        sdk.GetProperty("rollForward").GetString().ShouldBe("latestPatch");
        sdk.GetProperty("allowPrerelease").GetBoolean().ShouldBeFalse();

        string sdkTargetFramework = $"net{sdkMatch.Groups["major"].Value}.{sdkMatch.Groups["minor"].Value}";
        sdkTargetFramework.ShouldBe(
            expectedTargetFramework,
            $"global.json SDK version '{version}' ({sdkTargetFramework}) must align with root Directory.Build.props <TargetFramework> '{expectedTargetFramework}'.");
    }

    private static string ValidateRootBuildPropsPolicy(XDocument buildProps)
    {
        DescendantsByLocalName(buildProps, "TargetFrameworks").ShouldBeEmpty(
            "Root Directory.Build.props must declare a single <TargetFramework>, not <TargetFrameworks>.");
        string targetFramework = DescendantsByLocalName(buildProps, "TargetFramework").Single().Value.Trim();
        RootTargetFrameworkPattern.IsMatch(targetFramework)
            .ShouldBeTrue($"Root <TargetFramework> '{targetFramework}' must match net<major>.<minor>.");

        DescendantsByLocalName(buildProps, "Nullable").Single().Value.ShouldBe("enable");
        DescendantsByLocalName(buildProps, "ImplicitUsings").Single().Value.ShouldBe("enable");
        DescendantsByLocalName(buildProps, "TreatWarningsAsErrors").Single().Value.ShouldBe("true");
        DescendantsByLocalName(buildProps, "LangVersion").Single().Value.ShouldBe("latest");
        return targetFramework;
    }

    private static void ValidateAppHostNoWarnPolicy(XDocument appHostProject)
    {
        XElement noWarn = DescendantsByLocalName(appHostProject, "NoWarn").Single();
        noWarn.Attribute("Condition").ShouldBeNull();
        noWarn.Parent.ShouldNotBeNull().Attribute("Condition").ShouldBeNull();

        string rawValue = noWarn.Value;
        rawValue.ShouldNotContain(",", Case.Sensitive, "AppHost <NoWarn> must use semicolon delimiters only and never smuggle comma-separated warnings.");

        string[] rawTokens = rawValue.Split(';');
        rawTokens.ShouldAllBe(
            static token => !string.IsNullOrWhiteSpace(token),
            "AppHost <NoWarn> must not contain empty semicolon-delimited tokens.");

        HashSet<string> tokens = new(StringComparer.Ordinal);
        foreach (string token in rawTokens.Select(static token => token.Trim()))
        {
            tokens.Add(token).ShouldBeTrue($"AppHost <NoWarn> contains duplicate warning token '{token}'.");
        }

        foreach (string requiredToken in RequiredAppHostNoWarnTokens)
        {
            tokens.ShouldContain(
                requiredToken,
                $"AppHost <NoWarn> must preserve '{requiredToken}' in its semicolon-delimited token set.");
        }

        tokens.SetEquals(RequiredAppHostNoWarnTokens).ShouldBeTrue(
            $"AppHost <NoWarn> contains unauthorized suppression token(s): [{string.Join(", ", tokens.Except(RequiredAppHostNoWarnTokens, StringComparer.Ordinal).Order(StringComparer.Ordinal))}].");
    }

    private static string ResolveCatalogPackageVersion(XDocument catalogProps, string packageId)
    {
        string? version = (string?)DescendantsByLocalName(catalogProps, "PackageVersion")
            .Single(package => string.Equals((string?)package.Attribute("Include"), packageId, StringComparison.Ordinal))
            .Attribute("Version");
        version.ShouldNotBeNullOrWhiteSpace($"Builds catalog must declare a non-empty Version for '{packageId}'.");
        return version!;
    }

    private static void ValidateFoldersPackageVersionExceptions(
        JsonElement exceptionInventoryRoot,
        string root,
        XDocument catalogProps)
    {
        JsonElement[] foldersExceptions = exceptionInventoryRoot
            .GetProperty("exceptions")
            .EnumerateArray()
            .Where(entry => entry.TryGetProperty("owner", out JsonElement owner)
                && string.Equals(owner.GetString(), "Hexalith.Folders", StringComparison.Ordinal))
            .ToArray();

        foldersExceptions.ShouldNotBeEmpty(
            "package-version-exceptions.json must record Hexalith.Folders CPM-incompatible exceptions (such as Aspire.AppHost.Sdk).");

        bool coversAppHostSdk = false;
        foreach (JsonElement entry in foldersExceptions)
        {
            string kind = RequiredNonEmptyJsonString(entry, "kind");
            string owner = RequiredNonEmptyJsonString(entry, "owner");
            string path = Normalize(RequiredNonEmptyJsonString(entry, "path"));
            string id = RequiredNonEmptyJsonString(entry, "id");
            string version = RequiredNonEmptyJsonString(entry, "version");
            _ = RequiredNonEmptyJsonString(entry, "rationale");
            string alignmentRule = RequiredNonEmptyJsonString(entry, "alignmentRule");

            owner.ShouldBe("Hexalith.Folders");
            AllowedPackageVersionExceptionAlignmentRules.ShouldContain(
                alignmentRule,
                $"Package version exception '{id}' declares unsupported alignmentRule '{alignmentRule}'.");
            string fullPath = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(fullPath).ShouldBeTrue($"Package version exception '{id}' references missing file '{path}'.");

            if (string.Equals(kind, "apphost-sdk", StringComparison.Ordinal))
            {
                alignmentRule.ShouldBe(
                    "exact-catalog-package",
                    $"AppHost SDK exception '{id}' at '{path}' must declare alignmentRule 'exact-catalog-package'.");
            }

            if (string.Equals(alignmentRule, "exact-catalog-package", StringComparison.Ordinal))
            {
                string catalogPackage = RequiredNonEmptyJsonString(entry, "catalogPackage");
                string catalogVersion = ResolveCatalogPackageVersion(catalogProps, catalogPackage);
                version.ShouldBe(
                    catalogVersion,
                    $"Package version exception '{id}' at '{path}' must stay aligned with catalog package '{catalogPackage}' ({catalogVersion}).");
            }
            else if (string.Equals(alignmentRule, "exact-manifest", StringComparison.Ordinal))
            {
                using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(fullPath));
                manifest.RootElement.ValueKind.ShouldBe(
                    JsonValueKind.Object,
                    $"Manifest '{path}' for exception '{id}' must be a JSON object.");
                manifest.RootElement.TryGetProperty("tools", out JsonElement tools)
                    .ShouldBeTrue($"Manifest '{path}' for exception '{id}' must declare a 'tools' object.");
                tools.ValueKind.ShouldBe(
                    JsonValueKind.Object,
                    $"Manifest '{path}' property 'tools' must be a JSON object.");
                tools.TryGetProperty(id, out JsonElement toolEntry)
                    .ShouldBeTrue($"Manifest '{path}' does not declare tool '{id}'.");
                toolEntry.ValueKind.ShouldBe(
                    JsonValueKind.Object,
                    $"Manifest '{path}' entry for tool '{id}' must be a JSON object.");
                string manifestVersion = RequiredNonEmptyJsonString(toolEntry, "version");
                manifestVersion.ShouldBe(
                    version,
                    $"Manifest '{path}' declares tool '{id}' at version '{manifestVersion}', expected '{version}'.");
            }

            if (string.Equals(kind, "apphost-sdk", StringComparison.Ordinal))
            {
                XDocument targetProject = XDocument.Load(fullPath);
                string? projectSdk = (string?)targetProject.Root?.Attribute("Sdk");
                projectSdk.ShouldBe(
                    $"{id}/{version}",
                    $"AppHost SDK exception at '{path}' must match the project Sdk attribute.");
                if (string.Equals(path, "src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj", StringComparison.Ordinal)
                    && string.Equals(id, "Aspire.AppHost.Sdk", StringComparison.Ordinal))
                {
                    coversAppHostSdk = true;
                }
            }
        }

        coversAppHostSdk.ShouldBeTrue(
            "package-version-exceptions.json must include an apphost-sdk entry for src/Hexalith.Folders.AppHost/Hexalith.Folders.AppHost.csproj.");
    }

    private static string RequiredNonEmptyJsonString(JsonElement element, string propertyName)
    {
        element.TryGetProperty(propertyName, out JsonElement property)
            .ShouldBeTrue($"Exception entry is missing required property '{propertyName}'.");
        property.ValueKind.ShouldBe(JsonValueKind.String, $"Exception entry property '{propertyName}' must be a string.");
        string? value = property.GetString();
        value.ShouldNotBeNullOrWhiteSpace($"Exception entry property '{propertyName}' must not be empty.");
        return value!;
    }

    private static string CanonicalInitCommand(IEnumerable<string> submodules) =>
        $"git submodule update --init --checkout {string.Join(" ", submodules)}";

    private static string CanonicalInitCommandWithContinuation(IReadOnlyList<string> submodules, char marker)
    {
        List<string> lines = [$"git submodule update --init --checkout {marker}"];
        for (int index = 0; index < submodules.Count; index++)
        {
            string suffix = index == submodules.Count - 1 ? string.Empty : $" {marker}";
            lines.Add($"  {submodules[index]}{suffix}");
        }
        return string.Join("\n", lines);
    }

    private static Dictionary<string, string[]> BuildProjectReferenceMap(string root) =>
        ScaffoldProjectReferencePolicy.ReadPolicyProjectPaths(root).ToDictionary(
            project => Path.GetFileNameWithoutExtension(project),
            project => ReadProjectReferenceNames(Path.Combine(root, project.Replace('/', Path.DirectorySeparatorChar))),
            StringComparer.Ordinal);

    private static HashSet<string> RequireReferences(IReadOnlyDictionary<string, HashSet<string>> references, string project)
    {
        if (!references.TryGetValue(project, out HashSet<string>? refs))
        {
            throw new ShouldAssertException($"Project '{project}' is missing from tests/fixtures/scaffold-project-references.xml.");
        }
        return refs;
    }

    private static string BuildsRepositoryRoot(string root)
    {
        string[] candidates = [Path.Combine(root, "references", "Hexalith.Builds"), Path.Combine(root, "..", "Hexalith.Builds")];
        return candidates.FirstOrDefault(candidate => File.Exists(Path.Combine(candidate, "Props", "Directory.Packages.props")))
            ?? throw new InvalidOperationException("The Builds package catalog was not found in the direct submodule or sibling root repository.");
    }

    private static string RepositoryRoot()
        => RepositoryTestPaths.FindRoot()
            ?? throw new InvalidOperationException("Repository root was not found.");

    private static string[] ReadSolutionProjectPaths(string root, string solutionFileName)
    {
        XDocument solution = XDocument.Load(Path.Combine(root, solutionFileName));
        return DescendantsByLocalName(solution, "Project")
            .Select(project => Normalize((string?)project.Attribute("Path") ?? string.Empty))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] ReadProjectReferenceNames(string projectPath)
    {
        XDocument project = XDocument.Load(projectPath);
        return DescendantsByLocalName(project, "ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(Normalize((string?)reference.Attribute("Include") ?? string.Empty)))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static XElement FindUniqueProjectReference(string projectPath, string target)
    {
        XDocument project = XDocument.Load(Path.Combine(RepositoryRoot(), projectPath));
        return DescendantsByLocalName(project, "ProjectReference")
            .Single(reference => string.Equals(
                Path.GetFileNameWithoutExtension(Normalize((string?)reference.Attribute("Include") ?? string.Empty)),
                target,
                StringComparison.Ordinal));
    }

    private static bool ProjectHasPackageReferenceVersion(string projectPath)
    {
        XDocument project = XDocument.Load(projectPath);
        return DescendantsByLocalName(project, "PackageReference").Any(reference => reference.Attribute("Version") is not null);
    }

    private static IEnumerable<string> FindLocalRootSettingOverrides(
        string relativePath,
        XDocument project,
        IEnumerable<string> driftingElements,
        string? allowedMatchingTargetFramework = null)
    {
        foreach (string element in driftingElements)
        {
            XElement[] occurrences = DescendantsByLocalName(project, element).ToArray();
            if (occurrences.Length == 0)
            {
                continue;
            }

            if (allowedMatchingTargetFramework is not null
                && string.Equals(element, "TargetFramework", StringComparison.OrdinalIgnoreCase)
                && occurrences.Length == 1
                && string.Equals(occurrences[0].Value.Trim(), allowedMatchingTargetFramework, StringComparison.Ordinal))
            {
                continue;
            }

            yield return $"{relativePath} defines <{element}> locally; root Directory.Build.props owns this setting.";
        }
    }

    private static IEnumerable<XElement> DescendantsByLocalName(XContainer container, string localName) =>
        container.Descendants().Where(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsCanonicalInitCommand(string content, IReadOnlyCollection<string> declaredRootSubmodules) =>
        JoinContinuationLines(content.Split('\n')).Any(line => IsCanonicalRootInitCommand(line.Text, declaredRootSubmodules));

    private static bool ContainsFoldersSpecificInitCommand(string content, IReadOnlyCollection<string> declaredRootSubmodules) =>
        JoinContinuationLines(content.Split('\n')).Any(line => IsFoldersSpecificInitCommand(line.Text, declaredRootSubmodules));

    private static bool IsCanonicalRootInitCommand(string command, IReadOnlyCollection<string> declaredRootSubmodules)
    {
        if (!TryTokenizeCommand(command, out string[] tokens)
            || tokens.Length != declaredRootSubmodules.Count + 5
            || !tokens[0].Equals("git", StringComparison.OrdinalIgnoreCase)
            || !tokens[1].Equals("submodule", StringComparison.OrdinalIgnoreCase)
            || !tokens[2].Equals("update", StringComparison.OrdinalIgnoreCase)
            || !tokens[3].Equals("--init", StringComparison.OrdinalIgnoreCase)
            || !tokens[4].Equals("--checkout", StringComparison.Ordinal))
        {
            return false;
        }

        HashSet<string> operands = new(tokens.Skip(5), StringComparer.OrdinalIgnoreCase);
        return operands.Count == declaredRootSubmodules.Count
            && operands.SetEquals(declaredRootSubmodules);
    }

    private static bool IsFoldersSpecificInitCommand(string command, IReadOnlyCollection<string> declaredRootSubmodules)
    {
        if (!TryTokenizeCommand(command, out string[] tokens)
            || tokens.Length < declaredRootSubmodules.Count + 4)
        {
            return false;
        }

        int gitIndex = Array.FindIndex(tokens, token => token.Equals("git", StringComparison.OrdinalIgnoreCase));
        if (gitIndex < 0)
        {
            return false;
        }

        int submoduleUpdateIndex = -1;
        for (int index = gitIndex + 1; index < tokens.Length - 1; index++)
        {
            if (tokens[index].Equals("submodule", StringComparison.OrdinalIgnoreCase)
                && tokens[index + 1].Equals("update", StringComparison.OrdinalIgnoreCase))
            {
                submoduleUpdateIndex = index;
                break;
            }
        }
        if (submoduleUpdateIndex < 0
            || !tokens.Skip(submoduleUpdateIndex + 2)
                .Any(token => token.Equals("--init", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        HashSet<string> operands = tokens.Skip(submoduleUpdateIndex + 2)
            .Select(NormalizeSubmoduleOperand)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return declaredRootSubmodules.All(operands.Contains);
    }

    private static bool TryTokenizeCommand(string command, out string[] tokens)
    {
        List<string> result = [];
        int index = 0;
        while (index < command.Length)
        {
            while (index < command.Length && char.IsWhiteSpace(command[index]))
            {
                index++;
            }
            if (index == command.Length)
            {
                break;
            }

            if (IsCommandSeparator(command[index]))
            {
                int separatorStart = index++;
                if (index < command.Length && command[index] == command[separatorStart])
                {
                    index++;
                }
                result.Add(command[separatorStart..index]);
                continue;
            }

            char quote = command[index] is '\'' or '"' ? command[index++] : '\0';
            int tokenStart = index;
            if (quote != '\0')
            {
                while (index < command.Length && command[index] != quote)
                {
                    index++;
                }
                if (index == command.Length || index == tokenStart)
                {
                    tokens = [];
                    return false;
                }

                result.Add(command[tokenStart..index]);
                index++;
                if (index < command.Length
                    && !char.IsWhiteSpace(command[index])
                    && !IsCommandSeparator(command[index]))
                {
                    tokens = [];
                    return false;
                }
                continue;
            }

            while (index < command.Length
                && !char.IsWhiteSpace(command[index])
                && !IsCommandSeparator(command[index]))
            {
                if (command[index] is '\'' or '"')
                {
                    tokens = [];
                    return false;
                }
                index++;
            }
            result.Add(command[tokenStart..index]);
        }

        tokens = result.ToArray();
        return tokens.Length > 0;
    }

    private static bool IsCommandSeparator(char value) => value is ';' or '|' or '&';

    private static string NormalizeSubmoduleOperand(string operand)
    {
        string normalized = Normalize(operand);
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }
        return normalized.TrimEnd('/');
    }

    private static bool ContainsRecursiveInitProhibition(string content)
    {
        bool hasDirectedProhibition = DirectedRecursiveSubmoduleProhibitionPattern.Matches(content)
            .Any(match => !InverseRecursiveSubmoduleProhibitionPattern.IsMatch(match.Value));
        if (hasDirectedProhibition)
        {
            return true;
        }

        LogicalLine[] logicalLines = JoinContinuationLines(content.Split('\n'));
        for (int index = 0; index < logicalLines.Length; index++)
        {
            LogicalLine line = logicalLines[index];
            if (ContainsRecursiveSubmoduleSetup(line.Text))
            {
                string precedingProse = PrecedingProseLine(logicalLines, index);
                if (DisplayedRecursiveCommandProhibitionPattern.IsMatch(precedingProse.Trim()))
                {
                    return true;
                }
                continue;
            }
        }

        return false;
    }

    private static string[] ReadAndValidateRootSubmodulePaths(string gitmodulesPath)
    {
        string[] paths = ReadGitmodulePaths(gitmodulesPath);
        ValidateRootSubmodulePaths(paths);
        return paths;
    }

    private static void ValidateRootSubmodulePaths(IEnumerable<string> paths)
    {
        string[] list = paths.ToArray();
        list.ShouldNotBeEmpty(".gitmodules must declare at least one root submodule under references/.");

        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in list)
        {
            path.ShouldNotBeNullOrWhiteSpace(".gitmodules contains an empty submodule path.");
            path.Contains("..", StringComparison.Ordinal)
                .ShouldBeFalse($".gitmodules submodule path '{path}' must not contain path traversal segments.");
            CanonicalRootSubmodulePathPattern.IsMatch(path)
                .ShouldBeTrue($".gitmodules submodule path '{path}' must be a direct root entry under references/<submodule> with no nested submodule paths.");
            seen.Add(path).ShouldBeTrue($".gitmodules declares duplicate submodule path '{path}'.");
        }
    }

    private static void ValidateGitlinksMatchGitmodules(
        IReadOnlyCollection<string> declaredRootSubmodules,
        IReadOnlyCollection<string> trackedGitlinks)
    {
        HashSet<string> declaredSet = new(declaredRootSubmodules, StringComparer.OrdinalIgnoreCase);
        HashSet<string> gitlinkSet = new(trackedGitlinks, StringComparer.OrdinalIgnoreCase);

        string[] missingFromGit = declaredSet.Except(gitlinkSet, StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] missingFromGitmodules = gitlinkSet.Except(declaredSet, StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToArray();

        missingFromGit.ShouldBeEmpty(
            $".gitmodules declares root submodules with no tracked gitlink entry: {string.Join(", ", missingFromGit)}");
        missingFromGitmodules.ShouldBeEmpty(
            $"Tracked gitlink entries are missing from .gitmodules: {string.Join(", ", missingFromGitmodules)}");
    }

    private static string[] ReadGitmodulePaths(string gitmodulesPath) =>
        File.ReadAllLines(gitmodulesPath)
            .Select(ParseGitmodulePath)
            .Where(path => path is not null)
            .Select(path => path!)
            .ToArray();

    private static string? ParseGitmodulePath(string line)
    {
        int separatorIndex = line.IndexOf('=');
        if (separatorIndex < 0
            || !line[..separatorIndex].Trim().Equals("path", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string path = line[(separatorIndex + 1)..].Trim();
        if (path.Length >= 2
            && path[0] is '\'' or '"'
            && path[^1] == path[0])
        {
            path = path[1..^1];
        }
        return Normalize(path).TrimEnd('/');
    }

    private static IEnumerable<string> PolicyDocumentPaths(string root, IReadOnlyCollection<string> declaredRootSubmodules)
    {
        string[] rootMarkdown = SafeEnumerate(root, "*.md", SearchOption.TopDirectoryOnly);
        string[] rootSetupScripts = new[] { "*.ps1", "*.sh", "*.cmd", "*.bat" }
            .SelectMany(pattern => SafeEnumerate(root, pattern, SearchOption.TopDirectoryOnly))
            .ToArray();
        string copilotInstructions = Path.Combine(root, ".github", "copilot-instructions.md");
        string[] copilotPolicyDocuments = File.Exists(copilotInstructions) ? [copilotInstructions] : [];

        string testsRoot = Path.Combine(root, "tests");
        string[] testsMarkdown = Directory.Exists(testsRoot)
            ? SafeEnumerate(testsRoot, "*.md", SearchOption.TopDirectoryOnly)
            : [];
        string[] testsScripts = Directory.Exists(testsRoot)
            ? new[] { "*.ps1", "*.sh", "*.cmd", "*.bat" }
                .SelectMany(pattern => SafeEnumerate(testsRoot, pattern, SearchOption.TopDirectoryOnly))
                .ToArray()
            : [];

        string docsRoot = Path.Combine(root, "docs");
        string[] docsDocuments = Directory.Exists(docsRoot)
            ? SafeEnumerate(docsRoot, "*.md", SearchOption.AllDirectories)
            : [];

        return rootMarkdown
            .Concat(rootSetupScripts)
            .Concat(copilotPolicyDocuments)
            .Concat(testsMarkdown)
            .Concat(testsScripts)
            .Concat(docsDocuments)
            .Where(path => IsPolicyDocument(root, path, declaredRootSubmodules));
    }

    private static string[] SafeEnumerate(string directory, string pattern, SearchOption option)
    {
        try
        {
            return Directory.EnumerateFiles(directory, pattern, option).ToArray();
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static bool IsPolicyDocument(string root, string path, IReadOnlyCollection<string> declaredRootSubmodules)
    {
        string relative = Normalize(Path.GetRelativePath(root, path));
        if (relative.StartsWith("_bmad", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (string submodule in declaredRootSubmodules)
        {
            string prefix = $"{Normalize(submodule).TrimEnd('/')}/";
            if (relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static IEnumerable<(int LineNumber, string Text)> RecursiveDefaultSetupViolations(string path)
    {
        LogicalLine[] logicalLines = JoinContinuationLines(File.ReadAllLines(path));

        for (int index = 0; index < logicalLines.Length; index++)
        {
            LogicalLine line = logicalLines[index];
            if (!ContainsRecursiveSubmoduleSetup(line.Text))
            {
                continue;
            }

            string precedingProse = PrecedingProseLine(logicalLines, index);
            if (!IsWarningOrNestedOptInContext(line.Text, precedingProse))
            {
                yield return (line.OriginalLineNumber, line.Text.Trim());
            }
        }
    }

    private readonly record struct LogicalLine(int OriginalLineNumber, string Text);

    private static LogicalLine[] JoinContinuationLines(string[] rawLines)
    {
        List<LogicalLine> result = [];
        StringBuilder buffer = new();
        int firstOriginalLine = -1;

        for (int i = 0; i < rawLines.Length; i++)
        {
            string raw = rawLines[i];
            string trimmedEnd = raw.TrimEnd();
            if (firstOriginalLine < 0)
            {
                firstOriginalLine = i + 1;
            }

            bool isMarkdownFence = trimmedEnd.TrimStart().StartsWith("```", StringComparison.Ordinal);
            bool hasContinuationMarker = trimmedEnd.Length > 0
                && trimmedEnd[^1] is '\\' or '`' or '^';
            if (!isMarkdownFence && hasContinuationMarker)
            {
                buffer.Append(trimmedEnd[..^1]).Append(' ');
                continue;
            }

            buffer.Append(raw);
            result.Add(new LogicalLine(firstOriginalLine, buffer.ToString()));
            buffer.Clear();
            firstOriginalLine = -1;
        }

        if (buffer.Length > 0)
        {
            result.Add(new LogicalLine(firstOriginalLine < 0 ? rawLines.Length : firstOriginalLine, buffer.ToString()));
        }

        return result.ToArray();
    }

    private static string PrecedingProseLine(LogicalLine[] lines, int violationIndex)
    {
        for (int i = violationIndex - 1; i >= 0; i--)
        {
            string trimmed = lines[i].Text.TrimStart();
            if (trimmed.StartsWith("# ", StringComparison.Ordinal)
                || trimmed.StartsWith("## ", StringComparison.Ordinal)
                || trimmed.StartsWith("### ", StringComparison.Ordinal)
                || trimmed.StartsWith("---", StringComparison.Ordinal))
            {
                break;
            }
            if (string.IsNullOrWhiteSpace(trimmed)
                || trimmed.StartsWith("```", StringComparison.Ordinal)
                || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                continue;
            }

            return trimmed;
        }

        return string.Empty;
    }

    private static readonly Regex[] RecursiveSetupPatterns =
    [
        // `git ... submodule ... --recursive` with arbitrary tokens (including global flags) in between.
        new(@"\bgit\b[\s\S]*?\bsubmodule\b[\s\S]*?--recursive\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        // Bare `--recurse-submodules` flag in any position (covers `git clone --recurse-submodules`).
        new(@"--recurse-submodules\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        // `submodule.recurse` git config key (equivalent recursive default mechanism).
        new(@"\bsubmodule\.recurse\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        // `submodule ... --recursive` without explicit `git` prefix (wrapper scripts, shell vars).
        new(@"\bsubmodule\b[\s\S]*?--recursive\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
    ];

    private static bool ContainsRecursiveSubmoduleSetup(string line) =>
        RecursiveSetupPatterns.Any(pattern => pattern.IsMatch(line));

    private static readonly string[] WarningContextKeywords =
    [
        "do not",
        "don't",
        "never",
        "avoid",
        "forbid",       // covers "forbidden", "forbids"
        "prohibit",     // covers "prohibited"
        "should not",
        "shouldn't",
        "must not",
        "mustn't",
        "deprecated",
        "discouraged",
        "not use",
    ];

    private static bool IsWarningOrNestedOptInContext(string commandLine, string precedingProse) =>
        ContainsRecursivePolicyWarning(commandLine)
        || DisplayedRecursiveCommandProhibitionPattern.IsMatch(precedingProse.Trim())
        || (precedingProse.Contains("submodule", StringComparison.OrdinalIgnoreCase)
            && (precedingProse.Contains("recursive", StringComparison.OrdinalIgnoreCase)
                || precedingProse.Contains("nested", StringComparison.OrdinalIgnoreCase))
            && ContainsRecursivePolicyWarning(precedingProse));

    private static bool ContainsRecursivePolicyWarning(string context)
    {
        if (string.IsNullOrWhiteSpace(context))
        {
            return false;
        }

        bool directWarning = WarningContextKeywords.Any(keyword => context.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        bool explicitNestedOptIn = context.Contains("nested submodule", StringComparison.OrdinalIgnoreCase)
            && context.Contains("explicit", StringComparison.OrdinalIgnoreCase);

        return directWarning || explicitNestedOptIn || context.Contains("user-requested", StringComparison.OrdinalIgnoreCase);
    }

    private static string[] ReadTrackedRepositoryProjectPaths(string root) =>
        ReadTrackedRepositoryPaths(root)
            .Select(Normalize)
            .Where(static path =>
                (path.StartsWith("samples/", StringComparison.Ordinal)
                    || path.StartsWith("src/", StringComparison.Ordinal)
                    || path.StartsWith("tests/", StringComparison.Ordinal))
                && path.EndsWith(".csproj", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string[] ReadTrackedGitlinkPaths(string root)
    {
        string output = RunGitCommand(root, ["ls-files", "--stage", "-z"]);
        List<string> gitlinks = [];
        foreach (string entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            int tabIndex = entry.IndexOf('\t');
            if (tabIndex <= 0)
            {
                continue;
            }

            if (entry.StartsWith("160000 ", StringComparison.Ordinal))
            {
                gitlinks.Add(Normalize(entry[(tabIndex + 1)..]).TrimEnd('/'));
            }
        }

        return gitlinks.Order(StringComparer.Ordinal).ToArray();
    }

    private static string[] ReadTrackedRepositoryPaths(string root) =>
        RunGitCommand(root, ["ls-files", "-z"])
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private static string RunGitCommand(string root, IReadOnlyList<string> arguments)
    {
        ProcessStartInfo startInfo = new("git")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string variable in GitEnvironmentOverrideVariables)
        {
            startInfo.Environment.Remove(variable);
        }

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start git {string.Join(' ', arguments)}.");

        Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(30_000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process exited between the timeout and the kill attempt.
            }

            try
            {
                process.WaitForExit(5_000);
            }
            catch (InvalidOperationException)
            {
                // Process already exited before the post-kill wait began.
            }

            ObserveProcessReadTask(standardOutputTask);
            ObserveProcessReadTask(standardErrorTask);

            throw new InvalidOperationException($"git {string.Join(' ', arguments)} timed out.");
        }

        string standardOutput = standardOutputTask.GetAwaiter().GetResult();
        string standardError = standardErrorTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"git {string.Join(' ', arguments)} failed with exit code {process.ExitCode}: {standardError.Trim()}");
        }

        return standardOutput;
    }

    private static void ObserveProcessReadTask(Task<string> readTask)
    {
        try
        {
            if (readTask.Wait(TimeSpan.FromSeconds(5)))
            {
                return;
            }
        }
        catch (Exception)
        {
            // Expected when the timed-out child process is killed while reading its streams.
            return;
        }

        _ = readTask.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static string[] FindForbiddenTrackedLitterPaths(IEnumerable<string> trackedPaths) =>
        trackedPaths
            .Where(IsForbiddenTrackedLitterPath)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static bool IsForbiddenTrackedLitterPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = Normalize(path);
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        if (normalized.EndsWith(".lscache", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalized.StartsWith("_bmad/", StringComparison.OrdinalIgnoreCase)
            && normalized.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string segment in normalized.Split('/'))
        {
            if (segment.StartsWith("_tmp", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string path) => path.Replace('\\', '/');
}

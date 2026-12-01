using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Shouldly;
using Xunit;

using YamlDotNet.RepresentationModel;

namespace Hexalith.Folders.Contracts.Tests.Deployment;

public sealed partial class BaselineCiWorkflowConformanceTests
{
    private const string WorkflowPath = ".github/workflows/ci.yml";
    private const string GateScriptPath = "tests/tools/run-baseline-ci-gates.ps1";
    private const string IntegrationProject = "tests/Hexalith.Folders.IntegrationTests/Hexalith.Folders.IntegrationTests.csproj";
    private const string OperatorDocPath = "docs/operations/baseline-ci-gates.md";

    private static readonly string[] _baselineCategories =
    [
        "dependency-mode",
        "restore",
        "build",
        "format",
        "lint",
        "unit-tests",
        "package-mode-restore",
        "package-mode-build",
        "package-mode-test",
    ];

    private static readonly string[] _baselineUnitProjects =
    [
        "tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj",
        "tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj",
        "tests/Hexalith.Folders.Client.Tests/Hexalith.Folders.Client.Tests.csproj",
        "tests/Hexalith.Folders.Cli.Tests/Hexalith.Folders.Cli.Tests.csproj",
        "tests/Hexalith.Folders.Mcp.Tests/Hexalith.Folders.Mcp.Tests.csproj",
        "tests/Hexalith.Folders.Testing.Tests/Hexalith.Folders.Testing.Tests.csproj",
        "tests/Hexalith.Folders.UI.Tests/Hexalith.Folders.UI.Tests.csproj",
        "tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj",
        IntegrationProject,
        "samples/Hexalith.Folders.Sample.Tests/Hexalith.Folders.Sample.Tests.csproj",
    ];

    private static readonly string[] _excludedBaselineLanes =
    [
        "tests/Hexalith.Folders.UI.E2E.Tests",
        "tests/load/Hexalith.Folders.LoadTests",
        "tests/Hexalith.Folders.LoadTests.Tests",
        "run-container-image-gates.ps1",
        "run-dapr-policy-conformance-gates.ps1",
        "run-contract-spine-gates.ps1",
        "run-safety-invariant-gates.ps1",
        "run-governance-completeness-gates.ps1",
    ];

    private static readonly string[] _baselineContractClasses =
    [
        "Hexalith.Folders.Contracts.Tests.ContractsSmokeTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.BaselineCiWorkflowConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.ReleasePackageConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.RetentionAndTenantDeletionConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.ProductionObservabilityConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.ConsumerDocsConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.OperationsAuditDocsConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.ProviderErrorDocsConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.NfrTraceabilityConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.AdrRunbookDocsConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.AccessibilityCiWorkflowConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.E2eCiWorkflowConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.CapacityCalibrationConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.CapacitySmokeCiWorkflowConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.ContractParityCiWorkflowConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.ScheduledDriftAndPolicyWorkflowConformanceTests",
        "Hexalith.Folders.Contracts.Tests.Deployment.SecurityRedactionCiWorkflowConformanceTests",
    ];

    [Fact]
    public void BaselineWorkflowShouldUseStableTriggersCheckoutSdkAndCache()
    {
        YamlMappingNode workflow = LoadSingleYamlDocument(WorkflowPath);

        GetScalar(workflow, "name").ShouldBe("CI");
        YamlMappingNode trigger = GetMapping(workflow, "on");
        trigger.Children.ContainsKey(new YamlScalarNode("pull_request")).ShouldBeTrue();
        GetSequence(GetMapping(trigger, "push"), "branches").Children.Select(static n => n.ToString()).ShouldBe(["main"]);
        GetScalar(GetMapping(workflow, "permissions"), "contents").ShouldBe("read");

        YamlMappingNode jobs = GetMapping(workflow, "jobs");
        YamlMappingNode sharedJob = GetMapping(jobs, "ci");
        GetScalar(sharedJob, "uses").ShouldBe(PinnedDomainCiWorkflow.Reference);
        YamlMappingNode sharedInputs = GetMapping(sharedJob, "with");
        GetScalar(sharedInputs, "solution").ShouldBe("Hexalith.Folders.CI.slnx");
        GetScalar(sharedInputs, "test-platform").ShouldBe("microsoft-testing-platform");

        YamlMappingNode job = GetMapping(jobs, "folders-specialized-gates");
        GetScalar(job, "runs-on").ShouldBe("ubuntu-latest");

        YamlMappingNode checkout = FindStep(job, "actions/checkout@v7");
        GetScalar(GetMapping(checkout, "with"), "fetch-depth").ShouldBe("1");
        GetScalar(GetMapping(checkout, "with"), "submodules").ShouldBe("false");

        YamlMappingNode submodules = GetSequence(job, "steps").Children.Cast<YamlMappingNode>()
            .Single(step => step.Children.TryGetValue(new YamlScalarNode("name"), out YamlNode? value)
                && string.Equals(value.ToString(), "Initialize root-declared submodules", StringComparison.Ordinal));
        string submoduleCommand = GetScalar(submodules, "run");
        submoduleCommand.ShouldBe("git -c submodule.recurse=false submodule update --init --checkout");
        submoduleCommand.ShouldNotContain(string.Concat("--", "recursive"), Case.Insensitive);

        YamlMappingNode setupDotnet = FindStep(job, "actions/setup-dotnet@v6");
        YamlMappingNode setupWith = GetMapping(setupDotnet, "with");
        GetScalar(setupWith, "global-json-file").ShouldBe("global.json");
        GetScalar(setupWith, "cache").ShouldBe("true");
        string cacheDependencyPath = GetScalar(setupWith, "cache-dependency-path");
        foreach (string path in new[] { "Directory.Packages.props", "global.json", "nuget.config", "**/*.csproj" })
        {
            cacheDependencyPath.ShouldContain(path, Case.Sensitive);
        }

        YamlMappingNode runStep = GetSequence(job, "steps").Children.Cast<YamlMappingNode>()
            .Single(step => step.Children.TryGetValue(new YamlScalarNode("run"), out YamlNode? value)
                && string.Equals(value.ToString(), "./tests/tools/run-baseline-ci-gates.ps1", StringComparison.Ordinal));
        GetScalar(runStep, "shell").ShouldBe("pwsh");
        GetScalar(runStep, "timeout-minutes").ShouldBe("45");
    }

    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData(".github/workflows/contract-spine.yml")]
    [InlineData(".github/workflows/policy-conformance.yml")]
    [InlineData(".github/workflows/nightly-drift.yml")]
    public void WorkflowSdkSetupShouldUseTheModuleSdk(string workflowPath)
    {
        YamlMappingNode jobs = GetMapping(LoadSingleYamlDocument(workflowPath), "jobs");
        YamlMappingNode[] setupSteps = jobs.Children.Values.Cast<YamlMappingNode>()
            .Where(job => job.Children.ContainsKey(new YamlScalarNode("steps")))
            .SelectMany(job => GetSequence(job, "steps").Children.Cast<YamlMappingNode>())
            .Where(step => step.Children.TryGetValue(new YamlScalarNode("uses"), out YamlNode? value)
                && value.ToString().StartsWith("actions/setup-dotnet@", StringComparison.Ordinal))
            .ToArray();

        using JsonDocument module = JsonDocument.Parse(ReadText("global.json"));
        Version.Parse(module.RootElement.GetProperty("sdk").GetProperty("version").GetString()!).Major.ShouldBe(11);
        setupSteps.ShouldNotBeEmpty();
        foreach (YamlMappingNode setup in setupSteps)
        {
            YamlMappingNode inputs = GetMapping(setup, "with");
            GetScalar(inputs, "global-json-file").ShouldBe("global.json");
        }
    }

    [Fact]
    public void BaselineWorkflowShouldExposeMechanicalGateCategoriesWithoutInfrastructure()
    {
        string workflow = ReadText(WorkflowPath);

        workflow.ShouldContain(PinnedDomainCiWorkflow.Reference, Case.Sensitive);
        workflow.ShouldContain("test-platform: microsoft-testing-platform", Case.Sensitive);
        workflow.ShouldContain("./tests/tools/run-baseline-ci-gates.ps1");
        workflow.ShouldNotContain("secrets.", Case.Insensitive);
        workflow.ShouldNotContain("services:", Case.Insensitive);
        workflow.ShouldNotContain("upload-artifact", Case.Insensitive);
        workflow.ShouldNotContain("playwright install", Case.Insensitive);
        workflow.ShouldNotContain("dotnet publish", Case.Insensitive);
        workflow.ShouldNotContain("docker", Case.Insensitive);
        workflow.ShouldNotContain(string.Concat("--", "recursive"), Case.Insensitive);
    }

    [Fact]
    public void BaselineGateScriptShouldRunRestoreBuildFormatLintAndAllowListedUnitTests()
    {
        string script = ReadText(GateScriptPath);
        string buildProperties = ReadText("Directory.Build.props");

        script.ShouldContain("#Requires -Version 7");
        script.ShouldContain("Set-StrictMode -Version Latest");
        script.ShouldContain("$ErrorActionPreference = 'Stop'");
        script.ShouldContain("Hexalith.Folders.CI.slnx");
        script.ShouldContain("Invoke-BaselineCommand -Category 'restore' -Arguments @('restore', 'Hexalith.Folders.CI.slnx'");
        script.ShouldContain("Invoke-BaselineCommand -Category 'build' -Arguments @('build', 'Hexalith.Folders.CI.slnx', '--configuration', 'Release', '-p:UseNuGetDeps=true', '--no-restore'");
        script.ShouldContain("Assert-DependencyMode -Label 'default' -AdditionalArguments @('-p:CI=false')", Case.Sensitive);
        script.ShouldContain("Assert-DependencyMode -Label 'debug' -AdditionalArguments @('-p:CI=false', '-p:Configuration=Debug')", Case.Sensitive);
        script.ShouldContain("Assert-DependencyMode -Label 'release-package' -AdditionalArguments @('-p:Configuration=Release', '-p:UseNuGetDeps=true')", Case.Sensitive);
        script.ShouldContain("Assert-DependencyMode -Label 'ci-package' -AdditionalArguments @('-p:CI=true')", Case.Sensitive);
        buildProperties.ShouldContain("'$(CI)' == 'true'", Case.Sensitive);
        buildProperties.ShouldContain("'$(UseHexalithProjectReferences)' == 'true'", Case.Sensitive);
        buildProperties.ShouldNotContain("UseFoldersSourceDependencies", Case.Sensitive);
        foreach (string propertyName in new[]
        {
            "UseHexalithProjectReferences",
            "UseNuGetDeps",
            "HexalithEventStoreFromSource",
            "HexalithTenantsFromSource",
            "HexalithMemoriesFromSource",
            "HexalithFrontComposerFromSource",
            "HexalithFrontComposerTestingFromSource",
        })
        {
            script.ShouldContain(propertyName, Case.Sensitive);
        }

        script.ShouldContain("Invoke-BaselineCommand -Category 'package-mode-restore'", Case.Sensitive);
        script.ShouldContain("@('restore', $packageModeProject, '-p:Configuration=Release', '-p:UseNuGetDeps=true', '--force'", Case.Sensitive);
        script.ShouldContain("Invoke-BaselineCommand -Category 'package-mode-build'", Case.Sensitive);
        script.ShouldContain("@('build', $packageModeProject, '-c', 'Release', '-p:UseNuGetDeps=true', '--no-restore'", Case.Sensitive);
        script.ShouldContain("Invoke-BaselineCommand -Category 'package-mode-test'", Case.Sensitive);
        script.ShouldContain("@('test', $packageModeProject, '-c', 'Release', '-p:UseNuGetDeps=true', '--no-restore', '--no-build')", Case.Sensitive);
        script.ShouldContain("--no-restore");
        script.ShouldContain("Invoke-BaselineCommand -Category 'format' -Arguments @('format', 'whitespace', 'Hexalith.Folders.CI.slnx'");
        script.ShouldContain("--verify-no-changes");
        script.ShouldContain("Invoke-BaselineCommand -Category 'lint' -Arguments @('format', 'analyzers', 'Hexalith.Folders.CI.slnx'");
        script.ShouldContain("--severity");

        // Format/lint must be scoped to this repository's own source. The host build needs
        // sibling submodule working trees present, but those submodules are independent
        // repositories with their own formatting standards and must not be evaluated by
        // this baseline gate. The exact './src/' form is required: a bare 'src tests'
        // include matches no files and would make the gate pass vacuously.
        script.ShouldContain("@('format', 'whitespace', 'Hexalith.Folders.CI.slnx', '--verify-no-changes', '--no-restore', '--include', './src/', './tests/', './samples/')", Case.Sensitive);
        script.ShouldContain("@('format', 'analyzers', 'Hexalith.Folders.CI.slnx', '--verify-no-changes', '--no-restore', '--severity', 'warn', '--include', './src/', './tests/', './samples/', '--exclude-diagnostics', 'CA1822', 'CA2007')", Case.Sensitive);

        string ciSolution = ReadText("Hexalith.Folders.CI.slnx");
        ciSolution.ShouldNotContain("Project Path=\"references/", Case.Sensitive);

        script.ShouldContain("_bmad-output/gates/baseline-ci/latest.json");
        script.ShouldContain("$LASTEXITCODE");

        foreach (string category in _baselineCategories)
        {
            script.ShouldContain($"'{category}'", Case.Sensitive);
        }

        foreach (string project in _baselineUnitProjects)
        {
            script.ShouldContain(project, Case.Sensitive);
        }

        foreach (string excluded in _excludedBaselineLanes)
        {
            script.ShouldNotContain(excluded, Case.Sensitive);
        }

        script.ShouldNotContain(string.Concat("--", "recursive"), Case.Insensitive);
        script.ShouldNotContain("ContainerRegistry", Case.Insensitive);
        script.ShouldNotContain("SDK_CONTAINER_REGISTRY", Case.Insensitive);
    }

    [Fact]
    public void BaselineGateScriptShouldKeepExactHermeticUnitAllowList()
    {
        string script = ReadText(GateScriptPath);

        ProjectPathAssignmentPattern().Matches(script)
            .Cast<Match>()
            .Select(static match => match.Groups["value"].Value)
            .ShouldBe(_baselineUnitProjects);

        script.ShouldContain("@('test', $testProject.project_path, '--configuration', 'Release'", Case.Sensitive);
        script.ShouldContain("'--report-xunit-trx'", Case.Sensitive);
        script.ShouldContain("$testAssembly", Case.Sensitive);
        script.ShouldContain("foreach ($testClass in $testProject.runner_classes)", Case.Sensitive);
        script.ShouldContain("Invoke-BaselineSelectedClass", Case.Sensitive);
        script.ShouldContain("reason=test-selection-drift", Case.Sensitive);
        script.ShouldContain("'-class'", Case.Sensitive);
        script.ShouldContain("'-method-'", Case.Sensitive);
        script.ShouldContain("'-result-trx'", Case.Sensitive);
        script.ShouldNotContain("@('test', 'Hexalith.Folders.slnx'", Case.Sensitive);
        script.ShouldNotContain("@('test', 'tests'", Case.Sensitive);
        script.ShouldNotContain("--filter", Case.Sensitive);
        script.ShouldNotContain("filter =", Case.Sensitive);
    }

    [Fact]
    public void BaselineRunnerFailsWhenAnyConfiguredClassSelectsZeroTests()
    {
        string script = ReadText(GateScriptPath);
        string contractsBlock = GetProjectBlock(script, "tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj");
        Regex classPattern = new("'(?<value>Hexalith\\.Folders\\.Contracts\\.Tests(?:\\.[A-Za-z0-9_]+)+)'", RegexOptions.CultureInvariant);

        classPattern.Matches(contractsBlock)
            .Cast<Match>()
            .Select(static match => match.Groups["value"].Value)
            .ShouldBe(_baselineContractClasses);
        script.ShouldContain("foreach ($testClass in $testProject.runner_classes)", Case.Sensitive);
        script.ShouldContain("'-class',", Case.Sensitive);
        script.ShouldContain("$TestClass", Case.Sensitive);
        script.ShouldContain("Total:\\s+[1-9]\\d*", Case.Sensitive);
        script.ShouldContain("reason=test-selection-drift", Case.Sensitive);
    }

    [Fact]
    public void BaselineGateScriptShouldNotReMaskNowGreenTestsWithFailOpenFilters()
    {
        // Story 8.5 (AC2/AC4/AC6, Risk R3) regression guard, realizing the 7.18 AC6 no-fail-open-selection principle.
        // The story REMOVED the obsolete masks that hid now-green tests (Folders.Tests provider-boundary guards,
        // Testing.Tests governance/scaffold, Workers.Tests TenantSubscriptionEndpointShould) but added no test that
        // they STAY removed — so a future PR could silently re-add e.g. a `FullyQualifiedName!~` exclusion naming one
        // of those provider-boundary/scaffold guards and no gate would notice. This pins each project's filter
        // disposition so a re-mask fails CI here. NOTE: the forbidden guard names below are assembled with
        // string.Concat so this conformance file never contains the contiguous provider-boundary token that the
        // now-unmasked GitHubDependencyGuardTests scans the tests/ tree for (a contiguous literal here would itself
        // fail that guard — the exact reason the baseline must stay clear of it).
        string script = ReadText(GateScriptPath);

        string[] projectPaths = ProjectPathAssignmentPattern().Matches(script)
            .Select(static match => match.Groups["value"].Value)
            .ToArray();
        projectPaths.ShouldBe(_baselineUnitProjects);

        // These three projects must still run every test through project-level MTP execution.
        foreach (string fullProject in new[]
        {
            "tests/Hexalith.Folders.Tests/Hexalith.Folders.Tests.csproj",
            "tests/Hexalith.Folders.Testing.Tests/Hexalith.Folders.Testing.Tests.csproj",
            "tests/Hexalith.Folders.Workers.Tests/Hexalith.Folders.Workers.Tests.csproj",
        })
        {
            string block = GetProjectBlock(script, fullProject);
            block.ShouldContain("runner_arguments = @()", Case.Sensitive);
            block.ShouldNotContain("'-class'", Case.Sensitive);
            block.ShouldNotContain("'-method-'", Case.Sensitive);
        }

        string contractsBlock = GetProjectBlock(script, "tests/Hexalith.Folders.Contracts.Tests/Hexalith.Folders.Contracts.Tests.csproj");
        contractsBlock.ShouldContain("runner_classes = @(", Case.Sensitive);
        contractsBlock.ShouldContain("Hexalith.Folders.Contracts.Tests.ContractsSmokeTests", Case.Sensitive);
        contractsBlock.ShouldContain("Hexalith.Folders.Contracts.Tests.Deployment.ReleasePackageConformanceTests", Case.Sensitive);
        contractsBlock.ShouldContain("Hexalith.Folders.Contracts.Tests.Deployment.NfrTraceabilityConformanceTests", Case.Sensitive);
        contractsBlock.ShouldContain("Hexalith.Folders.Contracts.Tests.Deployment.CapacityCalibrationConformanceTests", Case.Sensitive);
        contractsBlock.ShouldContain("Hexalith.Folders.Contracts.Tests.Deployment.CapacitySmokeCiWorkflowConformanceTests", Case.Sensitive);
        contractsBlock.ShouldContain("Hexalith.Folders.Contracts.Tests.Deployment.ContractParityCiWorkflowConformanceTests", Case.Sensitive);
        contractsBlock.ShouldContain("Hexalith.Folders.Contracts.Tests.Deployment.ScheduledDriftAndPolicyWorkflowConformanceTests", Case.Sensitive);
        contractsBlock.ShouldContain("Hexalith.Folders.Contracts.Tests.Deployment.SecurityRedactionCiWorkflowConformanceTests", Case.Sensitive);

        string integrationBlock = GetProjectBlock(script, IntegrationProject);
        integrationBlock.ShouldContain("runner_arguments = @('-parallelMode', 'collections')", Case.Sensitive);
        integrationBlock.ShouldNotContain("runner_classes", Case.Sensitive);

        string clientBlock = GetProjectBlock(script, "tests/Hexalith.Folders.Client.Tests/Hexalith.Folders.Client.Tests.csproj");
        clientBlock.ShouldContain("'-method-'", Case.Sensitive);
        clientBlock.ShouldContain("GeneratedClientAndHelpersMatchIsolatedRegeneration", Case.Sensitive);
        clientBlock.ShouldContain("HelperGenerationTargetRegeneratesWhenContractSpineChanges", Case.Sensitive);

        script.ShouldNotContain("--filter", Case.Sensitive);
    }

    [Fact]
    public void BaselineGateReportShouldStayMetadataOnlyWhenPresent()
    {
        string reportPath = "_bmad-output/gates/baseline-ci/latest.json";
        string fullReportPath = RepositoryPath(reportPath);
        if (!File.Exists(fullReportPath))
        {
            return;
        }

        using JsonDocument document = JsonDocument.Parse(ReadText(reportPath));
        JsonElement root = document.RootElement;

        RequiredString(root, "gate").ShouldBe("baseline-ci");
        RequiredString(root, "diagnostic_policy").ShouldBe("metadata-only");
        RequiredString(root, "report_path").ShouldBe(reportPath);
        RequiredString(root, "solution").ShouldBe("Hexalith.Folders.CI.slnx");
        ReadStringArray(root, "categories").ShouldBe(_baselineCategories);

        JsonElement unitProjects = root.GetProperty("unit_test_projects");
        unitProjects.ValueKind.ShouldBe(JsonValueKind.Array);
        string[] reportedProjects = unitProjects.EnumerateArray()
            .Select(static element => RequiredString(element, "project_path"))
            .ToArray();
        // The checked-in report predates the integration lane. The script assertions above pin the current lane.
        string[] expectedProjects = reportedProjects.Contains(IntegrationProject, StringComparer.Ordinal)
            ? _baselineUnitProjects
            : _baselineUnitProjects.Where(static project => project != IntegrationProject).ToArray();
        reportedProjects.ShouldBe(expectedProjects);

        if (root.TryGetProperty("source_state", out JsonElement sourceState))
        {
            AssertValidSourceStateJson(sourceState);
        }

        AssertMetadataOnlyJson(root);
    }

    /// <summary>
    /// Verifies that the baseline CI gate script and operator documentation bind report evidence to source state
    /// and expose automatic staleness invalidation semantics.
    /// </summary>
    [Fact]
    public void BaselineGateScriptShouldBindSourceStateAndSupportFreshnessVerification()
    {
        string script = ReadText(GateScriptPath);
        string documentation = ReadText(OperatorDocPath);

        script.ShouldContain("Get-BaselineCiSourceState", Case.Sensitive);
        script.ShouldContain("Test-BaselineCiReportFreshness", Case.Sensitive);
        script.ShouldContain("Set-BaselineCiReportStale", Case.Sensitive);
        script.ShouldContain("[switch]$VerifyReportFreshness", Case.Sensitive);
        script.ShouldContain("[switch]$InvalidateStaleReport", Case.Sensitive);
        script.ShouldContain("source_state = $SourceState", Case.Sensitive);
        script.ShouldContain("algorithm = 'sha256'", Case.Sensitive);
        script.ShouldContain("input_count =", Case.Sensitive);
        script.ShouldContain("commit_sha =", Case.Sensitive);
        script.ShouldContain("working_tree_clean =", Case.Sensitive);
        script.ShouldContain("source-mutated-during-run", Case.Sensitive);
        script.ShouldContain("missing-source-state", Case.Sensitive);
        script.ShouldContain("source-digest-mismatch", Case.Sensitive);
        script.ShouldContain("dirty-report-working-tree", Case.Sensitive);
        script.ShouldContain("dirty-working-tree", Case.Sensitive);
        script.ShouldContain("symlink-in-source-state", Case.Sensitive);
        script.ShouldContain("InvalidateStaleReport-requires-VerifyReportFreshness", Case.Sensitive);
        script.ShouldContain("**/__pycache__/**", Case.Sensitive);
        script.ShouldContain("**/.pytest_cache/**", Case.Sensitive);
        script.ShouldContain("**/*.pyc", Case.Sensitive);
        foreach (string input in new[]
        {
            ".github/",
            "docs/",
            "deploy/",
            "scripts/",
            "Hexalith.Folders.slnx",
            ".gitmodules",
            "references/Hexalith.Builds/Props/Directory.Packages.props",
        })
        {
            script.ShouldContain(input, Case.Sensitive);
            documentation.ShouldContain(input, Case.Sensitive);
        }

        documentation.ShouldContain("source_state", Case.Sensitive);
        documentation.ShouldContain("-VerifyReportFreshness", Case.Sensitive);
        documentation.ShouldContain("-InvalidateStaleReport", Case.Sensitive);
        documentation.ShouldContain("stale", Case.Sensitive);
        documentation.ShouldContain("symlink-in-source-state", Case.Sensitive);
        documentation.ShouldContain("**/__pycache__/**", Case.Sensitive);
        documentation.ShouldContain("**/.pytest_cache/**", Case.Sensitive);
        documentation.ShouldContain("**/*.pyc", Case.Sensitive);
    }

    /// <summary>
    /// Verifies that a passed baseline report bound to the current checked source state passes freshness verification
    /// and is not falsely invalidated by excluded build, cache, or gate report artifacts.
    /// </summary>
    [Fact]
    public async Task BaselineGateReportFreshnessShouldPassForMatchingSourceAndIgnoreExcludedArtifacts()
    {
        string fixtureRoot = CreateTempBaselineFixtureRepository();
        try
        {
            (int runExitCode, string runStdOut, string runStdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            runExitCode.ShouldBe(0, $"Stubbed baseline gate failed: {runStdOut}{runStdErr}");

            string reportPath = Path.Combine(fixtureRoot, "_bmad-output", "gates", "baseline-ci", "latest.json");
            File.Exists(reportPath).ShouldBeTrue();
            string reportText = await File.ReadAllTextAsync(reportPath, Encoding.UTF8, TestContext.Current.CancellationToken).ConfigureAwait(true);
            reportText.ShouldNotContain(fixtureRoot, Case.Insensitive);

            using (JsonDocument reportDocument = JsonDocument.Parse(reportText))
            {
                JsonElement root = reportDocument.RootElement;
                RequiredString(root, "status").ShouldBe("passed");
                RequiredString(root, "diagnostic_policy").ShouldBe("metadata-only");
                RequiredString(root, "report_path").ShouldBe("_bmad-output/gates/baseline-ci/latest.json");
                JsonElement sourceState = root.GetProperty("source_state");
                AssertValidSourceStateJson(sourceState);
                sourceState.GetProperty("input_count").GetInt32().ShouldBe(17);
                sourceState.GetProperty("working_tree_clean").GetBoolean().ShouldBeTrue();
                AssertMetadataOnlyJson(root);
            }

            (int freshExitCode, string freshStdOut, string freshStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            freshExitCode.ShouldBe(0, $"Fresh report should verify cleanly: {freshStdOut}{freshStdErr}");
            freshStdOut.ShouldContain("effective_status=passed", Case.Sensitive);
            freshStdOut.ShouldContain("reason=fresh", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(freshStdOut + freshStdErr, fixtureRoot);

            // Modifying excluded build outputs, IDE caches, Python caches, and gate artifacts must not falsely invalidate freshness.
            WriteFixtureFile(fixtureRoot, "src/bin/Debug/net11.0/Sample.dll", "binary-output");
            WriteFixtureFile(fixtureRoot, "tests/obj/Release/Temp.cache", "obj-cache");
            WriteFixtureFile(fixtureRoot, "tests/TestResults/sample.trx", "<TestRun />");
            WriteFixtureFile(fixtureRoot, "src/Sample.csproj.lscache", "cache-data");
            WriteFixtureFile(fixtureRoot, "scripts/__pycache__/helper.cpython-312.pyc", "bytecode");
            WriteFixtureFile(fixtureRoot, "scripts/helper.pyc", "bytecode");
            WriteFixtureFile(fixtureRoot, "scripts/.pytest_cache/CACHEDIR.TAG", "pytest-cache");
            WriteFixtureFile(fixtureRoot, "_bmad-output/gates/baseline-ci/extra.trx", "<TestRun />");
            await File.AppendAllTextAsync(reportPath, "\n", Encoding.UTF8, TestContext.Current.CancellationToken).ConfigureAwait(true);

            (int excludedExitCode, string excludedStdOut, string excludedStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            excludedExitCode.ShouldBe(0, $"Excluded artifact changes must not invalidate report: {excludedStdOut}{excludedStdErr}");
            excludedStdOut.ShouldContain("effective_status=passed", Case.Sensitive);
            excludedStdOut.ShouldContain("reason=fresh", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(excludedStdOut + excludedStdErr, fixtureRoot);
        }
        finally
        {
            TryDeleteDirectory(fixtureRoot);
        }
    }

    /// <summary>
    /// Verifies that modifying, adding, or removing any checked baseline input automatically invalidates a previously
    /// passed report to stale, and that explicit invalidation rewrites the report status with metadata-only diagnostics.
    /// </summary>
    [Fact]
    public async Task BaselineGateReportFreshnessShouldAutomaticallyInvalidateWhenCheckedInputsChange()
    {
        string fixtureRoot = CreateTempBaselineFixtureRepository();
        try
        {
            (int runExitCode, string runStdOut, string runStdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            runExitCode.ShouldBe(0, $"Stubbed baseline gate failed: {runStdOut}{runStdErr}");

            string reportPath = Path.Combine(fixtureRoot, "_bmad-output", "gates", "baseline-ci", "latest.json");

            // 1. Uncommitted modification to a checked source file invalidates freshness without mutating the report.
            WriteFixtureFile(fixtureRoot, "src/Sample.cs", "public sealed class Sample { public int Version => 2; }\n");

            (int dirtyEditExitCode, string dirtyEditStdOut, string dirtyEditStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            dirtyEditExitCode.ShouldBe(2);
            dirtyEditStdOut.ShouldContain("recorded_status=passed", Case.Sensitive);
            dirtyEditStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            dirtyEditStdOut.ShouldContain("reason=source-digest-mismatch", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(dirtyEditStdOut + dirtyEditStdErr, fixtureRoot);

            using (JsonDocument untouchedDoc = JsonDocument.Parse(await File.ReadAllTextAsync(reportPath, Encoding.UTF8, TestContext.Current.CancellationToken).ConfigureAwait(true)))
            {
                RequiredString(untouchedDoc.RootElement, "status").ShouldBe("passed");
            }

            // 2. Committing the source change leaves a clean working tree, yet the report remains stale via digest mismatch.
            CommitAllFixtureChanges(fixtureRoot, "chore: update checked source");

            (int committedEditExitCode, string committedEditStdOut, string committedEditStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            committedEditExitCode.ShouldBe(2);
            committedEditStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            committedEditStdOut.ShouldContain("reason=source-digest-mismatch", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(committedEditStdOut + committedEditStdErr, fixtureRoot);

            // 3. Adding a new test file and passing -InvalidateStaleReport rewrites the report to status=stale.
            WriteFixtureFile(fixtureRoot, "tests/AddedTest.cs", "public sealed class AddedTest { }\n");
            CommitAllFixtureChanges(fixtureRoot, "test: add checked test file");

            (int addExitCode, string addStdOut, string addStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: true,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            addExitCode.ShouldBe(2);
            addStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            addStdOut.ShouldContain("reason=source-digest-mismatch", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(addStdOut + addStdErr, fixtureRoot);

            string invalidatedText = await File.ReadAllTextAsync(reportPath, Encoding.UTF8, TestContext.Current.CancellationToken).ConfigureAwait(true);
            invalidatedText.ShouldNotContain(fixtureRoot, Case.Insensitive);
            using (JsonDocument invalidatedDoc = JsonDocument.Parse(invalidatedText))
            {
                JsonElement root = invalidatedDoc.RootElement;
                RequiredString(root, "status").ShouldBe("stale");
                JsonElement invalidation = root.GetProperty("invalidation");
                RequiredString(invalidation, "reason").ShouldBe("source-digest-mismatch");
                invalidation.GetProperty("expected_input_count").GetInt32().ShouldBe(17);
                invalidation.GetProperty("actual_input_count").GetInt32().ShouldBe(18);
                AssertMetadataOnlyJson(root);
            }

            // 4. Regenerating at the new commit and mutating newly covered docs/ and scripts/ inputs invalidates freshness.
            (int rerunExitCode, string rerunStdOut, string rerunStdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            rerunExitCode.ShouldBe(0, $"Stubbed baseline gate rerun failed: {rerunStdOut}{rerunStdErr}");

            WriteFixtureFile(fixtureRoot, "docs/README.md", "# Updated Docs\n");
            CommitAllFixtureChanges(fixtureRoot, "docs: update checked docs input");

            (int docsEditExitCode, string docsEditStdOut, string docsEditStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            docsEditExitCode.ShouldBe(2);
            docsEditStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            docsEditStdOut.ShouldContain("reason=source-digest-mismatch", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(docsEditStdOut + docsEditStdErr, fixtureRoot);

            (int rerun2ExitCode, string rerun2StdOut, string rerun2StdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            rerun2ExitCode.ShouldBe(0, $"Stubbed baseline gate rerun 2 failed: {rerun2StdOut}{rerun2StdErr}");

            WriteFixtureFile(fixtureRoot, "scripts/helper.py", "print('v2')\n");
            CommitAllFixtureChanges(fixtureRoot, "chore: update checked script input");

            (int scriptsEditExitCode, string scriptsEditStdOut, string scriptsEditStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            scriptsEditExitCode.ShouldBe(2);
            scriptsEditStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            scriptsEditStdOut.ShouldContain("reason=source-digest-mismatch", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(scriptsEditStdOut + scriptsEditStdErr, fixtureRoot);

            // 5. Regenerating and removing a checked config file invalidates freshness again.
            (int rerun3ExitCode, string rerun3StdOut, string rerun3StdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            rerun3ExitCode.ShouldBe(0, $"Stubbed baseline gate rerun 3 failed: {rerun3StdOut}{rerun3StdErr}");

            File.Delete(Path.Combine(fixtureRoot, ".editorconfig"));
            CommitAllFixtureChanges(fixtureRoot, "chore: remove checked config");

            (int removeExitCode, string removeStdOut, string removeStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            removeExitCode.ShouldBe(2);
            removeStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            removeStdOut.ShouldContain("reason=source-digest-mismatch", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(removeStdOut + removeStdErr, fixtureRoot);
        }
        finally
        {
            TryDeleteDirectory(fixtureRoot);
        }
    }

    /// <summary>
    /// Verifies that legacy passed reports without source-state bindings, malformed digests/algorithms,
    /// dirty-tree reports, missing files, and invalid JSON fail closed to stale.
    /// </summary>
    [Fact]
    public async Task BaselineGateReportFreshnessShouldFailClosedOnLegacyOrMalformedReports()
    {
        string fixtureRoot = CreateTempBaselineFixtureRepository();
        try
        {
            (int runExitCode, string runStdOut, string runStdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            runExitCode.ShouldBe(0, $"Stubbed baseline gate failed: {runStdOut}{runStdErr}");

            string freshReportPath = Path.Combine(fixtureRoot, "_bmad-output", "gates", "baseline-ci", "latest.json");
            string validDigest;
            int validInputCount;
            string validCommitSha;
            using (JsonDocument freshDoc = JsonDocument.Parse(await File.ReadAllTextAsync(freshReportPath, Encoding.UTF8, TestContext.Current.CancellationToken).ConfigureAwait(true)))
            {
                JsonElement sourceState = freshDoc.RootElement.GetProperty("source_state");
                validDigest = RequiredString(sourceState, "digest");
                validInputCount = sourceState.GetProperty("input_count").GetInt32();
                validCommitSha = RequiredString(sourceState, "commit_sha");
            }

            (string CaseName, string? JsonContent, string ExpectedReason)[] cases =
            [
                (
                    "legacy-missing-source-state.json",
                    """{"gate":"baseline-ci","status":"passed","report_path":"_bmad-output/gates/baseline-ci/latest.json","diagnostic_policy":"metadata-only"}""",
                    "missing-source-state"
                ),
                (
                    "wrong-algorithm.json",
                    JsonSerializer.Serialize(new
                    {
                        gate = "baseline-ci",
                        status = "passed",
                        source_state = new
                        {
                            algorithm = "md5",
                            digest = validDigest,
                            input_count = validInputCount,
                            commit_sha = validCommitSha,
                            working_tree_clean = true,
                        },
                    }),
                    "invalid-source-state-algorithm"
                ),
                (
                    "malformed-digest.json",
                    JsonSerializer.Serialize(new
                    {
                        gate = "baseline-ci",
                        status = "passed",
                        source_state = new
                        {
                            algorithm = "sha256",
                            digest = "not-a-valid-sha256-hex-digest",
                            input_count = validInputCount,
                            commit_sha = validCommitSha,
                            working_tree_clean = true,
                        },
                    }),
                    "invalid-source-state-digest"
                ),
                (
                    "dirty-report-tree.json",
                    JsonSerializer.Serialize(new
                    {
                        gate = "baseline-ci",
                        status = "passed",
                        source_state = new
                        {
                            algorithm = "sha256",
                            digest = validDigest,
                            input_count = validInputCount,
                            commit_sha = validCommitSha,
                            working_tree_clean = false,
                        },
                    }),
                    "dirty-report-working-tree"
                ),
                (
                    "overflow-input-count.json",
                    JsonSerializer.Serialize(new
                    {
                        gate = "baseline-ci",
                        status = "passed",
                        source_state = new
                        {
                            algorithm = "sha256",
                            digest = validDigest,
                            input_count = 3_000_000_000L,
                            commit_sha = validCommitSha,
                            working_tree_clean = true,
                        },
                    }),
                    "invalid-source-state-input-count"
                ),
                (
                    "corrupt-json.json",
                    "{not valid json",
                    "report-invalid-json"
                ),
                (
                    "missing-report.json",
                    null,
                    "report-missing"
                ),
            ];

            foreach ((string caseName, string? jsonContent, string expectedReason) in cases)
            {
                string relativeCasePath = $"_bmad-output/gates/baseline-ci/{caseName}";
                if (jsonContent is not null)
                {
                    WriteFixtureFile(fixtureRoot, relativeCasePath, jsonContent);
                }

                (int exitCode, string stdOut, string stdErr) = await RunFreshnessCheckAsync(
                    fixtureRoot,
                    invalidateStaleReport: false,
                    reportPathOverride: relativeCasePath,
                    TestContext.Current.CancellationToken).ConfigureAwait(true);

                exitCode.ShouldBe(2, $"Case '{caseName}' must fail closed.");
                stdOut.ShouldContain("effective_status=stale", Case.Sensitive, $"Case '{caseName}' output: {stdOut}");
                stdOut.ShouldContain($"reason={expectedReason}", Case.Sensitive, $"Case '{caseName}' output: {stdOut}");
                AssertMetadataOnlyDiagnostics(stdOut + stdErr, fixtureRoot);
            }
        }
        finally
        {
            TryDeleteDirectory(fixtureRoot);
        }
    }

    /// <summary>
    /// Verifies that if a checked source file mutates while the baseline CI gate is executing, the final report is
    /// automatically marked stale rather than passed.
    /// </summary>
    [Fact]
    public async Task BaselineGateRunShouldInvalidateToStaleWhenSourceMutatesMidRun()
    {
        string fixtureRoot = CreateTempBaselineFixtureRepository();
        try
        {
            (int exitCode, string stdOut, string stdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: true,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            exitCode.ShouldBe(2, $"Mid-run mutation must fail closed with stale exit code: {stdOut}{stdErr}");
            stdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            stdOut.ShouldContain("reason=source-mutated-during-run", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(stdOut + stdErr, fixtureRoot);

            string reportPath = Path.Combine(fixtureRoot, "_bmad-output", "gates", "baseline-ci", "latest.json");
            using JsonDocument reportDocument = JsonDocument.Parse(await File.ReadAllTextAsync(reportPath, Encoding.UTF8, TestContext.Current.CancellationToken).ConfigureAwait(true));
            JsonElement root = reportDocument.RootElement;
            RequiredString(root, "status").ShouldBe("stale");
            RequiredString(root.GetProperty("invalidation"), "reason").ShouldBe("source-mutated-during-run");
            AssertMetadataOnlyJson(root);
        }
        finally
        {
            TryDeleteDirectory(fixtureRoot);
        }
    }

    /// <summary>
    /// Verifies that an uncommitted deletion of a tracked root file (<c>.editorconfig</c>) is detected by
    /// <c>Get-BaselineCiGitMetadata</c> so neither a newly generated report nor a freshness check can falsely
    /// report a clean working tree.
    /// </summary>
    [Fact]
    public async Task BaselineGateShouldDetectUncommittedDeletionOfTrackedRootFile()
    {
        string fixtureRoot = CreateTempBaselineFixtureRepository();
        try
        {
            (int cleanRunExitCode, string cleanRunStdOut, string cleanRunStdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            cleanRunExitCode.ShouldBe(0, $"Initial clean run failed: {cleanRunStdOut}{cleanRunStdErr}");

            // Delete tracked .editorconfig WITHOUT committing.
            File.Delete(Path.Combine(fixtureRoot, ".editorconfig"));

            // Prior clean report must fail closed.
            (int staleExitCode, string staleStdOut, string staleStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            staleExitCode.ShouldBe(2);
            staleStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(staleStdOut + staleStdErr, fixtureRoot);

            // Even re-running the gate while .editorconfig has an uncommitted deletion must record working_tree_clean=false
            // and fail freshness verification closed.
            (int dirtyRunExitCode, string dirtyRunStdOut, string dirtyRunStdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            dirtyRunExitCode.ShouldBe(0, $"Stubbed run with uncommitted root deletion failed: {dirtyRunStdOut}{dirtyRunStdErr}");

            string reportPath = Path.Combine(fixtureRoot, "_bmad-output", "gates", "baseline-ci", "latest.json");
            using (JsonDocument doc = JsonDocument.Parse(await File.ReadAllTextAsync(reportPath, Encoding.UTF8, TestContext.Current.CancellationToken).ConfigureAwait(true)))
            {
                JsonElement sourceState = doc.RootElement.GetProperty("source_state");
                sourceState.GetProperty("working_tree_clean").GetBoolean().ShouldBeFalse();
                sourceState.GetProperty("input_count").GetInt32().ShouldBe(16);
            }

            (int verifyDirtyExitCode, string verifyDirtyStdOut, string verifyDirtyStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            verifyDirtyExitCode.ShouldBe(2);
            verifyDirtyStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            verifyDirtyStdOut.ShouldContain("reason=dirty-report-working-tree", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(verifyDirtyStdOut + verifyDirtyStdErr, fixtureRoot);
        }
        finally
        {
            TryDeleteDirectory(fixtureRoot);
        }
    }

    /// <summary>
    /// Verifies that passing <c>-InvalidateStaleReport</c> without <c>-VerifyReportFreshness</c> fails closed
    /// with a metadata-only argument error instead of silently executing the full gate.
    /// </summary>
    [Fact]
    public async Task BaselineGateShouldRejectInvalidateStaleReportWithoutVerifyReportFreshness()
    {
        string fixtureRoot = CreateTempBaselineFixtureRepository();
        try
        {
            ProcessStartInfo startInfo = new("pwsh")
            {
                WorkingDirectory = Path.GetTempPath(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add("-NoLogo");
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(RepositoryPath(GateScriptPath));
            startInfo.ArgumentList.Add("-InvalidateStaleReport");
            startInfo.ArgumentList.Add("-RepositoryRootOverride");
            startInfo.ArgumentList.Add(fixtureRoot);
            startInfo.Environment.Remove("GIT_DIR");
            startInfo.Environment.Remove("GIT_WORK_TREE");
            startInfo.Environment.Remove("GIT_INDEX_FILE");

            (int exitCode, string stdOut, string stdErr) = await RunProcessAsync(
                startInfo,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            exitCode.ShouldBe(2, $"Expected invalid-arguments exit code: {stdOut}{stdErr}");
            stdOut.ShouldContain("reason=invalid-arguments", Case.Sensitive);
            stdOut.ShouldContain("InvalidateStaleReport-requires-VerifyReportFreshness", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(stdOut + stdErr, fixtureRoot);
            File.Exists(Path.Combine(fixtureRoot, "_bmad-output", "gates", "baseline-ci", "latest.json")).ShouldBeFalse();
        }
        finally
        {
            TryDeleteDirectory(fixtureRoot);
        }
    }

    /// <summary>
    /// Verifies that symlinks/reparse points inside checked inputs fail closed in both freshness verification
    /// and full gate execution instead of being silently skipped.
    /// </summary>
    [Fact]
    public async Task BaselineGateShouldFailClosedWhenSymlinkExistsInCheckedInputs()
    {
        string fixtureRoot = CreateTempBaselineFixtureRepository();
        try
        {
            (int runExitCode, string runStdOut, string runStdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            runExitCode.ShouldBe(0, $"Initial clean run failed: {runStdOut}{runStdErr}");

            string symlinkPath = Path.Combine(fixtureRoot, "docs", "linked-readme.md");
            string targetPath = Path.Combine(fixtureRoot, "docs", "README.md");
            File.CreateSymbolicLink(symlinkPath, targetPath);

            (int verifyExitCode, string verifyStdOut, string verifyStdErr) = await RunFreshnessCheckAsync(
                fixtureRoot,
                invalidateStaleReport: false,
                reportPathOverride: null,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            verifyExitCode.ShouldBe(2, $"Symlink in checked inputs must fail freshness closed: {verifyStdOut}{verifyStdErr}");
            verifyStdOut.ShouldContain("effective_status=stale", Case.Sensitive);
            verifyStdOut.ShouldContain("reason=symlink-in-source-state", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(verifyStdOut + verifyStdErr, fixtureRoot);

            (int fullRunExitCode, string fullRunStdOut, string fullRunStdErr) = await RunStubbedBaselineGateAsync(
                fixtureRoot,
                mutateDuringPackageTest: false,
                TestContext.Current.CancellationToken).ConfigureAwait(true);

            fullRunExitCode.ShouldBe(2, $"Symlink in checked inputs must fail full run closed: {fullRunStdOut}{fullRunStdErr}");
            fullRunStdOut.ShouldContain("reason=symlink-in-source-state", Case.Sensitive);
            AssertMetadataOnlyDiagnostics(fullRunStdOut + fullRunStdErr, fixtureRoot);
        }
        finally
        {
            TryDeleteDirectory(fixtureRoot);
        }
    }

    [Fact]
    public void BaselineOperatorDocumentationShouldRecordStatusCheckAndDiagnosticPolicy()
    {
        string documentation = ReadText(OperatorDocPath);

        documentation.ShouldContain("folders-specialized-gates");
        documentation.ShouldContain("branch protection");
        documentation.ShouldContain("metadata-only");
        documentation.ShouldContain("Directory.Packages.props");
        documentation.ShouldContain("global.json");
        documentation.ShouldContain("nuget.config");
        documentation.ShouldContain("**/*.csproj");

        foreach (string category in _baselineCategories)
        {
            documentation.ShouldContain(category, Case.Sensitive);
        }

        foreach (string project in _baselineUnitProjects)
        {
            documentation.ShouldContain(project, Case.Sensitive);
        }

        foreach (string excluded in _excludedBaselineLanes.Take(3))
        {
            documentation.ShouldContain(excluded, Case.Sensitive);
        }

        documentation.ShouldContain("git -c submodule.recurse=false submodule update --init --checkout", Case.Sensitive);
    }

    [Fact]
    public void BaselineArtifactsShouldNotIntroduceRecursiveSubmoduleSetup()
    {
        Regex recursiveSubmodule = RecursiveSubmodulePattern();
        foreach (string path in EnumerateScannedFiles())
        {
            recursiveSubmodule.IsMatch(ReadText(path)).ShouldBeFalse($"{path} must not initialize nested submodules recursively.");
        }
    }

    private static YamlMappingNode FindStep(YamlMappingNode job, string uses)
        => GetSequence(job, "steps").Children.Cast<YamlMappingNode>()
            .Single(step => step.Children.TryGetValue(new YamlScalarNode("uses"), out YamlNode? value)
                && string.Equals(value.ToString(), uses, StringComparison.Ordinal));

    private static YamlMappingNode LoadSingleYamlDocument(string relativePath)
    {
        using StreamReader reader = File.OpenText(RepositoryPath(relativePath));
        YamlStream stream = new();
        stream.Load(reader);
        stream.Documents.Count.ShouldBe(1);
        return stream.Documents[0].RootNode.ShouldBeOfType<YamlMappingNode>();
    }

    private static string[] EnumerateScannedFiles()
        => new[] { ".github", "tests/tools", "docs", "deploy", "src" }
            .Select(static p => p.TrimStart())
            .Select(RepositoryPath)
            .Where(Directory.Exists)
            .SelectMany(static path => Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}TestResults{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(ToRepositoryPath)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string ReadText(string relativePath)
        => File.ReadAllText(RepositoryPath(relativePath), Encoding.UTF8);

    private static string RequiredString(JsonElement element, string propertyName)
    {
        element.TryGetProperty(propertyName, out JsonElement property).ShouldBeTrue($"Missing JSON property '{propertyName}'.");
        property.ValueKind.ShouldBe(JsonValueKind.String, $"JSON property '{propertyName}' must be a string.");
        return property.GetString().ShouldNotBeNull();
    }

    private static string[] ReadStringArray(JsonElement element, string propertyName)
    {
        element.TryGetProperty(propertyName, out JsonElement property).ShouldBeTrue($"Missing JSON property '{propertyName}'.");
        property.ValueKind.ShouldBe(JsonValueKind.Array, $"JSON property '{propertyName}' must be an array.");
        return property.EnumerateArray().Select(static item => item.GetString().ShouldNotBeNull()).ToArray();
    }

    private static void AssertMetadataOnlyJson(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    AssertMetadataOnlyJson(property.Value);
                }

                break;

            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    AssertMetadataOnlyJson(item);
                }

                break;

            case JsonValueKind.String:
                string value = element.GetString().ShouldNotBeNull();
                RootedPathPattern().IsMatch(value).ShouldBeFalse($"Baseline CI report value must not contain an absolute path: {value}");
                ForbiddenDiagnosticPattern().IsMatch(value).ShouldBeFalse($"Baseline CI report value must stay metadata-only: {value}");
                break;
        }
    }

    private static string RepositoryPath(string relativePath)
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            string candidate = Path.Combine(directory, relativePath);
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                return candidate;
            }

            if (File.Exists(Path.Combine(directory, "Hexalith.Folders.slnx")))
            {
                return candidate;
            }

            directory = Directory.GetParent(directory)?.FullName;
        }

        return Path.Combine(AppContext.BaseDirectory, relativePath);
    }

    private static string ToRepositoryPath(string fullPath)
    {
        string root = RepositoryPath(".");
        return Path.GetRelativePath(root, fullPath).Replace(Path.DirectorySeparatorChar, '/');
    }

    private static string GetProjectBlock(string script, string projectPath)
    {
        int projectIndex = script.IndexOf($"project_path = '{projectPath}'", StringComparison.Ordinal);
        projectIndex.ShouldBeGreaterThanOrEqualTo(0, $"Missing baseline project entry for {projectPath}.");
        int nextProjectIndex = script.IndexOf("\n    [ordered]@{", projectIndex + projectPath.Length, StringComparison.Ordinal);
        int endIndex = nextProjectIndex >= 0 ? nextProjectIndex : script.IndexOf("\n)\n", projectIndex, StringComparison.Ordinal);
        endIndex.ShouldBeGreaterThan(projectIndex, $"Could not bound baseline project entry for {projectPath}.");
        return script[projectIndex..endIndex];
    }

    private static string GetScalar(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue($"Missing YAML scalar key '{key}'.");
        return value.ShouldBeOfType<YamlScalarNode>().Value.ShouldNotBeNull();
    }

    private static YamlMappingNode GetMapping(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue($"Missing YAML mapping key '{key}'.");
        return value.ShouldBeOfType<YamlMappingNode>();
    }

    private static YamlSequenceNode GetSequence(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue($"Missing YAML sequence key '{key}'.");
        return value.ShouldBeOfType<YamlSequenceNode>();
    }

    private static void AssertValidSourceStateJson(JsonElement sourceState)
    {
        sourceState.ValueKind.ShouldBe(JsonValueKind.Object);
        RequiredString(sourceState, "algorithm").ShouldBe("sha256");
        string digest = RequiredString(sourceState, "digest");
        Sha256HexPattern().IsMatch(digest).ShouldBeTrue($"source_state.digest must be 64 lowercase hex characters: '{digest}'.");
        sourceState.TryGetProperty("input_count", out JsonElement inputCount).ShouldBeTrue("Missing JSON property 'input_count'.");
        inputCount.ValueKind.ShouldBe(JsonValueKind.Number);
        inputCount.GetInt32().ShouldBeGreaterThan(0);

        string commitSha = RequiredString(sourceState, "commit_sha");
        bool validCommit = string.Equals(commitSha, "unavailable", StringComparison.Ordinal)
            || string.Equals(commitSha, "unborn", StringComparison.Ordinal)
            || CommitShaPattern().IsMatch(commitSha);
        validCommit.ShouldBeTrue($"source_state.commit_sha must be a 40-char lowercase hex SHA or sentinel: '{commitSha}'.");
    }

    private static void AssertMetadataOnlyDiagnostics(string combinedOutput, string fixtureRoot)
    {
        combinedOutput.ShouldNotContain(fixtureRoot, Case.Insensitive);
        combinedOutput.ShouldNotContain(fixtureRoot.Replace('\\', '/'), Case.Insensitive);
        ForbiddenDiagnosticPattern().IsMatch(combinedOutput).ShouldBeFalse($"Diagnostics must remain metadata-only: {combinedOutput}");

        foreach (string line in combinedOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string value = token.Contains('=', StringComparison.Ordinal)
                    ? token[(token.IndexOf('=', StringComparison.Ordinal) + 1)..]
                    : token;
                RootedPathPattern().IsMatch(value).ShouldBeFalse($"Diagnostic token must not contain an absolute path: {token}");
            }
        }
    }

    private static string CreateTempBaselineFixtureRepository()
    {
        string fixtureRoot = Path.Combine(Path.GetTempPath(), $"hexalith-baseline-ci-{Guid.NewGuid():N}");
        Directory.CreateDirectory(fixtureRoot);

        WriteFixtureFile(fixtureRoot, "src/Sample.cs", "public sealed class Sample { public int Version => 1; }\n");
        WriteFixtureFile(fixtureRoot, "tests/SampleTests.cs", "public sealed class SampleTests { }\n");
        WriteFixtureFile(fixtureRoot, "samples/Example.cs", "public sealed class Example { }\n");
        WriteFixtureFile(fixtureRoot, ".github/workflows/ci.yml", "name: CI\n");
        WriteFixtureFile(fixtureRoot, "docs/README.md", "# Docs\n");
        WriteFixtureFile(fixtureRoot, "deploy/manifest.yaml", "kind: Service\n");
        WriteFixtureFile(fixtureRoot, "scripts/helper.py", "print('v1')\n");
        WriteFixtureFile(fixtureRoot, "Hexalith.Folders.CI.slnx", "<Solution />\n");
        WriteFixtureFile(fixtureRoot, "Hexalith.Folders.slnx", "<Solution />\n");
        WriteFixtureFile(fixtureRoot, "Directory.Build.props", "<Project />\n");
        WriteFixtureFile(fixtureRoot, "Directory.Build.targets", "<Project />\n");
        WriteFixtureFile(fixtureRoot, "Directory.Packages.props", "<Project />\n");
        WriteFixtureFile(fixtureRoot, "global.json", "{\"sdk\":{\"version\":\"11.0.100\"}}\n");
        WriteFixtureFile(fixtureRoot, "nuget.config", "<configuration />\n");
        WriteFixtureFile(fixtureRoot, ".editorconfig", "root = true\n");
        WriteFixtureFile(fixtureRoot, ".gitmodules", "[submodule \"Hexalith.Builds\"]\n\tpath = references/Hexalith.Builds\n");
        WriteFixtureFile(fixtureRoot, "references/Hexalith.Builds/Props/Directory.Packages.props", "<Project />\n");

        RunGit(fixtureRoot, "init", "--initial-branch=main");
        CommitAllFixtureChanges(fixtureRoot, "chore: initial baseline fixture");
        return fixtureRoot;
    }

    private static void WriteFixtureFile(string fixtureRoot, string relativePath, string content)
    {
        string fullPath = Path.Combine(fixtureRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(fullPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void CommitAllFixtureChanges(string fixtureRoot, string message)
    {
        RunGit(fixtureRoot, "add", "-A");
        RunGit(
            fixtureRoot,
            "-c",
            "user.name=BaselineCiTest",
            "-c",
            "user.email=baseline-ci-test@example.invalid",
            "-c",
            "commit.gpgsign=false",
            "commit",
            "--no-verify",
            "-m",
            message);
    }

    private static void RunGit(string workingDirectory, params string[] arguments)
    {
        ProcessStartInfo startInfo = new("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.Environment.Remove("GIT_DIR");
        startInfo.Environment.Remove("GIT_WORK_TREE");
        startInfo.Environment.Remove("GIT_INDEX_FILE");

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo).ShouldNotBeNull();
        string stdOut = process.StandardOutput.ReadToEnd();
        string stdErr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, $"git {string.Join(' ', arguments)} failed: {stdOut}{stdErr}");
    }

    private static Task<(int ExitCode, string StandardOutput, string StandardError)> RunStubbedBaselineGateAsync(
        string fixtureRoot,
        bool mutateDuringPackageTest,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo startInfo = new("pwsh")
        {
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(
            """
            function global:dotnet {
                $global:LASTEXITCODE = 0
                if ($args.Count -ge 1 -and $args[0] -eq 'msbuild') {
                    $joined = $args -join ' '
                    if ($joined.Contains('-p:CI=false', [System.StringComparison]::Ordinal)) {
                        '{"Properties":{"Configuration":"Debug","UseHexalithProjectReferences":"true","UseNuGetDeps":"false","HexalithEventStoreFromSource":"true","HexalithTenantsFromSource":"true","HexalithMemoriesFromSource":"true","HexalithFrontComposerFromSource":"true","HexalithFrontComposerTestingFromSource":"true"}}'
                        return
                    }
                    if ($joined.Contains('-p:Configuration=Release', [System.StringComparison]::Ordinal)) {
                        '{"Properties":{"Configuration":"Release","UseHexalithProjectReferences":"false","UseNuGetDeps":"true","HexalithEventStoreFromSource":"","HexalithTenantsFromSource":"","HexalithMemoriesFromSource":"","HexalithFrontComposerFromSource":"","HexalithFrontComposerTestingFromSource":""}}'
                        return
                    }
                    '{"Properties":{"Configuration":"Debug","UseHexalithProjectReferences":"false","UseNuGetDeps":"true","HexalithEventStoreFromSource":"","HexalithTenantsFromSource":"","HexalithMemoriesFromSource":"","HexalithFrontComposerFromSource":"","HexalithFrontComposerTestingFromSource":""}}'
                    return
                }
                if ($args -contains '-class') {
                    'Total: 1, Errors: 0, Failed: 0, Skipped: 0'
                    return
                }
                if ($env:BASELINE_CI_TEST_MUTATE -eq '1' -and $args.Count -ge 2 -and $args[0] -eq 'test' -and ($args -contains '-p:UseNuGetDeps=true')) {
                    $samplePath = Join-Path $env:BASELINE_CI_TEST_ROOT 'src/Sample.cs'
                    [System.IO.File]::WriteAllText($samplePath, "public sealed class Sample { public int Version => 99; }`n", [System.Text.UTF8Encoding]::new($false))
                }
            }
            & $env:BASELINE_CI_GATE_SCRIPT -SkipRestoreBuild -RepositoryRootOverride $env:BASELINE_CI_TEST_ROOT
            exit $LASTEXITCODE
            """);
        startInfo.Environment["BASELINE_CI_GATE_SCRIPT"] = RepositoryPath(GateScriptPath);
        startInfo.Environment["BASELINE_CI_TEST_ROOT"] = fixtureRoot;
        startInfo.Environment["BASELINE_CI_TEST_MUTATE"] = mutateDuringPackageTest ? "1" : "0";
        startInfo.Environment.Remove("GIT_DIR");
        startInfo.Environment.Remove("GIT_WORK_TREE");
        startInfo.Environment.Remove("GIT_INDEX_FILE");

        return RunProcessAsync(startInfo, cancellationToken);
    }

    private static Task<(int ExitCode, string StandardOutput, string StandardError)> RunFreshnessCheckAsync(
        string fixtureRoot,
        bool invalidateStaleReport,
        string? reportPathOverride,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo startInfo = new("pwsh")
        {
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(RepositoryPath(GateScriptPath));
        startInfo.ArgumentList.Add("-VerifyReportFreshness");
        startInfo.ArgumentList.Add("-RepositoryRootOverride");
        startInfo.ArgumentList.Add(fixtureRoot);
        if (invalidateStaleReport)
        {
            startInfo.ArgumentList.Add("-InvalidateStaleReport");
        }

        if (!string.IsNullOrWhiteSpace(reportPathOverride))
        {
            startInfo.ArgumentList.Add("-ReportPath");
            startInfo.ArgumentList.Add(reportPathOverride);
        }

        startInfo.Environment.Remove("GIT_DIR");
        startInfo.Environment.Remove("GIT_WORK_TREE");
        startInfo.Environment.Remove("GIT_INDEX_FILE");

        return RunProcessAsync(startInfo, cancellationToken);
    }

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunProcessAsync(
        ProcessStartInfo startInfo,
        CancellationToken cancellationToken)
    {
        using Process process = Process.Start(startInfo).ShouldNotBeNull();
        Task<string> stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(true);
        string stdOut = await stdOutTask.ConfigureAwait(true);
        string stdErr = await stdErrTask.ConfigureAwait(true);
        return (process.ExitCode, stdOut, stdErr);
    }

    private static void TryDeleteDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort temp cleanup.
        }
    }

    [GeneratedRegex(@"git\s+submodule\s+update\s+--init\s+(?:[^\r\n]*\s)?--recursive|--recursive", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecursiveSubmodulePattern();

    [GeneratedRegex(@"project_path\s*=\s*'(?<value>[^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectPathAssignmentPattern();

    [GeneratedRegex(@"^(?:[A-Za-z]:[\\/]|/|\\\\)", RegexOptions.CultureInvariant)]
    private static partial Regex RootedPathPattern();

    [GeneratedRegex(@"^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256HexPattern();

    [GeneratedRegex(@"^[0-9a-f]{40}$", RegexOptions.CultureInvariant)]
    private static partial Regex CommitShaPattern();

    [GeneratedRegex(@"secrets\.|authorization:|bearer\s+|access_token|refresh_token|diff --git|raw file contents|provider payload|environment dump", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenDiagnosticPattern();
}

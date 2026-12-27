using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Hexalith.Folders.Testing.Paths;
using Shouldly;

using Xunit;

using YamlDotNet.RepresentationModel;

namespace Hexalith.Folders.Contracts.Tests.Deployment;

/// <summary>
/// Static conformance gate for the Story 7.13 consumer references. Every inventory is re-derived from the
/// authoritative source (the OpenAPI Contract Spine, the parity oracle, <c>FoldersExitCodes</c>) and asserted
/// equal to the published docs with exact cardinality, so the docs cannot silently drift from the contract.
/// All assertions route through the same parsers/scanners the negative controls exercise.
/// </summary>
public sealed partial class ConsumerDocsConformanceTests
{
    private const string SpinePath = "src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml";
    private const string ParityPath = "tests/fixtures/parity-contract.yaml";
    private const string ExitCodesPath = "src/Hexalith.Folders.Cli/FoldersExitCodes.cs";
    private const string ManifestPath = "tests/fixtures/pattern-example-manifest.yaml";
    private const string ArchitecturePath = "_bmad-output/planning-artifacts/architecture.md";

    private const string ApiReferencePath = "docs/sdk/api-reference.md";
    private const string QuickstartPath = "docs/sdk/quickstart.md";
    private const string CliReferencePath = "docs/sdk/cli-reference.md";
    private const string McpReferencePath = "docs/sdk/mcp-reference.md";
    private const string AuthenticationPath = "docs/sdk/authentication.md";
    private const string WorkspaceDiagramPath = "docs/diagrams/workspace-lifecycle.md";
    private const string FileCommitDiagramPath = "docs/diagrams/file-commit-flow.md";
    private const string AuthAclDiagramPath = "docs/diagrams/auth-acl-decision-flow.md";

    private const string GateScriptPath = "tests/tools/run-consumer-docs-gates.ps1";
    private const string ReportPath = "_bmad-output/gates/consumer-docs/latest.json";

    private const string RootPackagesPropsPath = "Directory.Packages.props";
    private const string BuildsPackagesPropsPath = "references/Hexalith.Builds/Props/Directory.Packages.props";
    private const string E2eCiGatesDocPath = "docs/operations/e2e-ci-gates.md";
    private const string TestsReadmePath = "tests/README.md";
    private const string UiE2eReadmePath = "tests/Hexalith.Folders.UI.E2E.Tests/README.md";
    private const string UiE2eTestsDirectoryPath = "tests/Hexalith.Folders.UI.E2E.Tests";

    private const string GoldenLifecycleExampleId = "consumer-golden-lifecycle-ordering";

    private static readonly string[] RequiredDocs =
    [
        ApiReferencePath,
        QuickstartPath,
        CliReferencePath,
        McpReferencePath,
        AuthenticationPath,
        WorkspaceDiagramPath,
        FileCommitDiagramPath,
        AuthAclDiagramPath,
    ];

    private static readonly string[] PreSdkFailureKinds = ["usage_error", "credential_missing"];

    private static readonly string[] AllowedPlaceholderHostSuffixes =
        [".invalid", ".internal", ".example", ".localhost", ".test"];

    [Fact]
    public void RequiredConsumerReferenceDocsExist()
    {
        foreach (string doc in RequiredDocs)
        {
            AssertDocExists(doc);
        }
    }

    [Fact]
    public void ApiReferenceOperationAndTagInventoryEqualsSpine()
    {
        (HashSet<string> spineOps, HashSet<string> spineTags) = ParseSpineInventory();

        // Non-empty floor so exact bijection below cannot pass vacuously on a truncated parse.
        spineOps.ShouldNotBeEmpty("the spine must carry canonical operations.");
        spineTags.ShouldNotBeEmpty("the spine must carry canonical tag groups.");

        string doc = ReadText(ApiReferencePath);

        HashSet<string> docOps = new(StringComparer.Ordinal);
        foreach (Match match in DocOperationRow().Matches(doc))
        {
            docOps.Add(match.Groups[1].Value);
        }

        HashSet<string> docTags = new(StringComparer.Ordinal);
        foreach (Match match in DocTagHeading().Matches(doc))
        {
            docTags.Add(match.Groups[1].Value);
        }

        AssertSetEquals(docOps, spineOps, "API reference operation inventory must equal the spine exactly.");
        AssertSetEquals(docTags, spineTags, "API reference tag-group inventory must equal the spine exactly.");
    }

    [Fact]
    public void CliReferenceExitCodeRowsEqualFoldersExitCodes()
    {
        (HashSet<int> codes, Dictionary<string, int> byName) = ParseFoldersExitCodes();
        codes.ShouldNotBeEmpty("FoldersExitCodes must define canonical exit codes.");

        string doc = ReadText(CliReferencePath);
        HashSet<int> docCodes = new();
        Dictionary<string, int> docByName = new(StringComparer.Ordinal);
        foreach (Match match in DocExitCodeRow().Matches(doc))
        {
            int code = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            docCodes.Add(code);
            docByName[match.Groups[2].Value] = code;
        }

        AssertSetEquals(docCodes.Select(c => c.ToString(CultureInfo.InvariantCulture)),
            codes.Select(c => c.ToString(CultureInfo.InvariantCulture)),
            "CLI reference exit-code rows must equal the FoldersExitCodes set exactly.");

        // Each documented constant must project to the same code the source declares (no relabeled rows).
        foreach ((string name, int code) in byName)
        {
            docByName.ShouldContainKey(name);
            docByName[name].ShouldBe(code, name);
        }
    }

    [Fact]
    public void McpReferenceEnumeratesAllFortyNineToolsAndTwoResources()
    {
        (HashSet<string> spineOps, _) = ParseSpineInventory();
        HashSet<string> expectedTools = spineOps.Select(Kebab).ToHashSet(StringComparer.Ordinal);
        expectedTools.ShouldNotBeEmpty("the spine must produce canonical MCP tools.");

        string doc = ReadText(McpReferencePath);

        Dictionary<string, string> docTools = new(StringComparer.Ordinal);
        foreach (Match match in McpToolRow().Matches(doc))
        {
            docTools[match.Groups[1].Value] = match.Groups[2].Value;
        }

        AssertSetEquals(docTools.Keys, expectedTools, "MCP reference must enumerate every spine tool exactly.");

        // Every documented tool name must be the kebab-case of its operationId (no renamed tools).
        foreach ((string tool, string operationId) in docTools)
        {
            Kebab(operationId).ShouldBe(tool, operationId);
            spineOps.ShouldContain(operationId, tool);
        }

        // Exactly two read-only resources with their exact URI templates.
        HashSet<string> resourceNames = new(StringComparer.Ordinal);
        foreach (Match match in McpResourceUri().Matches(doc))
        {
            resourceNames.Add(match.Groups[1].Value);
        }

        AssertSetEquals(resourceNames, ["folder-tree", "audit-trail"], "MCP reference must enumerate exactly 2 resources.");
        doc.ShouldContain("folders://folder-tree/{folderId}/{workspaceId}/{taskId}");
        doc.ShouldContain("folders://audit-trail/{folderId}");
    }

    [Fact]
    public void McpReferenceFailureKindCatalogEqualsOraclePlusPreSdkKinds()
    {
        HashSet<string> oracleKinds = ParseOracleFailureKinds();
        oracleKinds.ShouldNotBeEmpty("The oracle must carry outcome_mapping failure kinds.");
        oracleKinds.ShouldNotContain("none");

        HashSet<string> expected = new(oracleKinds, StringComparer.Ordinal);
        foreach (string preSdk in PreSdkFailureKinds)
        {
            expected.Add(preSdk);
        }

        expected.Count.ShouldBe(oracleKinds.Count + PreSdkFailureKinds.Length);

        HashSet<string> docKinds = ParseDocFailureKinds(ReadText(McpReferencePath));
        AssertSetEquals(docKinds, expected, "MCP failure-kind catalog must equal the oracle set plus the pre-SDK kinds.");
    }

    [Fact]
    public void AllPublishedConsumerDocsStayMetadataOnly()
    {
        foreach (string doc in RequiredDocs)
        {
            AssertDocMetadataOnly(ReadText(doc));
        }
    }

    [Fact]
    public void ConsumerDocsGateScriptFailsClosedAndEmitsBoundedEvidence()
    {
        string script = ReadText(GateScriptPath);
        foreach (string required in new[]
        {
            "#Requires -Version 7",
            "Set-StrictMode -Version Latest",
            "$ErrorActionPreference = 'Stop'",
            ReportPath,
            "$LASTEXITCODE",
            "utf8NoBOM",
            "diagnostic_policy",
            "metadata-only",
            "Push-Location",
            "Pop-Location",
            "behavioral-trx-gate-helpers.ps1",
            "Test-BehavioralTrxGateResult",
            "xunit",
            "Hexalith.Folders.Contracts.Tests.Deployment.ConsumerDocsConformanceTests",
            "--filter-class $testClass",
            "--list-tests",
            "--report-xunit-trx --report-xunit-trx-filename $trxName",
        })
        {
            script.ShouldContain(required, Case.Sensitive);
        }

        script.ShouldNotContain("$runnerMethods", Case.Sensitive);
        script.ShouldNotContain("47-tools-2-resources", Case.Sensitive);
        script.ShouldNotContain(".github/workflows/", Case.Insensitive);
        script.ShouldNotContain(string.Concat("--", "recursive"), Case.Insensitive);
    }

    [Fact]
    public void ConsumerDocsLatestReportStaysMetadataOnlyWhenPresent()
    {
        string fullReportPath = RepositoryPath(ReportPath);
        if (!File.Exists(fullReportPath))
        {
            return;
        }

        using JsonDocument document = JsonDocument.Parse(ReadText(ReportPath));
        JsonElement root = document.RootElement;

        RequiredString(root, "gate").ShouldBe("consumer-docs");
        RequiredString(root, "diagnostic_policy").ShouldBe("metadata-only");
        RequiredString(root, "report_path").ShouldBe(ReportPath);
        AssertMetadataOnlyJson(root);
    }

    [Fact]
    public void PatternExampleManifestRegistersCompilableGoldenLifecycleExample()
    {
        YamlMappingNode entry = FindManifestExample(GoldenLifecycleExampleId);
        AssertManifestEntryValid(entry);
        Scalar(entry, "classification").ShouldBe("compilable-csharp");
        File.Exists(RepositoryPath("tests/tools/pattern-examples/ConsumerGoldenLifecycleExample.cs")).ShouldBeTrue();
    }

    [Fact]
    public void ApiReferenceDocumentsSecurityHeadersAndProblemDetailsFromSpine()
    {
        YamlMappingNode root = LoadSingleYamlDocument(SpinePath).ShouldBeOfType<YamlMappingNode>();
        Scalar(Mapping(root, "info"), "title").ShouldBe("Hexalith.Folders API");
        Scalar(Mapping(root, "info"), "version").ShouldBe("v2");

        YamlMappingNode oidc = Mapping(Mapping(Mapping(root, "components"), "securitySchemes"), "oidcBearer");
        Scalar(oidc, "type").ShouldBe("openIdConnect");

        string doc = ReadText(ApiReferencePath);
        foreach (string required in new[]
        {
            "OpenAPI 3.1.0",
            "Hexalith.Folders API",
            "version `v2`",
            "`oidcBearer`",
            "`type: openIdConnect`",
            "`Idempotency-Key`",
            "`X-Correlation-Id`",
            "`X-Hexalith-Task-Id`",
            "non-mutating (`GET`) operations MUST NOT accept `Idempotency-Key`",
            "`ValidateProviderReadiness`",
            "`POST /api/v2/provider-readiness/validations`",
            "`ProblemDetails`",
            "`category`",
            "`code`",
            "`message`",
            "`correlationId`",
            "`taskId`",
            "`retryable`",
            "`clientAction`",
            "`details.visibility`",
        })
        {
            doc.ShouldContain(required, Case.Sensitive);
        }

        YamlSequenceNode problemRequired = Sequence(Mapping(Mapping(Mapping(root, "components"), "schemas"), "ProblemDetails"), "required");
        AssertSetEquals(problemRequired.Children.OfType<YamlScalarNode>().Select(node => node.Value.ShouldNotBeNull()),
            ["type", "title", "status", "category", "code", "message", "correlationId", "retryable", "clientAction", "details"],
            "ProblemDetails required fields must stay aligned with the spine.");

        int idempotencyKeyedOperations = 0;
        int getOperations = 0;
        bool validateProviderReadinessChecked = false;

        foreach ((string method, YamlMappingNode operation) in EnumerateSpineOperations())
        {
            string operationId = Scalar(operation, "operationId");
            HashSet<string> parameterNames = ReadOperationParameterNames(operation);

            if (method == "get")
            {
                getOperations++;
                parameterNames.ShouldNotContain("IdempotencyKey", operationId);
                parameterNames.ShouldNotContain("Idempotency-Key", operationId);
            }

            if (OperationHasRequiredIdempotency(operation))
            {
                idempotencyKeyedOperations++;
                parameterNames.ShouldContain("IdempotencyKey", operationId);
                parameterNames.ShouldContain("CorrelationId", operationId);
                (parameterNames.Contains("TaskId") || parameterNames.Contains("X-Hexalith-Task-Id")).ShouldBeTrue(operationId);
            }

            if (operationId == "ValidateProviderReadiness")
            {
                method.ShouldBe("post");
                OperationHasRequiredIdempotency(operation).ShouldBeFalse(operationId);
                parameterNames.ShouldNotContain("IdempotencyKey", operationId);
                validateProviderReadinessChecked = true;
            }
        }

        idempotencyKeyedOperations.ShouldBeGreaterThan(0);
        getOperations.ShouldBeGreaterThan(0);
        validateProviderReadinessChecked.ShouldBeTrue();
    }

    [Fact]
    public void SdkReferencesPinGoldenLifecycleAndIdempotencyHelperTrap()
    {
        string api = ReadText(ApiReferencePath);
        string quickstart = ReadText(QuickstartPath);
        string example = ReadText("tests/tools/pattern-examples/ConsumerGoldenLifecycleExample.cs");

        string lifecycleSection = SectionFrom(api, "### Golden lifecycle ordering");
        AssertIncreasing(lifecycleSection,
        [
            "ConfigureProviderBinding",
            "ValidateProviderReadiness",
            "CreateRepositoryBackedFolder",
            "PrepareWorkspace",
            "LockWorkspace",
            "UploadFile",
            "CommitWorkspace",
            "GetWorkspaceStatus",
            "ListAuditTrail",
        ]);

        foreach (string operation in new[]
        {
            "ConfigureProviderBindingAsync",
            "ValidateProviderReadinessAsync",
            "CreateRepositoryBackedFolderAsync",
            "PrepareWorkspaceAsync",
            "LockWorkspaceAsync",
            "CommitWorkspaceAsync",
            "GetWorkspaceStatusAsync",
            "ListAuditTrailAsync",
        })
        {
            example.ShouldContain(operation, Case.Sensitive);
        }

        api.ShouldContain("PrepareWorkspaceRequest.ComputeIdempotencyHash(folderId, workspaceId, taskId)", Case.Sensitive);
        api.ShouldContain("`(folderId, workspaceId, taskId)`", Case.Sensitive);
        api.ShouldContain("`(folderId, taskId, workspaceId)`", Case.Sensitive);
        api.ShouldContain("HexalithFoldersGeneratedArtifacts.HelperSchemaVersion", Case.Sensitive);
        quickstart.ShouldContain("HexalithFoldersGeneratedArtifacts.HelperSchemaVersion", Case.Sensitive);
        NormalizeWhitespace(quickstart).ShouldContain("pass spine path order or use named arguments", Case.Sensitive);
    }

    [Fact]
    public void CliReferencePinsCommandGroupsCredentialPrecedenceAndMutationRules()
    {
        string doc = ReadText(CliReferencePath);
        HashSet<string> groups = CliGroupHeading().Matches(doc)
            .Select(static match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        AssertSetEquals(groups, ["provider", "folder", "workspace", "file", "commit", "context", "audit"],
            "CLI reference must publish the canonical top-level groups.");

        (HashSet<string> spineOps, _) = ParseSpineInventory();
        MatchCollection cliRows = CliCommandRow().Matches(doc);
        cliRows.Count.ShouldBeGreaterThan(0, "CLI reference must enumerate leaf commands.");
        foreach (Match row in cliRows)
        {
            string opId = row.Groups["op"].Value;
            spineOps.ShouldContain(opId, $"CLI reference row references unknown spine operation '{opId}'.");
        }

        AssertIncreasing(doc, ["`HEXALITH_TOKEN`", "`~/.hexalith/credentials.json`", "`--token` / `-t`"]);
        string systemCommandLineVersion = ResolveCentralPackageVersion("System.CommandLine");
        foreach (string required in new[]
        {
            "`--base-address`",
            "`HEXALITH_FOLDERS_BASE_ADDRESS`",
            "`--output`",
            "`human`",
            "`json`",
            "`--task-id`",
            "`--idempotency-key`",
            "`--allow-auto-key`",
            "reject `--idempotency-key`",
            "exit `64`",
            "`--request`",
            "inline JSON",
            "`@path`",
            "stdin",
            "`commit create`",
            $"(System.CommandLine {systemCommandLineVersion})",
            $"System.CommandLine {systemCommandLineVersion} token table",
        })
        {
            doc.ShouldContain(required, Case.Sensitive);
        }
    }

    /// <summary>
    /// Verifies that every pinned package version documented in the CLI and MCP consumer references matches
    /// the authoritative version resolved from central package management (<c>Directory.Packages.props</c>
    /// and <c>references/Hexalith.Builds/Props/Directory.Packages.props</c>).
    /// </summary>
    [Fact]
    public void ConsumerDocsPackageVersionsMatchCentralPackageManagement()
    {
        string mcpVersion = ResolveCentralPackageVersion("ModelContextProtocol");
        string systemCommandLineVersion = ResolveCentralPackageVersion("System.CommandLine");

        AssertPackageVersionsInDoc(
            ReadText(McpReferencePath),
            "ModelContextProtocol",
            ModelContextProtocolVersionPattern(),
            mcpVersion,
            expectedMinimumOccurrences: 1,
            McpReferencePath,
            [$"(ModelContextProtocol {mcpVersion})"]);

        AssertPackageVersionsInDoc(
            ReadText(CliReferencePath),
            "System.CommandLine",
            SystemCommandLineVersionPattern(),
            systemCommandLineVersion,
            expectedMinimumOccurrences: 2,
            CliReferencePath,
            [
                $"(System.CommandLine {systemCommandLineVersion})",
                $"System.CommandLine {systemCommandLineVersion} token table",
            ]);
    }

    /// <summary>
    /// Derives the UI E2E test-case counts directly from <c>tests/Hexalith.Folders.UI.E2E.Tests</c> source files
    /// and asserts lockstep agreement across <c>docs/operations/e2e-ci-gates.md</c>, <c>tests/README.md</c>,
    /// and <c>tests/Hexalith.Folders.UI.E2E.Tests/README.md</c>.
    /// </summary>
    [Fact]
    public void UiE2eTestCountsStayInLockstepAcrossDocsAndSource()
    {
        Dictionary<string, int> counts = DeriveUiE2eTestCounts();
        AssertSetEquals(
            counts.Keys,
            ["Accessibility", "Responsive", "Smoke", "StateLabels"],
            "UI E2E test namespaces must match the four documented areas.");

        AssertE2eCountsInDocs(
            ReadText(E2eCiGatesDocPath),
            ReadText(TestsReadmePath),
            ReadText(UiE2eReadmePath),
            counts);
    }

    [Fact]
    public void McpReferencePinsToolGroupCountsTransportDiscoveryAndFailureDrift()
    {
        string doc = ReadText(McpReferencePath);

        MatchCollection sectionHeadings = McpToolGroupHeading().Matches(doc);
        sectionHeadings.Count.ShouldBeGreaterThan(0, "MCP reference must declare tool-group sections linked to source files.");

        HashSet<string> documentedAcrossSections = new(StringComparer.Ordinal);
        foreach (Match heading in sectionHeadings)
        {
            string sourceFile = heading.Groups["file"].Value;
            HashSet<string> sourceTools = ParseMcpSourceToolNames($"src/Hexalith.Folders.Mcp/Tools/{sourceFile}");
            sourceTools.ShouldNotBeEmpty($"MCP tool source '{sourceFile}' must declare at least one [McpServerTool].");

            string section = SectionFrom(doc, heading.Value);
            HashSet<string> sectionTools = McpToolRow().Matches(section)
                .Select(static match => match.Groups[1].Value)
                .ToHashSet(StringComparer.Ordinal);

            AssertSetEquals(sectionTools, sourceTools, $"MCP reference section '{heading.Value}' must match [McpServerTool] declarations in {sourceFile} exactly.");
            documentedAcrossSections.UnionWith(sectionTools);
        }

        (HashSet<string> spineOps, _) = ParseSpineInventory();
        AssertSetEquals(
            documentedAcrossSections,
            spineOps.Select(Kebab),
            "The union of MCP reference tool-group sections must match all OpenAPI spine operations.");

        foreach (string required in new[]
        {
            "Transport: stdio",
            "`stdout` carries the JSON-RPC channel",
            "`stderr` only",
            "Discovery: assembly attributes",
            "`WithToolsFromAssembly()`",
            "`WithResourcesFromAssembly()`",
            "`server-manifest.json`",
            "caller-supplied `idempotencyKey`",
            "no auto-key path",
            "`taskId`",
            "`range_unsatisfiable`",
            "`internal_error`",
            "`unknown_provider_outcome`",
        })
        {
            doc.ShouldContain(required, Case.Sensitive);
        }
    }

    [Fact]
    public void AuthenticationReferencePinsS2ClaimProvenanceAndCredentialSources()
    {
        string doc = ReadText(AuthenticationPath);
        foreach (string handler in new[]
        {
            "samples/Hexalith.Folders.Sample/BearerTokenHandler.cs",
            "src/Hexalith.Folders.Cli/Composition/BearerTokenHandler.cs",
            "src/Hexalith.Folders.Mcp/Composition/BearerTokenHandler.cs",
        })
        {
            doc.ShouldContain(handler, Case.Sensitive);
            File.Exists(RepositoryPath(handler)).ShouldBeTrue(handler);
        }

        foreach (string required in new[]
        {
            "ValidateIssuer = true",
            "ValidateAudience = true",
            "ValidateLifetime = true",
            "ValidateIssuerSigningKey = true",
            "RequireSignedTokens = true",
            "RequireExpirationTime = true",
            "ClockSkew = 60 seconds",
            "10 minutes",
            "1 minute",
            "JWT-only",
            "no token-introspection",
            "`sub`",
            "`eventstore:tenant`",
            "`eventstore:permission`",
            "Comparison inputs only",
            "`Authority`",
            "`MetadataAddress`",
            "`ValidIssuer`",
            "`Audience`",
            "`RequireHttpsMetadata`",
            "`HEXALITH_TOKEN`",
            "`~/.hexalith/credentials.json`",
            "`--token` / `-t`",
            "`api://hexalith-folders-production.invalid`",
        })
        {
            doc.ShouldContain(required, Case.Sensitive);
        }
    }

    [Fact]
    public void LifecycleDiagramsRenderThreeMermaidFencesWithExpectedDiagramTypes()
    {
        Dictionary<string, string> expectedDiagramTypes = new(StringComparer.Ordinal)
        {
            [WorkspaceDiagramPath] = "stateDiagram-v2",
            [FileCommitDiagramPath] = "flowchart TD",
            [AuthAclDiagramPath] = "flowchart TD",
        };

        foreach ((string path, string diagramType) in expectedDiagramTypes)
        {
            string doc = NormalizeLineEndings(ReadText(path));
            CountOccurrences(doc, "```mermaid\n").ShouldBe(1, $"{path} must have exactly one Mermaid fence.");
            doc.ShouldContain($"```mermaid\n{diagramType}", Case.Sensitive);
        }
    }

    [Fact]
    public void WorkspaceLifecycleDiagramDispositionTableMatchesC6StateCatalog()
    {
        Dictionary<string, string> matrix = ParseC6StateDispositions();
        matrix.ShouldNotBeEmpty("C6 must enumerate the canonical state catalog.");

        string diagram = ReadText(WorkspaceDiagramPath);
        foreach ((string state, string disposition) in matrix)
        {
            diagram.ShouldContain($"| `{state}` | {disposition} |", Case.Sensitive);
            diagram.ShouldContain($"state \"{PreferredDispositionLabel(disposition)} · {state}\" as {state}", Case.Sensitive);
        }
    }

    [Fact]
    public void WorkspaceLifecycleDiagramEventLabelsEqualC6EventVocabulary()
    {
        HashSet<string> matrixEvents = ParseC6EventVocabulary();
        matrixEvents.ShouldNotBeEmpty("C6 must enumerate active MVP events.");

        string diagram = ReadText(WorkspaceDiagramPath);
        HashSet<string> diagramEvents = StateTransitionEvent().Matches(diagram)
            .Select(static match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        AssertSetEquals(diagramEvents, matrixEvents,
            "workspace lifecycle diagram transition events must equal the C6 event vocabulary exactly.");
    }

    [Fact]
    public void WorkspaceLifecycleDiagramEdgesEqualArchitectureC6Matrix()
    {
        HashSet<string> matrixEdges = ParseArchitectureC6Transitions();
        matrixEdges.ShouldNotBeEmpty("C6 architecture matrix must enumerate positive transition edges.");

        string diagram = ReadText(WorkspaceDiagramPath);
        HashSet<string> diagramEdges = DiagramTransitionEdge().Matches(diagram)
            .Select(static match => $"{match.Groups["from"].Value}->{match.Groups["to"].Value}:{match.Groups["event"].Value}")
            .ToHashSet(StringComparer.Ordinal);

        AssertSetEquals(diagramEdges, matrixEdges,
            "workspace lifecycle diagram edges must equal the architecture C6 transition matrix exactly.");
    }

    [Fact]
    public void FileCommitFlowDiagramNodesAreCanonicalSpineOperations()
    {
        (HashSet<string> spineOps, _) = ParseSpineInventory();
        spineOps.ShouldNotBeEmpty("the spine must carry canonical operations.");

        string diagram = ReadText(FileCommitDiagramPath);
        HashSet<string> nodeOps = FlowOperationNode().Matches(diagram)
            .Select(static match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        string[] requiredCommitOps =
        [
            "LockWorkspace",
            "AddFile",
            "ChangeFile",
            "RemoveFile",
            "CommitWorkspace",
            "GetProviderOutcome",
            "GetCommitEvidence",
            "GetReconciliationStatus",
            "GetWorkspaceStatus",
        ];

        AssertSetEquals(nodeOps, requiredCommitOps, "file-commit flow must trace the canonical commit-path operations.");
        foreach (string op in nodeOps)
        {
            spineOps.ShouldContain(op, $"file-commit flow node '{op}' must be a canonical spine operation.");
        }
    }

    [Fact]
    public void AuthAclDecisionFlowEncodesFixedSixLayerDenyByDefaultOrder()
    {
        string diagram = ReadText(AuthAclDiagramPath);
        string normalized = NormalizeWhitespace(diagram);
        string expectedOrder = string.Join(" \u2192 ",
        [
            "JWT validation",
            "EventStore claim transform",
            "tenant-access projection freshness",
            "folder ACL",
            "EventStore validator",
            "Dapr deny-by-default policy",
        ]);

        normalized.ShouldContain(expectedOrder, Case.Sensitive);
        foreach (string layerNode in new[]
        {
            "Jwt{\"JWT validation",
            "Claims{\"EventStore claim transform",
            "Freshness{\"Tenant-access projection freshness",
            "Acl{\"Folder ACL evidence",
            "Validator{\"EventStore validator",
            "Dapr{\"Dapr deny-by-default policy",
        })
        {
            diagram.ShouldContain(layerNode, Case.Sensitive);
        }

        diagram.ShouldContain("Deny[\"Deny (safe, metadata-only Problem Details)\"]", Case.Sensitive);
        diagram.ShouldContain("Each layer is **deny-by-default**", Case.Sensitive);
    }

    [Fact]
    public void NegativeControlsRejectVacuousAndUnsafeConsumerDocsEvidence()
    {
        // 1. Missing doc must fail the existence assertion (same helper the required-docs gate uses).
        Should.Throw<ShouldAssertException>(() => AssertDocExists("docs/sdk/this-doc-does-not-exist.md"));

        // 2. A wrong operation count must fail the inventory-equality assertion in both directions.
        (HashSet<string> spineOps, _) = ParseSpineInventory();
        HashSet<string> missingOne = new(spineOps, StringComparer.Ordinal);
        missingOne.Remove(spineOps.First());
        Should.Throw<ShouldAssertException>(() => AssertSetEquals(missingOne, spineOps, "missing op"));
        HashSet<string> extraOne = new(spineOps, StringComparer.Ordinal) { "PhantomOperation" };
        Should.Throw<ShouldAssertException>(() => AssertSetEquals(extraOne, spineOps, "extra op"));

        // 3. A stale exit-code row (dropped 64, injected 99) must fail the exit-code equality.
        (HashSet<int> codes, _) = ParseFoldersExitCodes();
        HashSet<int> staleCodes = new(codes) { 99 };
        staleCodes.Remove(64);
        Should.Throw<ShouldAssertException>(() => AssertSetEquals(
            staleCodes.Select(c => c.ToString(CultureInfo.InvariantCulture)),
            codes.Select(c => c.ToString(CultureInfo.InvariantCulture)),
            "stale exit code"));

        // 4. Leaked absolute paths, bearer tokens, and non-.invalid issuers must each fail the SAME scanner
        //    that guards the real docs — not a standalone assertion.
        Should.Throw<ShouldAssertException>(() => AssertDocMetadataOnly("evidence at /home/runner/work/leaked.txt"));
        Should.Throw<ShouldAssertException>(() => AssertDocMetadataOnly("Authorization: Bearer eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJhY3RvciJ9.signaturesegment"));
        Should.Throw<ShouldAssertException>(() => AssertDocMetadataOnly("issuer: https://login.contoso.com/realms/corp"));

        // Approved placeholder forms must pass the same scanner.
        Should.NotThrow(() => AssertDocMetadataOnly(
            "issuer https://oidc.production.invalid/realms/hexalith-folders and dashboard https://localhost:17000"));

        // 5. A malformed manifest entry (synthetic_data_only=false) must fail manifest validation.
        YamlMappingNode malformed = new();
        malformed.Add("example_id", "bad-example");
        malformed.Add("classification", "compilable-csharp");
        malformed.Add("marker", "<!-- hexalith-example: compile-csharp -->");
        malformed.Add("synthetic_data_only", "false");
        malformed.Add("source_path", "tests/tools/pattern-examples/ConsumerGoldenLifecycleExample.cs");
        Should.Throw<ShouldAssertException>(() => AssertManifestEntryValid(malformed));

        // Malformed YAML/JSON must fail to parse rather than pass vacuously.
        Should.Throw<JsonException>(() => JsonDocument.Parse("{ \"gate\": \"consumer-docs\", "));
    }

    [Theory]
    [InlineData("synthetic_data_only: true", true)]
    [InlineData("synthetic_data_only: True", true)]
    [InlineData("!!str synthetic_data_only: TRUE", true)]
    [InlineData("synthetic_data_only: !!bool 'true'", true)]
    [InlineData("synthetic_data_only: 'true'", false)]
    [InlineData("synthetic_data_only: !!str true", false)]
    [InlineData("synthetic_data_only: 1", false)]
    [InlineData("synthetic_data_only: yes", false)]
    [InlineData("synthetic_data_only: False", false)]
    [InlineData("synthetic_data_only: true\n!!str synthetic_data_only: true", false)]
    public void PatternExampleManifestRequiresAnUnambiguousYamlCoreTrue(string flag, bool accepted)
    {
        using StringReader input = new(flag);
        YamlStream stream = new();
        stream.Load(input);
        YamlMappingNode entry = (YamlMappingNode)stream.Documents[0].RootNode;
        entry.Add("classification", "compilable-csharp");
        entry.Add("marker", "<!-- hexalith-example: compile-csharp -->");
        entry.Add("source_path", "tests/tools/pattern-examples/ConsumerGoldenLifecycleExample.cs");

        if (accepted)
        {
            AssertManifestEntryValid(entry);
        }
        else
        {
            Should.Throw<ShouldAssertException>(() => AssertManifestEntryValid(entry))
                .Message.ShouldContain("Pattern examples must be synthetic-data-only.");
        }
    }

    /// <summary>
    /// Negative controls exercising the central package version resolver, package-version doc guard,
    /// E2E source test-case parser, and E2E doc count lockstep guard so regressions fail closed.
    /// </summary>
    [Fact]
    public void NegativeControlsRejectDriftedPackagePinsAndE2eCounts()
    {
        const string buildsProps = """
            <Project>
              <PropertyGroup>
                <DemoVersion Condition="'$(DemoVersion)' == ''">1.0.0</DemoVersion>
                <EmptyProp Condition="'$(EmptyProp)' == ''">5.0.0</EmptyProp>
                <OverriddenProp>2.0.0</OverriddenProp>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Demo.Pkg" Version="$(DemoVersion)" />
                <PackageVersion Include="EmptyDefault.Pkg" Version="$(EmptyProp)" />
                <PackageVersion Include="Overridden.Pkg" Version="$(OverriddenProp)" />
                <PackageVersion Include="Direct.Pkg" Version="3.1.4" />
                <PackageVersion Include="Broken.Pkg" Version="$(MissingProp)" />
              </ItemGroup>
            </Project>
            """;

        const string rootProps = """
            <Project>
              <PropertyGroup>
                <Hexalith1BuildPackageProps>$(MSBuildThisFileDirectory)references/Hexalith.Builds/Props/Directory.Packages.props</Hexalith1BuildPackageProps>
                <EmptyProp></EmptyProp>
              </PropertyGroup>
              <Import Project="$(Hexalith1BuildPackageProps)" />
              <PropertyGroup>
                <OverriddenProp>2.5.0</OverriddenProp>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Update="Direct.Pkg" Version="4.0.0" />
              </ItemGroup>
            </Project>
            """;

        ResolveCentralPackageVersionFromXml(rootProps, buildsProps, "Demo.Pkg").ShouldBe("1.0.0");
        ResolveCentralPackageVersionFromXml(rootProps, buildsProps, "EmptyDefault.Pkg").ShouldBe("5.0.0");
        ResolveCentralPackageVersionFromXml(rootProps, buildsProps, "Overridden.Pkg").ShouldBe("2.5.0");
        ResolveCentralPackageVersionFromXml(rootProps, buildsProps, "Direct.Pkg").ShouldBe("4.0.0");
        Should.Throw<ShouldAssertException>(() => ResolveCentralPackageVersionFromXml(rootProps, buildsProps, "Absent.Pkg"));
        Should.Throw<ShouldAssertException>(() => ResolveCentralPackageVersionFromXml(rootProps, buildsProps, "Broken.Pkg"));

        // Unsupported conditional PropertyGroup, Property, ItemGroup, or PackageVersion targeting a resolved package must fail closed.
        const string conditionalItemGroupProps = """
            <Project>
              <Import Project="$(Hexalith1BuildPackageProps)" />
              <ItemGroup Condition="'$(Configuration)' == 'Release'">
                <PackageVersion Update="Demo.Pkg" Version="9.9.9" />
              </ItemGroup>
            </Project>
            """;
        Should.Throw<ShouldAssertException>(() => ResolveCentralPackageVersionFromXml(conditionalItemGroupProps, buildsProps, "Demo.Pkg"));

        const string conditionalPackageVersionProps = """
            <Project>
              <Import Project="$(Hexalith1BuildPackageProps)" />
              <ItemGroup>
                <PackageVersion Update="Demo.Pkg" Version="9.9.9" Condition="'$(UsePreview)' == 'true'" />
              </ItemGroup>
            </Project>
            """;
        Should.Throw<ShouldAssertException>(() => ResolveCentralPackageVersionFromXml(conditionalPackageVersionProps, buildsProps, "Demo.Pkg"));

        const string conditionalPropertyGroupProps = """
            <Project>
              <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                <DemoVersion>9.9.9</DemoVersion>
              </PropertyGroup>
              <Import Project="$(Hexalith1BuildPackageProps)" />
            </Project>
            """;
        Should.Throw<ShouldAssertException>(() => ResolveCentralPackageVersionFromXml(conditionalPropertyGroupProps, buildsProps, "Demo.Pkg"));

        const string conditionalPropertyProps = """
            <Project>
              <PropertyGroup>
                <DemoVersion Condition="'$(UsePreview)' == 'true'">9.9.9</DemoVersion>
              </PropertyGroup>
              <Import Project="$(Hexalith1BuildPackageProps)" />
            </Project>
            """;
        Should.Throw<ShouldAssertException>(() => ResolveCentralPackageVersionFromXml(conditionalPropertyProps, buildsProps, "Demo.Pkg"));

        // Stale package versions must fail even when only one of multiple occurrences drifts.
        Should.Throw<ShouldAssertException>(() => AssertPackageVersionsInDoc(
            "MCP server (ModelContextProtocol 2.2.0)",
            "ModelContextProtocol",
            ModelContextProtocolVersionPattern(),
            "2.4.0",
            expectedMinimumOccurrences: 1,
            McpReferencePath,
            ["(ModelContextProtocol 2.4.0)"]));

        Should.Throw<ShouldAssertException>(() => AssertPackageVersionsInDoc(
            "Sourced from CLI (System.CommandLine 2.0.11). Quirk in System.CommandLine 3.0.0 token table.",
            "System.CommandLine",
            SystemCommandLineVersionPattern(),
            "3.0.0",
            expectedMinimumOccurrences: 2,
            CliReferencePath,
            ["(System.CommandLine 3.0.0)", "System.CommandLine 3.0.0 token table"]));

        Should.Throw<ShouldAssertException>(() => AssertPackageVersionsInDoc(
            "Sourced from CLI (System.CommandLine 3.0.0). Quirk in System.CommandLine 2.0.11 token table.",
            "System.CommandLine",
            SystemCommandLineVersionPattern(),
            "3.0.0",
            expectedMinimumOccurrences: 2,
            CliReferencePath,
            ["(System.CommandLine 3.0.0)", "System.CommandLine 3.0.0 token table"]));

        // E2E source parser handles comments, combined attributes, preprocessor directives, and nested interpolated quotes.
        const string commentedSource = """
            namespace Hexalith.Folders.UI.E2E.Tests.Smoke;
            public sealed class DemoTests
            {
                private string Helper(string s) => $"a {string.Concat("b")} [Fact]";
                private string VerbatimInterpolated() => $@"x {string.Concat("y")} [Fact]" + @$"z {string.Concat("w")} [Fact]";

                // [Fact]
                /* [Theory] [InlineData("ignored")] */
                [Trait("Category", "Smoke"), Fact]
                public void CombinedAttributeTest() { }

                #pragma warning disable CA1822
                [Fact(DisplayName = "Skip = inside display name is not a Skip parameter")]
                public void PreprocessorPrecededTest() { }
                #pragma warning restore CA1822

                #region Grouped
                [Trait("Category", "Smoke"), Theory, InlineData("one"), InlineData("two")]
                public void CombinedTheoryTest(string value) { }
                #endregion
            }
            """;
        CountTestsInSource(commentedSource, "DemoTests.cs").ShouldBe(("Smoke", 4));

        // Skipped E2E tests (case-insensitive Skip = named argument) must fail closed.
        const string skippedFactSource = """
            namespace Hexalith.Folders.UI.E2E.Tests.Smoke;
            public sealed class SkippedFactTests
            {
                [Fact(Skip = "WIP")]
                public void SkippedTest() { }
            }
            """;
        Should.Throw<ShouldAssertException>(() => CountTestsInSource(skippedFactSource, "SkippedFactTests.cs"));

        const string skippedTheorySource = """
            namespace Hexalith.Folders.UI.E2E.Tests.Smoke;
            public sealed class SkippedTheoryTests
            {
                [Trait("Category", "Smoke"), Theory(skip = "disabled")]
                [InlineData("a")]
                public void SkippedTheory(string value) { }
            }
            """;
        Should.Throw<ShouldAssertException>(() => CountTestsInSource(skippedTheorySource, "SkippedTheoryTests.cs"));

        const string skippedInlineDataSource = """
            namespace Hexalith.Folders.UI.E2E.Tests.Smoke;
            public sealed class SkippedInlineDataTests
            {
                [Theory]
                [InlineData("a", Skip = "disabled row")]
                public void SkippedRowTheory(string value) { }
            }
            """;
        Should.Throw<ShouldAssertException>(() => CountTestsInSource(skippedInlineDataSource, "SkippedInlineDataTests.cs"));

        const string unresolvedTheory = """
            namespace Hexalith.Folders.UI.E2E.Tests.Smoke;
            public sealed class BrokenTheoryTests
            {
                [Theory]
                [ClassData(typeof(ExternalData))]
                public void UnsupportedTheory(string x) { }
            }
            """;
        Should.Throw<ShouldAssertException>(() => CountTestsInSource(unresolvedTheory, "BrokenTheoryTests.cs"));

        // E2E doc lockstep guard rejects off-by-one non-accessibility drift, count mismatches, and disagreeing duplicate areas.
        Dictionary<string, int> counts = DeriveUiE2eTestCounts();
        int total = counts.Values.Sum();
        int nonAccessibility = total - counts["Accessibility"];
        int smoke = counts["Smoke"];
        string e2eDoc = ReadText(E2eCiGatesDocPath);
        string testsReadme = ReadText(TestsReadmePath);
        string uiE2eReadme = ReadText(UiE2eReadmePath);

        string driftedNonAccessibility = e2eDoc.Replace($"{nonAccessibility} non-accessibility", $"{nonAccessibility - 1} non-accessibility", StringComparison.Ordinal);
        Should.Throw<ShouldAssertException>(() => AssertE2eCountsInDocs(driftedNonAccessibility, testsReadme, uiE2eReadme, counts));

        string driftedTestsReadme = testsReadme.Replace($"It runs {total} tests", $"It runs {total - 1} tests", StringComparison.Ordinal);
        Should.Throw<ShouldAssertException>(() => AssertE2eCountsInDocs(e2eDoc, driftedTestsReadme, uiE2eReadme, counts));

        string driftedUiE2eReadme = uiE2eReadme.Replace($"**Smoke** ({smoke} tests)", $"**Smoke** ({smoke - 1} tests)", StringComparison.Ordinal);
        Should.Throw<ShouldAssertException>(() => AssertE2eCountsInDocs(e2eDoc, testsReadme, driftedUiE2eReadme, counts));

        // Duplicate area occurrence where the first is stale and the second matches must still fail (never silently overwritten).
        string duplicateDisagreeingDoc =
            $"**Smoke** (8 tests)\n**Accessibility** ({counts["Accessibility"]} tests)\n**Responsive** ({counts["Responsive"]} cases)\n**StateLabels** ({counts["StateLabels"]} tests)\n**Smoke** ({counts["Smoke"]} tests)\n";
        Should.Throw<ShouldAssertException>(() => AssertMarkdownAreaBreakdown(duplicateDisagreeingDoc, counts, "synthetic.md"));

        // Duplicate area occurrence where the first matches and the second is stale must also fail.
        string duplicateDisagreeingSecondDoc =
            $"**Smoke** ({counts["Smoke"]} tests)\n**Accessibility** ({counts["Accessibility"]} tests)\n**Responsive** ({counts["Responsive"]} cases)\n**StateLabels** ({counts["StateLabels"]} tests)\n**Smoke** (8 tests)\n";
        Should.Throw<ShouldAssertException>(() => AssertMarkdownAreaBreakdown(duplicateDisagreeingSecondDoc, counts, "synthetic.md"));
    }

    private static void AssertDocExists(string relativePath)
        => File.Exists(RepositoryPath(relativePath)).ShouldBeTrue(relativePath);

    private static void AssertSetEquals(IEnumerable<string> actual, IEnumerable<string> expected, string because)
        => actual.OrderBy(static value => value, StringComparer.Ordinal)
            .ShouldBe(expected.OrderBy(static value => value, StringComparer.Ordinal), because);

    private static IEnumerable<(string Method, YamlMappingNode Operation)> EnumerateSpineOperations()
    {
        YamlMappingNode root = LoadSingleYamlDocument(SpinePath).ShouldBeOfType<YamlMappingNode>();
        YamlMappingNode paths = Mapping(root, "paths");
        HashSet<string> methods = new(["get", "put", "post", "delete", "patch", "head", "options", "trace"], StringComparer.Ordinal);

        foreach (KeyValuePair<YamlNode, YamlNode> pathEntry in paths.Children)
        {
            if (pathEntry.Value is not YamlMappingNode pathItem)
            {
                continue;
            }

            foreach (KeyValuePair<YamlNode, YamlNode> methodEntry in pathItem.Children)
            {
                if (methodEntry.Key is not YamlScalarNode methodKey
                    || methodKey.Value is null
                    || !methods.Contains(methodKey.Value)
                    || methodEntry.Value is not YamlMappingNode operation)
                {
                    continue;
                }

                yield return (methodKey.Value, operation);
            }
        }
    }

    private static HashSet<string> ReadOperationParameterNames(YamlMappingNode operation)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        if (!operation.Children.TryGetValue(new YamlScalarNode("parameters"), out YamlNode? parameterNode)
            || parameterNode is not YamlSequenceNode parameters)
        {
            return names;
        }

        foreach (YamlMappingNode parameter in parameters.Children.OfType<YamlMappingNode>())
        {
            if (parameter.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? refNode)
                && refNode is YamlScalarNode refScalar
                && refScalar.Value is not null)
            {
                names.Add(refScalar.Value.Split('/').Last());
            }

            if (parameter.Children.TryGetValue(new YamlScalarNode("name"), out YamlNode? nameNode)
                && nameNode is YamlScalarNode nameScalar
                && nameScalar.Value is not null)
            {
                names.Add(nameScalar.Value);
            }
        }

        return names;
    }

    private static bool OperationHasRequiredIdempotency(YamlMappingNode operation)
        => operation.Children.TryGetValue(new YamlScalarNode("x-hexalith-idempotency-key"), out YamlNode? idempotencyNode)
            && idempotencyNode is YamlMappingNode idempotency
            && idempotency.Children.TryGetValue(new YamlScalarNode("required"), out YamlNode? requiredNode)
            && requiredNode is YamlScalarNode required
            && string.Equals(required.Value, "true", StringComparison.OrdinalIgnoreCase);

    private static string SectionFrom(string text, string heading)
    {
        int start = text.IndexOf(heading, StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0, $"Missing section heading '{heading}'.");
        int next = text.IndexOf("\n### ", start + heading.Length, StringComparison.Ordinal);
        if (next < 0)
        {
            next = text.Length;
        }

        return text[start..next];
    }

    private static void AssertIncreasing(string text, IReadOnlyList<string> tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = text.IndexOf(token, previous + 1, StringComparison.Ordinal);
            current.ShouldBeGreaterThan(previous, $"Token '{token}' must appear after the previous token.");
            previous = current;
        }
    }

    private static HashSet<string> ParseMcpSourceToolNames(string relativePath)
        => McpServerToolNamePattern().Matches(ReadText(relativePath))
            .Select(static match => match.Groups["name"].Value)
            .ToHashSet(StringComparer.Ordinal);

    private static Dictionary<string, string> ParseC6StateDispositions()
    {
        string matrix = ReadText("docs/exit-criteria/c6-transition-matrix-mapping.md");
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (Match row in C6StateCatalogRow().Matches(matrix))
        {
            result[row.Groups[1].Value] = row.Groups[2].Value.Trim();
        }

        return result;
    }

    private static string PreferredDispositionLabel(string disposition)
    {
        Match match = BacktickToken().Match(disposition);
        return match.Success ? match.Groups[1].Value : disposition;
    }

    private static HashSet<string> ParseC6EventVocabulary()
    {
        string matrix = ReadText("docs/exit-criteria/c6-transition-matrix-mapping.md");
        int line = matrix.IndexOf("event vocabulary copied for drift checking", StringComparison.Ordinal);
        line.ShouldBeGreaterThanOrEqualTo(0, "C6 matrix must declare its event vocabulary line.");
        int contentStart = matrix.IndexOf('`', line);
        contentStart.ShouldBeGreaterThanOrEqualTo(0, "C6 event vocabulary must list backtick-quoted events.");
        int contentEnd = matrix.IndexOf("\n\n", contentStart, StringComparison.Ordinal);
        if (contentEnd < 0)
        {
            contentEnd = matrix.Length;
        }

        return PascalEventToken().Matches(matrix[contentStart..contentEnd])
            .Select(static match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> ParseArchitectureC6Transitions()
    {
        string architecture = ReadText(ArchitecturePath);
        string section = SectionFrom(architecture, "### Workspace State Transition Matrix (C6 — Enumerated)");
        int tableStart = section.IndexOf("| From → To | Triggering Event | Side Effect |", StringComparison.Ordinal);
        tableStart.ShouldBeGreaterThanOrEqualTo(0, "Architecture C6 transition table must be present.");
        int tableEnd = section.IndexOf("**Implementation enforcement:**", tableStart, StringComparison.Ordinal);
        tableEnd.ShouldBeGreaterThan(tableStart, "Architecture C6 transition table must end before implementation enforcement.");

        HashSet<string> edges = new(StringComparer.Ordinal);
        foreach (Match row in ArchitectureTransitionRow().Matches(section[tableStart..tableEnd]))
        {
            string from = row.Groups["from"].Value == "(none)" ? "[*]" : row.Groups["from"].Value;
            string to = row.Groups["to"].Value;
            foreach (Match eventToken in BacktickToken().Matches(row.Groups["events"].Value))
            {
                string eventName = eventToken.Groups[1].Value;
                if (eventName.Length > 0 && char.IsUpper(eventName[0]))
                {
                    edges.Add($"{from}->{to}:{eventName}");
                }
            }
        }

        return edges;
    }

    private static int CountOccurrences(string text, string token)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }

        return count;
    }

    private static string NormalizeLineEndings(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string NormalizeWhitespace(string text)
        => WhitespaceRun().Replace(NormalizeLineEndings(text), " ").Trim();

    private static (HashSet<string> Operations, HashSet<string> Tags) ParseSpineInventory()
    {
        YamlMappingNode root = LoadSingleYamlDocument(SpinePath).ShouldBeOfType<YamlMappingNode>();
        YamlMappingNode paths = Mapping(root, "paths");
        HashSet<string> methods = new(["get", "put", "post", "delete", "patch", "head", "options", "trace"], StringComparer.Ordinal);

        HashSet<string> operations = new(StringComparer.Ordinal);
        HashSet<string> tags = new(StringComparer.Ordinal);

        foreach (KeyValuePair<YamlNode, YamlNode> pathEntry in paths.Children)
        {
            if (pathEntry.Value is not YamlMappingNode pathItem)
            {
                continue;
            }

            foreach (KeyValuePair<YamlNode, YamlNode> methodEntry in pathItem.Children)
            {
                if (methodEntry.Key is not YamlScalarNode methodKey || methodKey.Value is null || !methods.Contains(methodKey.Value))
                {
                    continue;
                }

                if (methodEntry.Value is not YamlMappingNode operation)
                {
                    continue;
                }

                if (operation.Children.TryGetValue(new YamlScalarNode("operationId"), out YamlNode? opId)
                    && opId is YamlScalarNode opIdScalar && opIdScalar.Value is not null)
                {
                    operations.Add(opIdScalar.Value);
                }

                if (operation.Children.TryGetValue(new YamlScalarNode("tags"), out YamlNode? tagNode)
                    && tagNode is YamlSequenceNode tagSequence)
                {
                    foreach (YamlScalarNode tag in tagSequence.Children.OfType<YamlScalarNode>())
                    {
                        if (tag.Value is not null)
                        {
                            tags.Add(tag.Value);
                        }
                    }
                }
            }
        }

        return (operations, tags);
    }

    private static HashSet<string> ParseOracleFailureKinds()
    {
        using StreamReader reader = File.OpenText(RepositoryPath(ParityPath));
        YamlStream stream = new();
        stream.Load(reader);
        YamlSequenceNode operations = stream.Documents[0].RootNode.ShouldBeOfType<YamlSequenceNode>();

        HashSet<string> kinds = new(StringComparer.Ordinal);
        foreach (YamlMappingNode operation in operations.Children.OfType<YamlMappingNode>())
        {
            if (!operation.Children.TryGetValue(new YamlScalarNode("outcome_mapping"), out YamlNode? mappingNode)
                || mappingNode is not YamlSequenceNode outcomeMapping)
            {
                continue;
            }

            foreach (YamlMappingNode row in outcomeMapping.Children.OfType<YamlMappingNode>())
            {
                if (row.Children.TryGetValue(new YamlScalarNode("mcp_failure_kind"), out YamlNode? kindNode)
                    && kindNode is YamlScalarNode kind && kind.Value is not null && kind.Value != "none")
                {
                    kinds.Add(kind.Value);
                }
            }
        }

        return kinds;
    }

    private static (HashSet<int> Codes, Dictionary<string, int> ByName) ParseFoldersExitCodes()
    {
        string source = ReadText(ExitCodesPath);
        HashSet<int> codes = [];
        Dictionary<string, int> byName = new(StringComparer.Ordinal);
        foreach (Match match in ExitCodeConstant().Matches(source))
        {
            int value = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            codes.Add(value);
            byName[match.Groups[1].Value] = value;
        }

        return (codes, byName);
    }

    private static HashSet<string> ParseDocFailureKinds(string doc)
    {
        int marker = doc.IndexOf("<!-- failure-kind-catalog -->", StringComparison.Ordinal);
        marker.ShouldBeGreaterThanOrEqualTo(0, "MCP reference must declare the failure-kind-catalog marker.");
        int fenceStart = doc.IndexOf("```text", marker, StringComparison.Ordinal);
        fenceStart.ShouldBeGreaterThanOrEqualTo(0, "Failure-kind catalog must be a fenced text block.");
        int contentStart = doc.IndexOf('\n', fenceStart) + 1;
        int fenceEnd = doc.IndexOf("```", contentStart, StringComparison.Ordinal);
        fenceEnd.ShouldBeGreaterThanOrEqualTo(0, "Failure-kind catalog fence must be closed.");

        return doc[contentStart..fenceEnd]
            .Split('\n')
            .Select(static line => line.Trim())
            .Where(static line => line.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string Kebab(string pascalCase)
        => KebabBoundary().Replace(pascalCase, "-$1").ToLowerInvariant();

    private static YamlMappingNode FindManifestExample(string exampleId)
    {
        YamlMappingNode manifest = LoadSingleYamlDocument(ManifestPath).ShouldBeOfType<YamlMappingNode>();
        YamlSequenceNode examples = Sequence(manifest, "examples");
        return examples.Children.OfType<YamlMappingNode>()
            .Single(example => Scalar(example, "example_id") == exampleId);
    }

    private static void AssertManifestEntryValid(YamlMappingNode entry)
    {
        MarkerPattern().IsMatch(Scalar(entry, "marker")).ShouldBeTrue(Scalar(entry, "marker"));
        (YamlCoreScalar.TryReadBoolean(entry, "synthetic_data_only", out bool syntheticOnly) && syntheticOnly)
            .ShouldBeTrue("Pattern examples must be synthetic-data-only.");
        string classification = Scalar(entry, "classification");
        (classification is "compilable-csharp" or "documentation-only").ShouldBeTrue(classification);
        File.Exists(RepositoryPath(Scalar(entry, "source_path"))).ShouldBeTrue(Scalar(entry, "source_path"));
    }

    private static void AssertDocMetadataOnly(string text)
    {
        HostAbsolutePathPattern().IsMatch(text).ShouldBeFalse($"Consumer doc must not contain a host-absolute path: {Excerpt(text)}");
        SecretMaterialPattern().IsMatch(text).ShouldBeFalse($"Consumer doc must not contain secret/credential material: {Excerpt(text)}");

        foreach (Match match in HttpUrlPattern().Matches(text))
        {
            string host = match.Groups[1].Value;
            int port = host.IndexOf(':');
            if (port >= 0)
            {
                host = host[..port];
            }

            bool allowed = host is "localhost" or "127.0.0.1"
                || AllowedPlaceholderHostSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.Ordinal));
            allowed.ShouldBeTrue($"Consumer doc must use .invalid/placeholder issuers, not real host '{host}'.");
        }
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
                AssertDocMetadataOnly(element.GetString().ShouldNotBeNull());
                break;
        }
    }

    private static YamlNode LoadSingleYamlDocument(string relativePath)
    {
        using StreamReader reader = File.OpenText(RepositoryPath(relativePath));
        YamlStream stream = new();
        stream.Load(reader);
        stream.Documents.Count.ShouldBe(1, relativePath);
        return stream.Documents[0].RootNode;
    }

    private static string Scalar(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue($"Missing YAML scalar key '{key}'.");
        return value.ShouldBeOfType<YamlScalarNode>().Value.ShouldNotBeNull();
    }

    private static YamlMappingNode Mapping(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue($"Missing YAML mapping key '{key}'.");
        return value.ShouldBeOfType<YamlMappingNode>();
    }

    private static YamlSequenceNode Sequence(YamlMappingNode node, string key)
    {
        node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue($"Missing YAML sequence key '{key}'.");
        return value.ShouldBeOfType<YamlSequenceNode>();
    }

    private static string ReadText(string relativePath)
        => File.ReadAllText(RepositoryPath(relativePath), Encoding.UTF8);

    private static string RepositoryPath(string relativePath)
        => Path.Combine(
            RepositoryTestPaths.FindRoot() ?? throw new DirectoryNotFoundException("Could not locate repository root."),
            relativePath);

    private static string RequiredString(JsonElement element, string propertyName)
    {
        element.TryGetProperty(propertyName, out JsonElement property).ShouldBeTrue($"Missing JSON property '{propertyName}'.");
        property.ValueKind.ShouldBe(JsonValueKind.String, $"JSON property '{propertyName}' must be a string.");
        return property.GetString().ShouldNotBeNull();
    }

    private static string Excerpt(string value) => value.Length <= 80 ? value : value[..80];

    private static string ResolveCentralPackageVersion(string packageId)
        => ResolveCentralPackageVersionFromXml(ReadText(RootPackagesPropsPath), ReadText(BuildsPackagesPropsPath), packageId);

    private static string ResolveCentralPackageVersionFromXml(string rootPropsXml, string buildsPropsXml, string packageId)
    {
        XElement root = XDocument.Parse(rootPropsXml).Root.ShouldNotBeNull("Root Directory.Packages.props must have a root element.");
        XElement builds = XDocument.Parse(buildsPropsXml).Root.ShouldNotBeNull("Builds Directory.Packages.props must have a root element.");

        (Dictionary<string, string> properties, HashSet<string> conditionallyDefinedProperties) = CollectCentralProperties(root, builds);
        Dictionary<string, string> rawVersions = CollectCentralPackageVersions(root, builds, packageId);

        rawVersions.TryGetValue(packageId, out string? rawVersion)
            .ShouldBeTrue($"Central package management must declare a version for '{packageId}'.");

        string resolved = ExpandMsBuildProperties(rawVersion!, properties, conditionallyDefinedProperties, packageId).Trim();
        resolved.ShouldNotBeNullOrWhiteSpace($"Resolved package version for '{packageId}' must not be empty.");
        MsBuildPropertyReferencePattern().IsMatch(resolved)
            .ShouldBeFalse($"Resolved package version '{resolved}' for '{packageId}' contains an unresolved MSBuild property reference.");
        return resolved;
    }

    private static (Dictionary<string, string> Properties, HashSet<string> ConditionallyDefinedProperties) CollectCentralProperties(
        XElement root,
        XElement builds)
    {
        Dictionary<string, string> properties = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> conditionallyDefinedProperties = new(StringComparer.OrdinalIgnoreCase);
        bool buildsImported = false;

        foreach (XElement child in root.Elements())
        {
            if (child.Name.LocalName == "PropertyGroup")
            {
                ApplyPropertyGroup(child, properties, conditionallyDefinedProperties);
            }
            else if (child.Name.LocalName == "Choose")
            {
                RecordConditionalProperties(child, conditionallyDefinedProperties);
            }
            else if (!buildsImported && IsBuildsPackagesImport(child))
            {
                buildsImported = true;
                foreach (XElement buildsChild in builds.Elements())
                {
                    if (buildsChild.Name.LocalName == "PropertyGroup")
                    {
                        ApplyPropertyGroup(buildsChild, properties, conditionallyDefinedProperties);
                    }
                    else if (buildsChild.Name.LocalName == "Choose")
                    {
                        RecordConditionalProperties(buildsChild, conditionallyDefinedProperties);
                    }
                }
            }
        }

        buildsImported.ShouldBeTrue("Root Directory.Packages.props must import the Hexalith.Builds Directory.Packages.props catalog.");
        return (properties, conditionallyDefinedProperties);
    }

    private static void RecordConditionalProperties(XElement container, HashSet<string> conditionallyDefinedProperties)
    {
        foreach (XElement propertyGroup in container.Descendants().Where(static element => element.Name.LocalName == "PropertyGroup"))
        {
            foreach (XElement property in propertyGroup.Elements())
            {
                conditionallyDefinedProperties.Add(property.Name.LocalName);
            }
        }
    }

    private static void ApplyPropertyGroup(
        XElement group,
        Dictionary<string, string> properties,
        HashSet<string> conditionallyDefinedProperties)
    {
        if (!string.IsNullOrWhiteSpace((string?)group.Attribute("Condition")))
        {
            foreach (XElement property in group.Elements())
            {
                conditionallyDefinedProperties.Add(property.Name.LocalName);
            }

            return;
        }

        foreach (XElement property in group.Elements())
        {
            string name = property.Name.LocalName;
            string value = property.Value.Trim();
            string? condition = (string?)property.Attribute("Condition");

            if (string.IsNullOrWhiteSpace(condition))
            {
                properties[name] = value;
                continue;
            }

            Match defaultCondition = DefaultMsBuildPropertyConditionPattern().Match(condition.Trim());
            if (defaultCondition.Success
                && string.Equals(defaultCondition.Groups["prop"].Value, name, StringComparison.OrdinalIgnoreCase))
            {
                if (!properties.TryGetValue(name, out string? existing) || string.IsNullOrEmpty(existing))
                {
                    properties[name] = value;
                }
            }
            else
            {
                conditionallyDefinedProperties.Add(name);
            }
        }
    }

    private static Dictionary<string, string> CollectCentralPackageVersions(
        XElement root,
        XElement builds,
        string trackedPackageId)
    {
        Dictionary<string, string> rawVersions = new(StringComparer.OrdinalIgnoreCase);
        bool buildsImported = false;

        foreach (XElement child in root.Elements())
        {
            if (!buildsImported && IsBuildsPackagesImport(child))
            {
                buildsImported = true;
                foreach (XElement buildsChild in builds.Elements())
                {
                    if (buildsChild.Name.LocalName == "ItemGroup")
                    {
                        ApplyPackageVersionGroup(buildsChild, rawVersions, trackedPackageId);
                    }
                    else if (buildsChild.Name.LocalName == "Choose")
                    {
                        AssertNoConditionalPackageVersionInContainer(buildsChild, trackedPackageId);
                    }
                }
            }
            else if (child.Name.LocalName == "ItemGroup")
            {
                ApplyPackageVersionGroup(child, rawVersions, trackedPackageId);
            }
            else if (child.Name.LocalName == "Choose")
            {
                AssertNoConditionalPackageVersionInContainer(child, trackedPackageId);
            }
        }

        buildsImported.ShouldBeTrue("Root Directory.Packages.props must import the Hexalith.Builds Directory.Packages.props catalog.");
        return rawVersions;
    }

    private static void AssertNoConditionalPackageVersionInContainer(XElement container, string trackedPackageId)
    {
        foreach (XElement item in container.Descendants().Where(static element => element.Name.LocalName == "PackageVersion"))
        {
            TargetsPackageId(item, trackedPackageId)
                .ShouldBeFalse($"Package '{trackedPackageId}' must not be declared inside a conditional <Choose> block.");
        }
    }

    private static void ApplyPackageVersionGroup(
        XElement group,
        Dictionary<string, string> rawVersions,
        string trackedPackageId)
    {
        string? groupCondition = (string?)group.Attribute("Condition");
        if (!string.IsNullOrWhiteSpace(groupCondition))
        {
            foreach (XElement item in group.Elements().Where(static element => element.Name.LocalName == "PackageVersion"))
            {
                TargetsPackageId(item, trackedPackageId)
                    .ShouldBeFalse($"Unsupported conditional <ItemGroup Condition=\"{groupCondition}\"> targets tracked package '{trackedPackageId}'.");
            }

            return;
        }

        foreach (XElement item in group.Elements().Where(static element => element.Name.LocalName == "PackageVersion"))
        {
            string? itemCondition = (string?)item.Attribute("Condition");
            if (!string.IsNullOrWhiteSpace(itemCondition))
            {
                TargetsPackageId(item, trackedPackageId)
                    .ShouldBeFalse($"Unsupported conditional <PackageVersion Condition=\"{itemCondition}\"> targets tracked package '{trackedPackageId}'.");
                continue;
            }

            string? version = (string?)item.Attribute("Version");
            if (string.IsNullOrWhiteSpace(version))
            {
                continue;
            }

            string? include = (string?)item.Attribute("Include");
            if (!string.IsNullOrWhiteSpace(include))
            {
                rawVersions[include.Trim()] = version.Trim();
            }

            string? update = (string?)item.Attribute("Update");
            if (!string.IsNullOrWhiteSpace(update))
            {
                rawVersions[update.Trim()] = version.Trim();
            }
        }
    }

    private static bool TargetsPackageId(XElement item, string packageId)
    {
        string? include = ((string?)item.Attribute("Include"))?.Trim();
        string? update = ((string?)item.Attribute("Update"))?.Trim();
        return string.Equals(include, packageId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(update, packageId, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBuildsPackagesImport(XElement element)
    {
        if (element.Name.LocalName != "Import")
        {
            return false;
        }

        string? project = (string?)element.Attribute("Project");
        return !string.IsNullOrWhiteSpace(project)
            && (project.Contains("Hexalith1BuildPackageProps", StringComparison.OrdinalIgnoreCase)
                || project.Contains("Directory.Packages.props", StringComparison.OrdinalIgnoreCase));
    }

    private static string ExpandMsBuildProperties(
        string rawValue,
        IReadOnlyDictionary<string, string> properties,
        IReadOnlySet<string> conditionallyDefinedProperties,
        string packageId)
    {
        string current = rawValue;
        for (int iteration = 0; iteration < 16; iteration++)
        {
            string next = MsBuildPropertyReferencePattern().Replace(current, match =>
            {
                string propName = match.Groups["prop"].Value;
                conditionallyDefinedProperties.Contains(propName)
                    .ShouldBeFalse($"Tracked package '{packageId}' references MSBuild property '$({propName})' which has an unsupported conditional declaration.");
                return properties.TryGetValue(propName, out string? replacement) ? replacement : match.Value;
            });

            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return current;
    }

    private static void AssertPackageVersionsInDoc(
        string doc,
        string packageName,
        Regex versionPattern,
        string expectedVersion,
        int expectedMinimumOccurrences,
        string docPath,
        IReadOnlyList<string> requiredSnippets)
    {
        MatchCollection matches = versionPattern.Matches(doc);
        matches.Count.ShouldBeGreaterThanOrEqualTo(
            expectedMinimumOccurrences,
            $"{docPath} must mention {packageName} version at least {expectedMinimumOccurrences} time(s).");

        foreach (Match match in matches)
        {
            match.Groups["version"].Value.ShouldBe(
                expectedVersion,
                $"{docPath} contains stale {packageName} version '{match.Value}'; expected '{expectedVersion}'.");
        }

        foreach (string snippet in requiredSnippets)
        {
            doc.ShouldContain(snippet, Case.Sensitive, $"{docPath} must contain '{snippet}'.");
        }
    }

    private static Dictionary<string, int> DeriveUiE2eTestCounts()
    {
        string rootDir = RepositoryPath(UiE2eTestsDirectoryPath);
        Directory.Exists(rootDir).ShouldBeTrue($"Missing UI E2E test directory '{UiE2eTestsDirectoryPath}'.");

        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (string filePath in Directory.EnumerateFiles(rootDir, "*.cs", SearchOption.AllDirectories)
            .OrderBy(static path => path, StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(rootDir, filePath).Replace('\\', '/');
            string[] segments = relative.Split('/');
            if (segments.Any(static segment => segment is "bin" or "obj"))
            {
                continue;
            }

            (string? area, int count) = CountTestsInSource(File.ReadAllText(filePath, Encoding.UTF8), relative);
            if (count == 0)
            {
                continue;
            }

            string key = area.ShouldNotBeNull($"UI E2E test file '{relative}' must declare a Hexalith.Folders.UI.E2E.Tests.<Area> namespace.");
            counts[key] = counts.TryGetValue(key, out int existing) ? existing + count : count;
        }

        counts.Count.ShouldBeGreaterThan(0, "UI E2E test discovery must find at least one test namespace.");
        return counts;
    }

    private static (string? Area, int Count) CountTestsInSource(string source, string sourceName)
    {
        string stripped = StripCSharpComments(source);
        List<List<string>> attributeGroups = ExtractDeclarationAttributeGroups(stripped);

        int testCount = 0;
        foreach (List<string> group in attributeGroups)
        {
            testCount += CountAttributeGroupTests(group, stripped, sourceName);
        }

        if (testCount == 0)
        {
            return (null, 0);
        }

        Match nsMatch = UiE2eNamespacePattern().Match(stripped);
        nsMatch.Success.ShouldBeTrue($"UI E2E test file '{sourceName}' must declare namespace Hexalith.Folders.UI.E2E.Tests.<Area>.");
        return (nsMatch.Groups["area"].Value, testCount);
    }

    private static int CountAttributeGroupTests(IReadOnlyList<string> group, string strippedSource, string sourceName)
    {
        List<string> factAttributes = group.Where(static attr => FactAttributePattern().IsMatch(attr)).ToList();
        List<string> theoryAttributes = group.Where(static attr => TheoryAttributePattern().IsMatch(attr)).ToList();

        if (factAttributes.Count == 0 && theoryAttributes.Count == 0)
        {
            return 0;
        }

        foreach (string factAttr in factAttributes)
        {
            HasSkipNamedArgument(factAttr)
                .ShouldBeFalse($"Skipped [Fact] attribute '{factAttr}' is forbidden in UI E2E source '{sourceName}'.");
        }

        foreach (string theoryAttr in theoryAttributes)
        {
            HasSkipNamedArgument(theoryAttr)
                .ShouldBeFalse($"Skipped [Theory] attribute '{theoryAttr}' is forbidden in UI E2E source '{sourceName}'.");
        }

        if (factAttributes.Count > 0)
        {
            return 1;
        }

        int theoryCases = 0;
        foreach (string attr in group)
        {
            ClassDataAttributePattern().IsMatch(attr)
                .ShouldBeFalse($"Unsupported [ClassData] theory source in '{sourceName}'.");

            if (InlineDataAttributePattern().IsMatch(attr))
            {
                HasSkipNamedArgument(attr)
                    .ShouldBeFalse($"Skipped [InlineData] attribute '{attr}' is forbidden in UI E2E source '{sourceName}'.");
                theoryCases++;
                continue;
            }

            Match memberData = MemberDataAttributePattern().Match(attr);
            if (memberData.Success)
            {
                HasSkipNamedArgument(attr)
                    .ShouldBeFalse($"Skipped [MemberData] attribute '{attr}' is forbidden in UI E2E source '{sourceName}'.");
                attr.Contains("MemberType", StringComparison.Ordinal)
                    .ShouldBeFalse($"External MemberType on [MemberData] in '{sourceName}' is not supported by the source counter.");
                string memberName = memberData.Groups["name"].Value;
                theoryCases += CountTheoryMemberDataRows(strippedSource, memberName, sourceName);
            }
        }

        theoryCases.ShouldBeGreaterThan(0, $"[Theory] in '{sourceName}' must resolve at least one data row.");
        return theoryCases;
    }

    private static bool HasSkipNamedArgument(string attributeText)
    {
        int openParen = attributeText.IndexOf('(');
        if (openParen < 0)
        {
            return false;
        }

        int closeParen = FindMatchingDelimiter(attributeText, openParen, '(', ')');
        string args = attributeText[(openParen + 1)..closeParen];
        for (int i = 0; i < args.Length; i++)
        {
            if (TrySkipStringOrCharLiteral(args, i, out int nextIndex))
            {
                i = nextIndex - 1;
                continue;
            }

            if (StartsWithIdentifierIgnoreCase(args, i, "Skip"))
            {
                int cursor = i + 4;
                while (cursor < args.Length && char.IsWhiteSpace(args[cursor]))
                {
                    cursor++;
                }

                if (cursor < args.Length && args[cursor] == '=' && (cursor + 1 >= args.Length || args[cursor + 1] != '='))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool StartsWithIdentifierIgnoreCase(string text, int index, string word)
    {
        if (index + word.Length > text.Length
            || !text.AsSpan(index, word.Length).Equals(word.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool leftBoundary = index == 0 || !IsIdentifierChar(text[index - 1]);
        bool rightBoundary = index + word.Length == text.Length || !IsIdentifierChar(text[index + word.Length]);
        return leftBoundary && rightBoundary;
    }

    private static int CountTheoryMemberDataRows(string strippedSource, string memberName, string sourceName)
    {
        Match? declaration = TheoryDataDeclarationPattern().Matches(strippedSource)
            .Cast<Match>()
            .FirstOrDefault(match => string.Equals(match.Groups["name"].Value, memberName, StringComparison.Ordinal));

        declaration.ShouldNotBeNull($"Could not locate static TheoryData member '{memberName}' in '{sourceName}'.");

        int bodyIndex = declaration.Index + declaration.Length;
        while (bodyIndex < strippedSource.Length && char.IsWhiteSpace(strippedSource[bodyIndex]))
        {
            bodyIndex++;
        }

        int rows = declaration.Groups["arrow"].Success
            ? CountExpressionBodiedTheoryData(strippedSource, bodyIndex, memberName, sourceName)
            : CountBlockBodiedTheoryData(strippedSource, bodyIndex, memberName, sourceName);

        rows.ShouldBeGreaterThan(0, $"TheoryData member '{memberName}' in '{sourceName}' must produce at least one row.");
        return rows;
    }

    private static int CountExpressionBodiedTheoryData(string source, int startIndex, string memberName, string sourceName)
    {
        startIndex.ShouldBeLessThan(source.Length, $"Incomplete TheoryData expression '{memberName}' in '{sourceName}'.");

        if (source[startIndex] == '[')
        {
            int closeBracket = FindMatchingDelimiter(source, startIndex, '[', ']');
            return CountTopLevelCommaSeparatedItems(source[(startIndex + 1)..closeBracket]);
        }

        int openBrace = source.IndexOf('{', startIndex);
        openBrace.ShouldBeGreaterThanOrEqualTo(0, $"Unsupported expression-bodied TheoryData '{memberName}' in '{sourceName}'.");
        int closeBrace = FindMatchingDelimiter(source, openBrace, '{', '}');
        return CountTopLevelCommaSeparatedItems(source[(openBrace + 1)..closeBrace]);
    }

    private static int CountBlockBodiedTheoryData(string source, int openBraceIndex, string memberName, string sourceName)
    {
        (openBraceIndex < source.Length && source[openBraceIndex] == '{')
            .ShouldBeTrue($"Expected block body for TheoryData '{memberName}' in '{sourceName}'.");

        int closeBrace = FindMatchingDelimiter(source, openBraceIndex, '{', '}');
        string body = source[(openBraceIndex + 1)..closeBrace];

        Dictionary<string, int> localCounts = ParseLocalCollectionCounts(body);
        Match dataLocal = TheoryDataLocalPattern().Match(body);
        dataLocal.Success.ShouldBeTrue($"Expected a local TheoryData variable in '{memberName}' ({sourceName}).");
        string dataVarName = dataLocal.Groups["name"].Value;

        return SumAddCallsWithForeachMultipliers(body, dataVarName, localCounts, memberName, sourceName);
    }

    private static Dictionary<string, int> ParseLocalCollectionCounts(string body)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (Match match in LocalCollectionAssignmentPattern().Matches(body))
        {
            int openIndex = match.Index + match.Length - 1;
            char openChar = body[openIndex];
            char closeChar = openChar == '[' ? ']' : '}';
            int closeIndex = FindMatchingDelimiter(body, openIndex, openChar, closeChar);
            counts[match.Groups["name"].Value] = CountTopLevelCommaSeparatedItems(body[(openIndex + 1)..closeIndex]);
        }

        return counts;
    }

    private static int SumAddCallsWithForeachMultipliers(
        string body,
        string dataVarName,
        IReadOnlyDictionary<string, int> localCounts,
        string memberName,
        string sourceName)
    {
        Stack<int> scopeMultipliers = new();
        int? pendingLoopMultiplier = null;
        int totalRows = 0;

        for (int i = 0; i < body.Length; i++)
        {
            if (TrySkipStringOrCharLiteral(body, i, out int nextIndex))
            {
                i = nextIndex - 1;
                continue;
            }

            if (body[i] == '{')
            {
                scopeMultipliers.Push(pendingLoopMultiplier ?? 1);
                pendingLoopMultiplier = null;
                continue;
            }

            if (body[i] == '}')
            {
                if (scopeMultipliers.Count > 0)
                {
                    scopeMultipliers.Pop();
                }

                continue;
            }

            if (StartsWithIdentifier(body, i, "foreach"))
            {
                int openParen = body.IndexOf('(', i + "foreach".Length);
                openParen.ShouldBeGreaterThanOrEqualTo(0, $"Malformed foreach in '{memberName}' ({sourceName}).");
                int closeParen = FindMatchingDelimiter(body, openParen, '(', ')');
                string header = body[(openParen + 1)..closeParen];
                Match collectionMatch = ForeachInCollectionPattern().Match(header);
                collectionMatch.Success.ShouldBeTrue($"Unsupported foreach header '{header}' in '{memberName}' ({sourceName}).");

                string collectionName = collectionMatch.Groups["collection"].Value;
                localCounts.TryGetValue(collectionName, out int collectionCount)
                    .ShouldBeTrue($"Could not resolve foreach collection '{collectionName}' in '{memberName}' ({sourceName}).");
                collectionCount.ShouldBeGreaterThan(0, $"Collection '{collectionName}' in '{memberName}' ({sourceName}) must be non-empty.");

                pendingLoopMultiplier = collectionCount;
                i = closeParen;
                continue;
            }

            if (StartsWithIdentifier(body, i, dataVarName))
            {
                Match addMatch = DotAddCallPattern().Match(body, i + dataVarName.Length);
                if (addMatch.Success && addMatch.Index == i + dataVarName.Length)
                {
                    int multiplier = pendingLoopMultiplier ?? 1;
                    foreach (int scopeMultiplier in scopeMultipliers)
                    {
                        multiplier *= scopeMultiplier;
                    }

                    totalRows += multiplier;
                    pendingLoopMultiplier = null;
                    i = addMatch.Index + addMatch.Length - 1;
                }
            }
        }

        return totalRows;
    }

    private static List<List<string>> ExtractDeclarationAttributeGroups(string strippedSource)
    {
        List<List<string>> groups = [];
        char lastNonWhitespace = '\0';

        for (int i = 0; i < strippedSource.Length; i++)
        {
            if (TrySkipStringOrCharLiteral(strippedSource, i, out int nextIndex))
            {
                lastNonWhitespace = '"';
                i = nextIndex - 1;
                continue;
            }

            char ch = strippedSource[i];
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            if (ch == '[' && lastNonWhitespace is '\0' or '{' or '}' or ';')
            {
                List<string> group = [];
                int cursor = i;
                while (cursor < strippedSource.Length && strippedSource[cursor] == '[')
                {
                    int close = FindMatchingDelimiter(strippedSource, cursor, '[', ']');
                    AddSplitAttributes(strippedSource[(cursor + 1)..close], group);
                    cursor = close + 1;
                    while (cursor < strippedSource.Length && char.IsWhiteSpace(strippedSource[cursor]))
                    {
                        cursor++;
                    }
                }

                groups.Add(group);
                lastNonWhitespace = ']';
                i = cursor - 1;
                continue;
            }

            lastNonWhitespace = ch;
        }

        return groups;
    }

    private static void AddSplitAttributes(string innerAttributeList, List<string> targetGroup)
    {
        string trimmed = AttributeTargetPrefixPattern().Replace(innerAttributeList.Trim(), string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        int depth = 0;
        int segmentStart = 0;
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (TrySkipStringOrCharLiteral(trimmed, i, out int nextIndex))
            {
                i = nextIndex - 1;
                continue;
            }

            char ch = trimmed[i];
            if (ch is '(' or '[' or '{')
            {
                depth++;
            }
            else if (ch is ')' or ']' or '}')
            {
                depth--;
            }
            else if (ch == ',' && depth == 0)
            {
                string segment = trimmed[segmentStart..i].Trim();
                if (segment.Length > 0)
                {
                    targetGroup.Add($"[{segment}]");
                }

                segmentStart = i + 1;
            }
        }

        string tail = trimmed[segmentStart..].Trim();
        if (tail.Length > 0)
        {
            targetGroup.Add($"[{tail}]");
        }
    }

    private static string StripCSharpComments(string source)
    {
        StringBuilder builder = new(source.Length);
        bool atLineStart = true;

        for (int i = 0; i < source.Length; i++)
        {
            if (TrySkipStringOrCharLiteral(source, i, out int nextIndex))
            {
                builder.Append(source, i, nextIndex - i);
                i = nextIndex - 1;
                atLineStart = false;
                continue;
            }

            if (atLineStart && source[i] == '#')
            {
                while (i < source.Length && source[i] != '\n')
                {
                    i++;
                }

                if (i < source.Length)
                {
                    builder.Append('\n');
                }

                atLineStart = true;
                continue;
            }

            if (source[i] == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i += 2;
                while (i < source.Length && source[i] != '\n')
                {
                    i++;
                }

                if (i < source.Length)
                {
                    builder.Append('\n');
                }

                atLineStart = true;
                continue;
            }

            if (source[i] == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                {
                    if (source[i] == '\n')
                    {
                        builder.Append('\n');
                    }

                    i++;
                }

                i++;
                builder.Append(' ');
                continue;
            }

            char ch = source[i];
            builder.Append(ch);
            if (ch == '\n')
            {
                atLineStart = true;
            }
            else if (ch is not (' ' or '\t' or '\r'))
            {
                atLineStart = false;
            }
        }

        return builder.ToString();
    }

    private static bool TrySkipStringOrCharLiteral(string text, int index, out int nextIndex)
    {
        if (text[index] == '$')
        {
            int dollarCount = 0;
            while (index + dollarCount < text.Length && text[index + dollarCount] == '$')
            {
                dollarCount++;
            }

            int afterDollars = index + dollarCount;
            if (afterDollars < text.Length && text[afterDollars] == '"')
            {
                int quoteCount = 0;
                while (afterDollars + quoteCount < text.Length && text[afterDollars + quoteCount] == '"')
                {
                    quoteCount++;
                }

                if (quoteCount >= 3)
                {
                    nextIndex = SkipRawInterpolatedString(text, afterDollars + quoteCount, quoteCount, dollarCount);
                    return true;
                }

                if (dollarCount == 1)
                {
                    nextIndex = SkipInterpolatedString(text, afterDollars + 1, verbatim: false);
                    return true;
                }
            }

            if (dollarCount == 1 && afterDollars + 1 < text.Length && text[afterDollars] == '@' && text[afterDollars + 1] == '"')
            {
                nextIndex = SkipInterpolatedString(text, afterDollars + 2, verbatim: true);
                return true;
            }
        }

        if (text[index] == '@' && index + 2 < text.Length && text[index + 1] == '$' && text[index + 2] == '"')
        {
            nextIndex = SkipInterpolatedString(text, index + 3, verbatim: true);
            return true;
        }

        if (text[index] == '"')
        {
            nextIndex = SkipQuotedOrRawString(text, index);
            return true;
        }

        if (text[index] == '@' && index + 1 < text.Length && text[index + 1] == '"')
        {
            nextIndex = SkipVerbatimString(text, index + 2);
            return true;
        }

        if (text[index] == '\'')
        {
            int i = index + 1;
            while (i < text.Length)
            {
                if (text[i] == '\\')
                {
                    i += 2;
                    continue;
                }

                if (text[i] == '\'')
                {
                    nextIndex = i + 1;
                    return true;
                }

                i++;
            }

            nextIndex = text.Length;
            return true;
        }

        nextIndex = index;
        return false;
    }

    private static int SkipInterpolatedString(string text, int contentStart, bool verbatim)
    {
        int i = contentStart;
        while (i < text.Length)
        {
            char ch = text[i];
            if (!verbatim && ch == '\\')
            {
                i += 2;
                continue;
            }

            if (ch == '"')
            {
                if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            if (ch == '{')
            {
                if (i + 1 < text.Length && text[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }

                i = SkipInterpolationHole(text, i + 1, closingBraceRun: 1);
                continue;
            }

            if (ch == '}' && i + 1 < text.Length && text[i + 1] == '}')
            {
                i += 2;
                continue;
            }

            i++;
        }

        return text.Length;
    }

    private static int SkipRawInterpolatedString(string text, int contentStart, int quoteCount, int dollarCount)
    {
        int i = contentStart;
        while (i < text.Length)
        {
            if (text[i] == '"')
            {
                int run = 0;
                while (i + run < text.Length && text[i + run] == '"')
                {
                    run++;
                }

                if (run >= quoteCount)
                {
                    return i + quoteCount;
                }

                i += run;
                continue;
            }

            if (text[i] == '{')
            {
                int braceRun = 0;
                while (i + braceRun < text.Length && text[i + braceRun] == '{')
                {
                    braceRun++;
                }

                if (braceRun >= dollarCount)
                {
                    i = SkipInterpolationHole(text, i + braceRun, closingBraceRun: dollarCount);
                    continue;
                }

                i += braceRun;
                continue;
            }

            i++;
        }

        return text.Length;
    }

    private static int SkipInterpolationHole(string text, int startIndex, int closingBraceRun)
    {
        int nestedBraceDepth = 0;
        for (int i = startIndex; i < text.Length; i++)
        {
            if (TrySkipStringOrCharLiteral(text, i, out int nextIndex))
            {
                i = nextIndex - 1;
                continue;
            }

            if (text[i] == '{')
            {
                nestedBraceDepth++;
            }
            else if (text[i] == '}')
            {
                if (nestedBraceDepth == 0)
                {
                    int run = 0;
                    while (i + run < text.Length && text[i + run] == '}')
                    {
                        run++;
                    }

                    if (run >= closingBraceRun)
                    {
                        return i + closingBraceRun;
                    }

                    i += run - 1;
                }
                else
                {
                    nestedBraceDepth--;
                }
            }
        }

        return text.Length;
    }

    private static int SkipQuotedOrRawString(string text, int quoteStart)
    {
        int quoteCount = 0;
        while (quoteStart + quoteCount < text.Length && text[quoteStart + quoteCount] == '"')
        {
            quoteCount++;
        }

        if (quoteCount >= 3)
        {
            int i = quoteStart + quoteCount;
            while (i < text.Length)
            {
                if (text[i] == '"')
                {
                    int run = 0;
                    while (i + run < text.Length && text[i + run] == '"')
                    {
                        run++;
                    }

                    if (run >= quoteCount)
                    {
                        return i + quoteCount;
                    }

                    i += run;
                    continue;
                }

                i++;
            }

            return text.Length;
        }

        int cursor = quoteStart + 1;
        while (cursor < text.Length)
        {
            if (text[cursor] == '\\')
            {
                cursor += 2;
                continue;
            }

            if (text[cursor] == '"')
            {
                return cursor + 1;
            }

            cursor++;
        }

        return text.Length;
    }

    private static int SkipVerbatimString(string text, int contentStart)
    {
        int i = contentStart;
        while (i < text.Length)
        {
            if (text[i] == '"')
            {
                if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return text.Length;
    }

    private static int FindMatchingDelimiter(string text, int openIndex, char openChar, char closeChar)
    {
        int depth = 0;
        for (int i = openIndex; i < text.Length; i++)
        {
            if (TrySkipStringOrCharLiteral(text, i, out int nextIndex))
            {
                i = nextIndex - 1;
                continue;
            }

            if (text[i] == openChar)
            {
                depth++;
            }
            else if (text[i] == closeChar)
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        throw new ShouldAssertException($"Unbalanced '{openChar}' delimiter starting at index {openIndex}.");
    }

    private static int CountTopLevelCommaSeparatedItems(string inner)
    {
        int depth = 0;
        int items = 0;
        bool hasContent = false;

        for (int i = 0; i < inner.Length; i++)
        {
            if (TrySkipStringOrCharLiteral(inner, i, out int nextIndex))
            {
                hasContent = true;
                i = nextIndex - 1;
                continue;
            }

            char ch = inner[i];
            if (ch is '(' or '[' or '{')
            {
                depth++;
                hasContent = true;
            }
            else if (ch is ')' or ']' or '}')
            {
                depth--;
            }
            else if (ch == ',' && depth == 0)
            {
                if (hasContent)
                {
                    items++;
                    hasContent = false;
                }
            }
            else if (!char.IsWhiteSpace(ch))
            {
                hasContent = true;
            }
        }

        if (hasContent)
        {
            items++;
        }

        return items;
    }

    private static bool StartsWithIdentifier(string text, int index, string word)
    {
        if (index + word.Length > text.Length
            || !text.AsSpan(index, word.Length).Equals(word.AsSpan(), StringComparison.Ordinal))
        {
            return false;
        }

        bool leftBoundary = index == 0 || !IsIdentifierChar(text[index - 1]);
        bool rightBoundary = index + word.Length == text.Length || !IsIdentifierChar(text[index + word.Length]);
        return leftBoundary && rightBoundary;
    }

    private static bool IsIdentifierChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    private static void AssertE2eCountsInDocs(
        string e2eCiGatesDoc,
        string testsReadmeDoc,
        string uiE2eReadmeDoc,
        IReadOnlyDictionary<string, int> counts)
    {
        int total = counts.Values.Sum();
        int accessibility = counts["Accessibility"];
        int responsive = counts["Responsive"];
        int smoke = counts["Smoke"];
        int stateLabels = counts["StateLabels"];
        int nonAccessibility = total - accessibility;

        AssertE2eCiGatesDocCounts(e2eCiGatesDoc, counts, total, accessibility, nonAccessibility);
        AssertTestsReadmeE2eCounts(testsReadmeDoc, total, accessibility, responsive, smoke, stateLabels);
        AssertUiE2eReadmeCounts(uiE2eReadmeDoc, counts, total, accessibility, responsive, smoke, stateLabels);
    }

    private static void AssertE2eCiGatesDocCounts(
        string doc,
        IReadOnlyDictionary<string, int> counts,
        int total,
        int accessibility,
        int nonAccessibility)
    {
        AssertAllCapturedIntsEqual(doc, NonAccessibilityCountPattern(), nonAccessibility, expectedMinimumOccurrences: 1, E2eCiGatesDocPath, "non-accessibility E2E test count");
        AssertAllCapturedIntsEqual(doc, AccessibilitySubsetBacktickCountPattern(), accessibility, expectedMinimumOccurrences: 1, E2eCiGatesDocPath, "Accessibility subset count");
        AssertAllCapturedIntsEqual(doc, AllTestsCountPattern(), total, expectedMinimumOccurrences: 1, E2eCiGatesDocPath, "total E2E test count");
        AssertMarkdownAreaBreakdown(doc, counts, E2eCiGatesDocPath);
    }

    private static void AssertTestsReadmeE2eCounts(
        string doc,
        int total,
        int accessibility,
        int responsive,
        int smoke,
        int stateLabels)
    {
        doc.ShouldContain($"live {total}-test Playwright lane", Case.Sensitive, TestsReadmePath);
        doc.ShouldContain($"live, blocking {total}-test read-only", Case.Sensitive, TestsReadmePath);
        doc.ShouldContain(
            $"It runs {total} tests (Accessibility {accessibility}, Responsive {responsive}, Smoke {smoke}, StateLabels {stateLabels})",
            Case.Sensitive,
            TestsReadmePath);
        AssertAllCapturedIntsEqual(doc, AccessibilitySubsetPlainCountPattern(), accessibility, expectedMinimumOccurrences: 1, TestsReadmePath, "Accessibility subset count");
    }

    private static void AssertUiE2eReadmeCounts(
        string doc,
        IReadOnlyDictionary<string, int> counts,
        int total,
        int accessibility,
        int responsive,
        int smoke,
        int stateLabels)
    {
        doc.ShouldContain($"live {total}-test blocking lane", Case.Sensitive, UiE2eReadmePath);
        doc.ShouldContain(
            $"{total} Playwright tests across Accessibility ({accessibility}), Responsive ({responsive}), Smoke ({smoke}), and StateLabels ({stateLabels}).",
            Case.Sensitive,
            UiE2eReadmePath);
        AssertAllCapturedIntsEqual(doc, AllTestsCountPattern(), total, expectedMinimumOccurrences: 2, UiE2eReadmePath, "total E2E test count");
        AssertAllCapturedIntsEqual(doc, AccessibilitySubsetPlainCountPattern(), accessibility, expectedMinimumOccurrences: 2, UiE2eReadmePath, "Accessibility subset count");
        AssertMarkdownAreaBreakdown(doc, counts, UiE2eReadmePath);

        doc.ShouldContain($"Accessibility/                       # {accessibility}-test", Case.Sensitive, UiE2eReadmePath);
        doc.ShouldContain($"Responsive/                          # {responsive} viewport / layout cases", Case.Sensitive, UiE2eReadmePath);
        doc.ShouldContain($"StateLabels/                         # {stateLabels} disposition-label gallery tests", Case.Sensitive, UiE2eReadmePath);

        Match smokeTreeMatch = SmokeTreeCommentPattern().Match(doc);
        smokeTreeMatch.Success.ShouldBeTrue($"{UiE2eReadmePath} project layout must document the Smoke/ breakdown.");
        int smokeBreakdownSum = int.Parse(smokeTreeMatch.Groups["route"].Value, CultureInfo.InvariantCulture)
            + int.Parse(smokeTreeMatch.Groups["assets"].Value, CultureInfo.InvariantCulture)
            + int.Parse(smokeTreeMatch.Groups["circuit"].Value, CultureInfo.InvariantCulture);
        smokeBreakdownSum.ShouldBe(smoke, $"{UiE2eReadmePath} Smoke/ layout breakdown must sum to {smoke}.");
    }

    private static void AssertMarkdownAreaBreakdown(string doc, IReadOnlyDictionary<string, int> expectedCounts, string docPath)
    {
        Dictionary<string, int> documented = new(StringComparer.Ordinal);
        foreach (Match match in MarkdownAreaCountPattern().Matches(doc))
        {
            string area = match.Groups["area"].Value;
            int count = int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
            if (expectedCounts.TryGetValue(area, out int expectedAreaCount))
            {
                count.ShouldBe(expectedAreaCount, $"{docPath} count for UI E2E area '{area}' drifted in '{match.Value}'.");
            }

            if (documented.TryGetValue(area, out int previousCount))
            {
                count.ShouldBe(previousCount, $"{docPath} contains disagreeing duplicate counts for UI E2E area '{area}' ({previousCount} vs {count}).");
            }
            else
            {
                documented[area] = count;
            }
        }

        AssertSetEquals(documented.Keys, expectedCounts.Keys, $"{docPath} must document every UI E2E namespace.");
        foreach ((string area, int expectedCount) in expectedCounts)
        {
            documented[area].ShouldBe(expectedCount, $"{docPath} count for UI E2E area '{area}' drifted.");
        }
    }

    private static void AssertAllCapturedIntsEqual(
        string doc,
        Regex pattern,
        int expectedValue,
        int expectedMinimumOccurrences,
        string docPath,
        string label)
    {
        MatchCollection matches = pattern.Matches(doc);
        matches.Count.ShouldBeGreaterThanOrEqualTo(
            expectedMinimumOccurrences,
            $"{docPath} must mention {label} at least {expectedMinimumOccurrences} time(s).");

        foreach (Match match in matches)
        {
            int actual = int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
            actual.ShouldBe(expectedValue, $"{docPath} {label} drifted in '{match.Value}'; expected {expectedValue}.");
        }
    }

    [GeneratedRegex(@"\|\s*`([A-Za-z]+)`\s*\|\s*(?:GET|POST|PUT|PATCH|DELETE)\s*\|\s*`(?:/api/v2[^`]*)`\s*\|")]
    private static partial Regex DocOperationRow();

    [GeneratedRegex(@"### Tag: `([a-z][a-z-]*)`")]
    private static partial Regex DocTagHeading();

    [GeneratedRegex(@"\|\s*`(\d+)`\s*\|\s*`([A-Za-z]+)`\s*\|")]
    private static partial Regex DocExitCodeRow();

    [GeneratedRegex(@"\|\s*`([a-z][a-z0-9-]+)`\s*\|\s*`([A-Z][A-Za-z]+)`\s*\|")]
    private static partial Regex McpToolRow();

    [GeneratedRegex(@"folders://([a-z][a-z-]+)/")]
    private static partial Regex McpResourceUri();

    [GeneratedRegex(@"### `folders ([a-z-]+)`")]
    private static partial Regex CliGroupHeading();

    [GeneratedRegex(@"\|\s*`[a-z]+(?: [a-z-]+)+`\s*\|\s*`(?<op>[A-Z][A-Za-z]+)`\s*\|")]
    private static partial Regex CliCommandRow();

    [GeneratedRegex(@"^### [A-Za-z]+ tools \(`(?<file>[A-Za-z]+Tools\.cs)`\)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex McpToolGroupHeading();

    [GeneratedRegex(@"\[McpServerTool\([^\]]*Name\s*=\s*""(?<name>[a-z][a-z0-9-]+)""[^\]]*\)\]", RegexOptions.CultureInvariant)]
    private static partial Regex McpServerToolNamePattern();

    [GeneratedRegex(@"\|\s*`([a-z_]+)`\s*\|\s*([^|]+?)\s*\|\s*Architecture C6 state catalog", RegexOptions.CultureInvariant)]
    private static partial Regex C6StateCatalogRow();

    [GeneratedRegex(@"`([^`]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex BacktickToken();

    [GeneratedRegex(@"-->\s*(?:[a-z_]+|\[\*\])\s*:\s*([A-Z][A-Za-z]+)", RegexOptions.CultureInvariant)]
    private static partial Regex StateTransitionEvent();

    [GeneratedRegex(@"^\s*(?<from>\[\*\]|[a-z_]+)\s+-->\s+(?<to>\[\*\]|[a-z_]+)\s*:\s*(?<event>[A-Z][A-Za-z]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex DiagramTransitionEdge();

    [GeneratedRegex(@"\|\s*`(?<from>[^`]+)`\s*→\s*`(?<to>[^`]+)`\s*\|\s*(?<events>[^|]+)\|", RegexOptions.CultureInvariant)]
    private static partial Regex ArchitectureTransitionRow();

    [GeneratedRegex("\\[\"([A-Z][A-Za-z]+)\"\\]", RegexOptions.CultureInvariant)]
    private static partial Regex FlowOperationNode();

    [GeneratedRegex(@"`([A-Z][A-Za-z]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex PascalEventToken();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRun();

    [GeneratedRegex(@"public const int ([A-Za-z]+) = (\d+);")]
    private static partial Regex ExitCodeConstant();

    [GeneratedRegex("(?<!^)([A-Z])")]
    private static partial Regex KebabBoundary();

    [GeneratedRegex(@"^<!-- hexalith-example: [a-z-]+ -->$")]
    private static partial Regex MarkerPattern();

    // The drive-letter clause requires the letter not to be preceded by another letter, so a URL scheme such
    // as "https:/" is not mistaken for a "C:\" Windows path while a real "C:\Users" path still matches.
    [GeneratedRegex(@"(?:(?<![A-Za-z])[A-Za-z]:[\\/]|/home/|/Users/|\\\\)", RegexOptions.CultureInvariant)]
    private static partial Regex HostAbsolutePathPattern();

    [GeneratedRegex(@"BEGIN [A-Z ]*PRIVATE KEY|AccountKey=|client_secret\s*[:=]\s*\S|xox[baprs]-|\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.", RegexOptions.CultureInvariant)]
    private static partial Regex SecretMaterialPattern();

    [GeneratedRegex(@"https?://([^/\s)""'\]]+)", RegexOptions.CultureInvariant)]
    private static partial Regex HttpUrlPattern();

    [GeneratedRegex(@"\$\((?<prop>[A-Za-z_][A-Za-z0-9_]*)\)", RegexOptions.CultureInvariant)]
    private static partial Regex MsBuildPropertyReferencePattern();

    [GeneratedRegex(@"^'\$\((?<prop>[A-Za-z_][A-Za-z0-9_]*)\)'\s*==\s*''$", RegexOptions.CultureInvariant)]
    private static partial Regex DefaultMsBuildPropertyConditionPattern();

    [GeneratedRegex(@"\bModelContextProtocol\s+(?<version>[0-9]+(?:\.[0-9]+)+(?:-[0-9A-Za-z.-]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex ModelContextProtocolVersionPattern();

    [GeneratedRegex(@"\bSystem\.CommandLine\s+(?<version>[0-9]+(?:\.[0-9]+)+(?:-[0-9A-Za-z.-]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex SystemCommandLineVersionPattern();

    [GeneratedRegex(@"\bnamespace\s+Hexalith\.Folders\.UI\.E2E\.Tests\.(?<area>[A-Za-z_][A-Za-z0-9_]*)\s*[;{]", RegexOptions.CultureInvariant)]
    private static partial Regex UiE2eNamespacePattern();

    [GeneratedRegex(@"^(?:assembly|module|field|event|method|param|property|return|type)\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex AttributeTargetPrefixPattern();

    [GeneratedRegex(@"^\[\s*(?:Xunit\.)?Fact(?:Attribute)?(?:\s*\(|\s*\]|\s*,)", RegexOptions.CultureInvariant)]
    private static partial Regex FactAttributePattern();

    [GeneratedRegex(@"^\[\s*(?:Xunit\.)?Theory(?:Attribute)?(?:\s*\(|\s*\]|\s*,)", RegexOptions.CultureInvariant)]
    private static partial Regex TheoryAttributePattern();

    [GeneratedRegex(@"^\[\s*(?:Xunit\.)?InlineData(?:Attribute)?\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex InlineDataAttributePattern();

    [GeneratedRegex(@"^\[\s*(?:Xunit\.)?MemberData(?:Attribute)?\s*\(\s*(?:nameof\s*\(\s*(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\)|""(?<name>[A-Za-z_][A-Za-z0-9_]*)"")", RegexOptions.CultureInvariant)]
    private static partial Regex MemberDataAttributePattern();

    [GeneratedRegex(@"^\[\s*(?:Xunit\.)?ClassData(?:Attribute)?\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex ClassDataAttributePattern();

    [GeneratedRegex(@"\bstatic\s+TheoryData\s*<[^>]+>\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:\(\s*\))?\s*(?<arrow>=>)?", RegexOptions.CultureInvariant)]
    private static partial Regex TheoryDataDeclarationPattern();

    [GeneratedRegex(@"\bTheoryData\s*<[^>]+>\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=", RegexOptions.CultureInvariant)]
    private static partial Regex TheoryDataLocalPattern();

    [GeneratedRegex(@"\b(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?:\[|new\b[^{;]*\{)", RegexOptions.CultureInvariant)]
    private static partial Regex LocalCollectionAssignmentPattern();

    [GeneratedRegex(@"\bin\s+(?<collection>[A-Za-z_][A-Za-z0-9_]*)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ForeachInCollectionPattern();

    [GeneratedRegex(@"\G\s*\.\s*Add\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex DotAddCallPattern();

    [GeneratedRegex(@"\b(?<count>\d+)\s+non-accessibility\b", RegexOptions.CultureInvariant)]
    private static partial Regex NonAccessibilityCountPattern();

    [GeneratedRegex(@"\b(?<count>\d+)-test\s+`Accessibility`\s+subset\b", RegexOptions.CultureInvariant)]
    private static partial Regex AccessibilitySubsetBacktickCountPattern();

    [GeneratedRegex(@"\bthe\s+(?<count>\d+)-test\s+Accessibility\s+subset\b", RegexOptions.CultureInvariant)]
    private static partial Regex AccessibilitySubsetPlainCountPattern();

    [GeneratedRegex(@"\ball\s+(?<count>\d+)\s+tests\b", RegexOptions.CultureInvariant)]
    private static partial Regex AllTestsCountPattern();

    [GeneratedRegex(@"\*\*(?<area>[A-Za-z]+)\*\*\s+\((?<count>\d+)\s+(?:tests|cases)\)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownAreaCountPattern();

    [GeneratedRegex(@"Smoke/\s+#\s+(?<route>\d+)\s+route-root smoke tests,\s+(?<assets>\d+)\s+static-asset/circuit tests,\s+and\s+(?<circuit>\d+)\s+circuit interaction test", RegexOptions.CultureInvariant)]
    private static partial Regex SmokeTreeCommentPattern();
}

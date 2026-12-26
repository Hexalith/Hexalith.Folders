using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;

using YamlDotNet.RepresentationModel;

namespace Hexalith.Folders.Contracts.Tests.Deployment;

public sealed partial class ProductionObservabilityConformanceTests
{
    private const string ManifestPath = "deploy/observability/production/observability.yaml";
    private const string PubSubPath = "deploy/dapr/production/pubsub.yaml";
    private const string ServerHostCompositionPath = "src/Hexalith.Folders.Server/FoldersServerHostComposition.cs";
    private const string ServerProjectPath = "src/Hexalith.Folders.Server/Hexalith.Folders.Server.csproj";
    private const string WorkersHostCompositionPath = "src/Hexalith.Folders.Workers/FoldersWorkersHostComposition.cs";
    private const string WorkersProjectPath = "src/Hexalith.Folders.Workers/Hexalith.Folders.Workers.csproj";
    private const string UiCompositionPath = "src/Hexalith.Folders.UI/CompositionRoot.cs";
    private const string UiProjectPath = "src/Hexalith.Folders.UI/Hexalith.Folders.UI.csproj";
    private const string ProbeEndpointsPath = "src/shared/Readiness/FoldersProbeEndpoints.cs";
    private const string ReadinessCheckPath = "src/shared/Readiness/MonitoredSnapshotReadinessCheck.cs";
    private const string BuildsPackagesPropsPath = "references/Hexalith.Builds/Props/Directory.Packages.props";
    private const string TelemetryNamesPath = "src/Hexalith.Folders/Observability/FolderTelemetryNames.cs";
    private const string TelemetryEmitterPath = "src/Hexalith.Folders/Observability/FolderTelemetryEmitter.cs";
    private const string GateScriptPath = "tests/tools/run-production-observability-gates.ps1";
    private const string GovernancePath = "docs/exit-criteria/c0-c13-governance-evidence.yaml";
    private const string C2Path = "docs/exit-criteria/c2-freshness.md";
    private const string OperationsPath = "docs/operations/production-observability.md";
    private const string ReportPath = "_bmad-output/gates/production-observability/latest.json";
    private const string EndpointTemplate = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string LiveAlertEvidence = "reference_pending_story_7_12";

    private static readonly string[] ExpectedExporterSignals = ["traces", "metrics", "logs"];

    private static readonly string[] ExpectedMonitoredSnapshots =
        ["dapr_sidecar_health", "tenants_availability_degraded_mode", "projection_lag"];

    private static readonly SignalIntent[] ExpectedSignals =
    [
        new("projection_lag", "warning", "folders.projection.lag", "docs/exit-criteria/c2-freshness.md", "folders-server"),
        new("dead_letter_depth", "warning", "folders.deadletter.depth", "architecture-i7", "folders-workers"),
        new("provider_failure", "error", "folders.provider.failures", "architecture-i7", "folders-workers"),
        new("stale_lock", "warning", "folders.lock.stale", "architecture-process-patterns", "folders-server"),
        new("cleanup_failure", "error", "folders.cleanup.failures", "prd-cleanup-observability", "folders-workers"),
    ];

    private static readonly AlertRuleIntent[] ExpectedAlertRules =
    [
        new("projection_lag", "warning", "docs/exit-criteria/c2-freshness.md", LiveAlertEvidence),
        new("dead_letter_depth", "warning", "architecture-i7", LiveAlertEvidence),
        new("provider_failure", "error", "architecture-i7", LiveAlertEvidence),
        new("stale_lock", "warning", "architecture-process-patterns", LiveAlertEvidence),
        new("cleanup_failure", "error", "prd-cleanup-observability", LiveAlertEvidence),
    ];

    private static readonly string[] ForbiddenRawIdentifierTags =
    [
        "folders.tenant_id",
        "folders.folder_id",
        "folders.workspace_id",
        "folders.provider_reference",
        "folders.actor_reference",
        "folders.correlation_id",
        "folders.task_id",
    ];

    [Fact]
    public void ProductionObservabilityManifestShouldDeclareSanitizedExporterHealthAndSignalIntent()
    {
        YamlMappingNode spec = LoadManifestSpec();

        Scalar(spec, "diagnosticPolicy").ShouldBe("metadata-only");

        YamlMappingNode exporters = Mapping(spec, "exporters");
        Scalar(exporters, "protocol").ShouldBe("otlp");
        Scalar(exporters, "vendorNeutral").ShouldBe("true");
        Scalar(exporters, "endpointTemplate").ShouldBe(EndpointTemplate, "Exporter endpoint must stay a templating sentinel, never a real URL.");
        SequenceText(exporters, "signals").Order(StringComparer.Ordinal)
            .ShouldBe(ExpectedExporterSignals.Order(StringComparer.Ordinal), "All three OpenTelemetry signal families must be exported.");

        YamlMappingNode[] probes = Sequence(spec, "healthProbes").Children.Cast<YamlMappingNode>().ToArray();
        probes.Select(probe => (Owner: Scalar(probe, "owningComponent"), Kind: Scalar(probe, "kind"), Path: Scalar(probe, "path")))
            .ShouldBe([
                ("folders-server", "liveness", "/alive"), ("folders-server", "readiness", "/ready"),
                ("folders-workers", "liveness", "/alive"), ("folders-workers", "readiness", "/ready"),
                ("folders-ui", "liveness", "/alive"), ("folders-ui", "readiness", "/ready"),
            ], ignoreOrder: true);
        foreach (YamlMappingNode readiness in probes.Where(probe => Scalar(probe, "kind") == "readiness"))
        {
            string[] backend = [.. ExpectedMonitoredSnapshots, "state_store", "eventstore", "provider"];
            (string policy, string[] snapshots) = Scalar(readiness, "owningComponent") switch
            {
                "folders-server" => ("human", [.. backend, "catalog", "memories"]),
                "folders-workers" => ("sidecar", backend),
                "folders-ui" => ("operator-session", ["server"]),
                _ => throw new InvalidOperationException("Unexpected health probe owner."),
            };
            Scalar(readiness, "authorization").ShouldBe(policy);
            SequenceText(readiness, "monitoredSnapshots").ShouldBe(snapshots, ignoreOrder: true);
        }

        SignalIntent[] signals = ParseSignals(spec);
        signals.ShouldBe(ExpectedSignals, ignoreOrder: true);
        signals.Length.ShouldBe(ExpectedSignals.Length);

        SignalIntent projectionLag = signals.Single(signal => signal.Name == "projection_lag");
        projectionLag.ThresholdSource.ShouldBe(C2Path, "Projection-lag threshold must trace to the pinned C2 artifact.");
        YamlMappingNode projectionLagNode = Sequence(spec, "signals").Children.Cast<YamlMappingNode>()
            .Single(signal => Scalar(signal, "name") == "projection_lag");
        Scalar(projectionLagNode, "thresholdMilliseconds").ShouldBe("1000", "Projection-lag threshold must reuse the pinned C2 1000 ms ceiling.");

        AlertRuleIntent[] alertRules = ParseAlertRules(spec);
        alertRules.ShouldBe(ExpectedAlertRules, ignoreOrder: true);
        alertRules.ShouldAllBe(rule => rule.LiveAlertEvidence == LiveAlertEvidence);

        // Semantic hash over the parsed exporter/signal/alert-rule set: drift from the canonical
        // intent changes the hash, so a vacuous or reordered parse cannot silently pass.
        ComputeSemanticHash(signals, alertRules).ShouldBe(ComputeSemanticHash(ExpectedSignals, ExpectedAlertRules));

        AssertManifestMetadataOnly(ReadText(ManifestPath));
    }

    [Fact]
    public void ServiceDefaultsShouldExportThreeSignalFamiliesAndSplitLivenessReadiness()
    {
        // I-6: Server, Workers, and UI consume the centralized Hexalith.Commons.ServiceDefaults
        // package (pinned in Hexalith.Builds), which wires traces, metrics, and logs behind the
        // standard OTEL_EXPORTER_OTLP_ENDPOINT seam. Local Hexalith.Folders.ServiceDefaults is retired.
        string buildsPackages = ReadBuildsPackagesProps();
        buildsPackages.ShouldContain("Include=\"Hexalith.Commons.ServiceDefaults\"", Case.Sensitive);

        foreach (string hostProjectPath in new[] { ServerProjectPath, WorkersProjectPath, UiProjectPath })
        {
            string projectXml = ReadText(hostProjectPath);
            projectXml.ShouldContain("Hexalith.Commons.ServiceDefaults", Case.Sensitive);
            projectXml.ShouldNotContain("Hexalith.Folders.ServiceDefaults", Case.Sensitive);
        }

        // Workers consume full Commons ServiceDefaults with Folders telemetry and monitored readiness.
        string workersComposition = ReadText(WorkersHostCompositionPath);
        workersComposition.ShouldContain("AddHexalithServiceDefaults", Case.Sensitive);
        workersComposition.ShouldContain("FolderTelemetryNames.ServiceName", Case.Sensitive);
        workersComposition.ShouldContain("FolderTelemetryNames.ActivitySourceName", Case.Sensitive);
        workersComposition.ShouldContain("FolderTelemetryNames.MeterName", Case.Sensitive);
        workersComposition.ShouldContain("MonitoredSnapshotReadinessCheck", Case.Sensitive);
        workersComposition.ShouldContain("MapFoldersProbeEndpoints", Case.Sensitive);

        // Server preserves EventStore DomainService defaults while enrolling Folders signals and Commons health checks.
        string serverComposition = ReadText(ServerHostCompositionPath);
        serverComposition.ShouldContain("AddEventStoreDomainService", Case.Sensitive);
        serverComposition.ShouldContain("FolderTelemetryNames.ServiceName", Case.Sensitive);
        serverComposition.ShouldContain("FolderTelemetryNames.MeterName", Case.Sensitive);
        serverComposition.ShouldContain("FolderTelemetryNames.ActivitySourceName", Case.Sensitive);
        serverComposition.ShouldContain("AddHexalithDefaultHealthChecks", Case.Sensitive);
        serverComposition.ShouldContain("MonitoredSnapshotReadinessCheck", Case.Sensitive);

        // UI consumes Commons OpenTelemetry and default liveness health checks.
        string uiComposition = ReadText(UiCompositionPath);
        uiComposition.ShouldContain("ConfigureHexalithOpenTelemetry", Case.Sensitive);
        uiComposition.ShouldContain("AddHexalithDefaultHealthChecks", Case.Sensitive);
        uiComposition.ShouldContain("HexalithServiceDefaults.CreateHealthStatusCodes()", Case.Sensitive);

        uiComposition.ShouldContain("ServerReadinessCheck", Case.Sensitive);
        uiComposition.ShouldContain("probeOptions.ReadinessEndpointPath", Case.Sensitive);
        string registration = ReadText("src/shared/Readiness/ReadinessRegistration.cs");
        registration.ShouldContain("AddEventStoreDomainStateStoreHealthCheck", Case.Sensitive);
        registration.ShouldContain("LiveReadinessSnapshotSource", Case.Sensitive);
        serverComposition.ShouldContain("AddFoldersReadiness(includeSearch: true)", Case.Sensitive);
        workersComposition.ShouldContain("AddFoldersReadiness(includeSearch: false)", Case.Sensitive);

        // I-7: liveness/readiness split mapped via Commons options/status codes with explicit auth policies
        // and without legacy /health/live or /health/ready compatibility routes.
        string probeEndpoints = ReadText(ProbeEndpointsPath);
        probeEndpoints.ShouldContain("HexalithServiceDefaultsOptions", Case.Sensitive);
        probeEndpoints.ShouldContain("HexalithServiceDefaults.CreateHealthStatusCodes()", Case.Sensitive);
        probeEndpoints.ShouldContain("options.LivenessEndpointPath", Case.Sensitive);
        probeEndpoints.ShouldContain("options.HealthEndpointPath", Case.Sensitive);
        probeEndpoints.ShouldContain("options.ReadinessEndpointPath", Case.Sensitive);
        probeEndpoints.ShouldContain("AllowAnonymous()", Case.Sensitive);
        probeEndpoints.ShouldContain("RequireAuthorization(readinessPolicy)", Case.Sensitive);
        probeEndpoints.ShouldNotContain("\"/health/live\"", Case.Sensitive);
        probeEndpoints.ShouldNotContain("\"/health/ready\"", Case.Sensitive);

        string readiness = ReadText(ReadinessCheckPath);
        readiness.ShouldContain("C2ProjectionLagBudgetMilliseconds = 1000", Case.Sensitive);
        readiness.ShouldContain("degraded-but-serving", Case.Sensitive);
        readiness.ShouldContain("HealthStatus.Degraded", Case.Sensitive);
        foreach (string snapshot in ExpectedMonitoredSnapshots)
        {
            readiness.ShouldContain(snapshot, Case.Sensitive);
        }
    }

    [Fact]
    public void OperationalSignalInstrumentsShouldBeBoundedAndCentralizedOnTheSingleMeter()
    {
        string telemetryNames = ReadText(TelemetryNamesPath);
        foreach (string instrument in ExpectedSignals.Select(signal => signal.Instrument))
        {
            telemetryNames.ShouldContain($"\"{instrument}\"", Case.Sensitive);
        }

        telemetryNames.ShouldContain("C2ProjectionLagBudgetMilliseconds = 1000", Case.Sensitive);

        // Low-cardinality guard: no raw scoped identifier may appear as a metric/trace tag name.
        foreach (string rawIdentifierTag in ForbiddenRawIdentifierTags)
        {
            telemetryNames.ShouldNotContain($"\"{rawIdentifierTag}\"", Case.Sensitive);
        }

        // Single Meter/ActivitySource: the emitter must not spin up a parallel telemetry pipeline.
        // Both are created target-typed on the shared telemetry-name constants.
        string emitter = ReadText(TelemetryEmitterPath);
        Regex.Matches(emitter, @"new\(FolderTelemetryNames\.MeterName\)").Count.ShouldBe(1, "All instruments must share the single existing Meter.");
        Regex.Matches(emitter, @"new\(FolderTelemetryNames\.ActivitySourceName\)").Count.ShouldBe(1, "All spans must share the single existing ActivitySource.");
        foreach (string method in new[]
        {
            "RecordProjectionLag",
            "RecordDeadLetterDepth",
            "RecordProviderFailure",
            "RecordStaleLock",
            "RecordCleanupFailure",
        })
        {
            emitter.ShouldContain(method, Case.Sensitive);
        }
    }

    [Fact]
    public void DeadLetterTopicsShouldBeDeclaredInProductionPubSub()
    {
        string[] declared = Regex.Matches(ReadText("src/Hexalith.Folders.Workers/FoldersWorkersModule.cs"),
            "DeadLetterTopic\\s*=\\s*\"([^\"]+)\"").Select(match => match.Groups[1].Value)
            .Order(StringComparer.Ordinal).ToArray();
        declared.ShouldBe(["deadletter.folders.events", "deadletter.tenants.events"]);
        YamlMappingNode worker = Mapping(LoadSingleYamlDocument("deploy/dapr/production/pubsub.workers.yaml"), "spec");
        string publishing = Scalar(Sequence(worker, "metadata").Children.Cast<YamlMappingNode>()
            .Single(item => Scalar(item, "name") == "publishingScopes"), "value");
        publishing.Split(';').Single(item => item.StartsWith("folders-workers=", StringComparison.Ordinal))
            .Split('=')[1].Split(',').Order(StringComparer.Ordinal).ShouldBe(declared);
        YamlMappingNode shared = Mapping(LoadSingleYamlDocument(PubSubPath), "spec");
        Scalar(Sequence(shared, "metadata").Children.Cast<YamlMappingNode>()
            .Single(item => Scalar(item, "name") == "deadLetterTopics"), "value")
            .Split(',').Order(StringComparer.Ordinal).ShouldBe(declared);
        YamlMappingNode signal = Sequence(LoadManifestSpec(), "signals").Children.Cast<YamlMappingNode>()
            .Single(item => Scalar(item, "instrument") == "folders.deadletter.depth");
        SequenceText(signal, "topics").Order(StringComparer.Ordinal).ShouldBe(declared);

        string recovery = ReadText("docs/operations/folder-permission-projection-recovery.md");
        foreach (string topic in declared) recovery.ShouldContain(topic);
        foreach (string action in new[] { "Depth alert", "Inspect", "Replay", "Drain", "/tenants/events" })
            recovery.ShouldContain(action);
    }

    [Fact]
    public void ProductionObservabilityGateScriptShouldFailClosedAndEmitBoundedEvidence()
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
            LiveAlertEvidence,
            "Hexalith.Folders.Contracts.Tests.Deployment.ProductionObservabilityConformanceTests",
            "--filter-class $testClass",
            "--list-tests",
            "--report-xunit-trx --report-xunit-trx-filename $trxName",
        })
        {
            script.ShouldContain(required, Case.Sensitive);
        }

        script.ShouldNotContain("$runnerMethods", Case.Sensitive);
        script.ShouldNotContain(".github/workflows/", Case.Insensitive);
        script.ShouldNotContain(string.Concat("--", "recursive"), Case.Insensitive);
        script.ShouldContain("owning_component = 'folders-server'; liveness = '/alive'; readiness = '/ready'", Case.Sensitive);
        script.ShouldContain("owning_component = 'folders-workers'; liveness = '/alive'; readiness = '/ready'", Case.Sensitive);
        script.ShouldContain("owning_component = 'folders-ui'; liveness = '/alive'; readiness = '/ready'", Case.Sensitive);
    }

    [Fact]
    public void GovernanceEvidenceAndC2DocsShouldRecordStory712Ownership()
    {
        YamlMappingNode governance = LoadSingleYamlDocument(GovernancePath);
        YamlMappingNode c2 = Sequence(governance, "criteria").Children.Cast<YamlMappingNode>()
            .Single(node => Scalar(node, "criterion_id") == "C2");

        Scalar(c2, "status").ShouldBe("approved");
        Scalar(c2, "artifact_path").ShouldBe(C2Path);
        Scalar(c2, "result_summary").ShouldContain("Story 7.12", Case.Sensitive);
        Scalar(c2, "result_summary").ShouldContain("production observability", Case.Insensitive);

        string c2Doc = ReadText(C2Path);
        c2Doc.ShouldContain("1000", Case.Sensitive);
        c2Doc.ShouldContain("Story 7.12", Case.Sensitive);
        // The deferred-implementation section must record what 7.12 now implements without redefining the target.
        string deferred = c2Doc[c2Doc.IndexOf("## Deferred implementation", StringComparison.Ordinal)..];
        deferred.ShouldContain("production observability", Case.Insensitive);
    }

    [Fact]
    public void OperationsDocShouldDocumentValidationAndMetadataOnlyPolicy()
    {
        string operations = ReadText(OperationsPath);
        foreach (string required in new[]
        {
            "pwsh ./tests/tools/run-production-observability-gates.ps1",
            ReportPath,
            "metadata-only",
            "reviewer",
            "rerun",
        })
        {
            operations.ShouldContain(required, Case.Sensitive);
        }

        BehavioralGateVerificationTests.AssertValidRootSubmoduleCommands(operations, OperationsPath, requireCommand: true);
        AssertManifestMetadataOnly(operations);
    }

    [Fact]
    public void ProductionObservabilityLatestReportShouldStayMetadataOnlyWhenPresent()
    {
        string fullReportPath = RepositoryPath(ReportPath);
        if (!File.Exists(fullReportPath))
        {
            return;
        }

        using JsonDocument document = JsonDocument.Parse(ReadText(ReportPath));
        JsonElement root = document.RootElement;

        RequiredString(root, "gate").ShouldBe("production-observability");
        RequiredString(root, "diagnostic_policy").ShouldBe("metadata-only");
        RequiredString(root, "report_path").ShouldBe(ReportPath);
        AssertMetadataOnlyJson(root);
    }

    [Fact]
    public void NegativeControlsRejectVacuousAndUnsafeObservabilityEvidence()
    {
        // A manifest missing a required signal must fail the inventory-equality assertion.
        SignalIntent[] missingSignal = ExpectedSignals.Where(signal => signal.Name != "cleanup_failure").ToArray();
        Should.Throw<ShouldAssertException>(() => missingSignal.ShouldBe(ExpectedSignals, ignoreOrder: true));

        // A reordered/mutated alert-rule set changes the semantic hash.
        AlertRuleIntent[] mutated = [.. ExpectedAlertRules[..^1], ExpectedAlertRules[^1] with { Severity = "warning" }];
        ComputeSemanticHash(ExpectedSignals, mutated).ShouldNotBe(ComputeSemanticHash(ExpectedSignals, ExpectedAlertRules));

        // Malformed YAML/JSON must fail to parse rather than pass vacuously.
        Should.Throw<JsonException>(() => JsonDocument.Parse("{ \"gate\": \"production-observability\", "));

        // Unsafe diagnostics, production URLs, and absolute paths are rejected by the SAME scanner that
        // guards the real manifest, not a standalone assertion.
        Should.Throw<ShouldAssertException>(() => AssertManifestMetadataOnly("endpoint: https://prod.example.com/otlp"));
        Should.Throw<ShouldAssertException>(() => AssertManifestMetadataOnly("token: synthetic_pat_value"));
        Should.Throw<ShouldAssertException>(() => AssertManifestMetadataOnly("evidence_path: /home/runner/work/secret"));

        // Behavioral root-submodule validation rejects recursive, remote, and undeclared paths while accepting root .gitmodules entries.
        string validSubmoduleCommand = "git submodule update --init --checkout "
            + string.Join(' ', BehavioralGateVerificationTests.ReadRootSubmodulePaths().Take(2));
        Should.Throw<ShouldAssertException>(() => BehavioralGateVerificationTests.AssertValidRootSubmoduleCommands(
            "git submodule update --init " + string.Concat("--", "recursive"),
            "negative-control"));
        Should.Throw<ShouldAssertException>(() => BehavioralGateVerificationTests.AssertValidRootSubmoduleCommands(
            "git submodule update --init --checkout references/Hexalith.NonExistent",
            "negative-control"));
        Should.NotThrow(() => BehavioralGateVerificationTests.AssertValidRootSubmoduleCommands(
            validSubmoduleCommand,
            "positive-control"));
    }

    private static SignalIntent[] ParseSignals(YamlMappingNode spec)
        => Sequence(spec, "signals").Children.Cast<YamlMappingNode>()
            .Select(signal => new SignalIntent(
                Scalar(signal, "name"),
                Scalar(signal, "severity"),
                Scalar(signal, "instrument"),
                Scalar(signal, "thresholdSource"),
                Scalar(signal, "owningComponent")))
            .ToArray();

    private static AlertRuleIntent[] ParseAlertRules(YamlMappingNode spec)
        => Sequence(spec, "alertRules").Children.Cast<YamlMappingNode>()
            .Select(rule => new AlertRuleIntent(
                Scalar(rule, "signal"),
                Scalar(rule, "severity"),
                Scalar(rule, "thresholdSource"),
                Scalar(rule, "liveAlertEvidence")))
            .ToArray();

    private static string ComputeSemanticHash(IEnumerable<SignalIntent> signals, IEnumerable<AlertRuleIntent> alertRules)
    {
        var semantic = new
        {
            Exporters = ExpectedExporterSignals.Order(StringComparer.Ordinal).ToArray(),
            Signals = signals
                .OrderBy(static signal => signal.Name, StringComparer.Ordinal)
                .Select(static signal => new { signal.Name, signal.Severity, signal.Instrument, signal.ThresholdSource, signal.OwningComponent })
                .ToArray(),
            AlertRules = alertRules
                .OrderBy(static rule => rule.Signal, StringComparer.Ordinal)
                .Select(static rule => new { rule.Signal, rule.Severity, rule.ThresholdSource, rule.LiveAlertEvidence })
                .ToArray(),
        };

        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(semantic);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static YamlMappingNode LoadManifestSpec()
        => Mapping(LoadSingleYamlDocument(ManifestPath), "spec");

    private static YamlMappingNode LoadSingleYamlDocument(string relativePath)
    {
        using StreamReader reader = File.OpenText(RepositoryPath(relativePath));
        YamlStream stream = new();
        stream.Load(reader);
        stream.Documents.Count.ShouldBe(1, relativePath);
        return stream.Documents[0].RootNode.ShouldBeOfType<YamlMappingNode>();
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

    private static string[] SequenceText(YamlMappingNode node, string key)
        => Sequence(node, key).Children.Cast<YamlScalarNode>().Select(static scalar => scalar.Value ?? string.Empty).ToArray();

    private static string ReadText(string relativePath)
        => File.ReadAllText(RepositoryPath(relativePath), Encoding.UTF8);

    private static string ReadBuildsPackagesProps()
    {
        string path = RepositoryPath(BuildsPackagesPropsPath);
        if (!File.Exists(path))
        {
            path = RepositoryPath("../Hexalith.Builds/Props/Directory.Packages.props");
        }

        return File.ReadAllText(path, Encoding.UTF8);
    }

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

    private static void AssertManifestMetadataOnly(string value)
    {
        // Health-probe paths like /alive and repository-relative doc references are legitimate;
        // only secret material, real URLs, and host-absolute paths are forbidden.
        UnsafeManifestPattern().IsMatch(value).ShouldBeFalse($"Observability artifact must stay metadata-only: {Excerpt(value)}");
        HostAbsolutePathPattern().IsMatch(value).ShouldBeFalse($"Observability artifact must not contain a host-absolute path: {Excerpt(value)}");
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
                AssertManifestMetadataOnly(element.GetString().ShouldNotBeNull());
                break;
        }
    }

    private static string Excerpt(string value) => value.Length <= 80 ? value : value[..80];

    [GeneratedRegex(@"https?://|BEGIN [A-Z ]*PRIVATE KEY|client_secret|api[_-]?key|AccountKey=|bearer\s|password\s*=|\btoken\b|\bsecret\b|\bcredential\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnsafeManifestPattern();

    [GeneratedRegex(@"(?:[A-Za-z]:[\\/]|/home/|/Users/|\\\\)", RegexOptions.CultureInvariant)]
    private static partial Regex HostAbsolutePathPattern();

    private sealed record SignalIntent(string Name, string Severity, string Instrument, string ThresholdSource, string OwningComponent);

    private sealed record AlertRuleIntent(string Signal, string Severity, string ThresholdSource, string LiveAlertEvidence);
}

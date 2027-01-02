using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Contracts.Tests.Deployment;

/// <summary>
/// Behavioral verification tests and shared root-submodule command checks for the Story 11.16 refactored
/// module gate scripts. Exercises the real PowerShell TRX/discovery helper against positive and negative
/// counterexamples (vacuous runs, silent filtering, skipped/failed outcomes, unexpected classes, and
/// workflow/method-pin drift) rather than pinning static script text alone.
/// </summary>
public sealed partial class BehavioralGateVerificationTests(WarmPowerShellFixture pwsh)
    : IClassFixture<WarmPowerShellFixture>
{
    private const string HelperScriptPath = "tests/tools/behavioral-trx-gate-helpers.ps1";
    private const string BaselineGateScriptPath = "tests/tools/run-baseline-ci-gates.ps1";
    private const string RetentionGateScriptPath = "tests/tools/run-retention-deletion-gates.ps1";
    private const string CapacityCalibrationGateScriptPath = "tests/tools/run-capacity-calibration-gates.ps1";

    private static readonly string[] RefactoredDynamicGateScripts =
    [
        "tests/tools/run-operations-audit-docs-gates.ps1",
        "tests/tools/run-provider-error-docs-gates.ps1",
        "tests/tools/run-consumer-docs-gates.ps1",
        "tests/tools/run-adr-runbook-docs-gates.ps1",
        "tests/tools/run-dapr-policy-conformance-gates.ps1",
        "tests/tools/run-production-observability-gates.ps1",
        "tests/tools/run-security-redaction-ci-gates.ps1",
    ];

    /// <summary>
    /// Reads all root-declared submodule paths from <c>.gitmodules</c>.
    /// </summary>
    /// <returns>The non-empty set of root-declared submodule paths normalized with forward slashes.</returns>
    internal static IReadOnlySet<string> ReadRootSubmodulePaths()
    {
        string gitmodules = ReadText(".gitmodules");
        HashSet<string> paths = new(StringComparer.Ordinal);
        foreach (Match match in GitmodulesPathLine().Matches(gitmodules))
        {
            string normalized = match.Groups["path"].Value.Trim().Replace('\\', '/');
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                paths.Add(normalized);
            }
        }

        paths.ShouldNotBeEmpty("Root .gitmodules must declare at least one submodule path.");
        return paths;
    }

    /// <summary>
    /// Behaviorally validates submodule setup instructions in a document or script against the root
    /// <c>.gitmodules</c> catalog, rejecting recursive/remote flags and any undeclared or nested submodule path.
    /// </summary>
    /// <param name="text">The document or script text to validate.</param>
    /// <param name="context">A short diagnostic label identifying the source being validated.</param>
    /// <param name="requireCommand">Whether at least one root-level init command must be present.</param>
    internal static void AssertValidRootSubmoduleCommands(string text, string context, bool requireCommand = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);

        string recursiveFlag = string.Concat("--", "recursive");
        string recurseSubmodulesFlag = string.Concat("--", "recurse-submodules");

        text.Contains(recursiveFlag, StringComparison.OrdinalIgnoreCase)
            .ShouldBeFalse($"{context} must never request recursive nested submodule initialization.");
        text.Contains(recurseSubmodulesFlag, StringComparison.OrdinalIgnoreCase)
            .ShouldBeFalse($"{context} must never request recurse-submodules initialization.");
        RemoteSubmoduleUpdatePattern().IsMatch(text)
            .ShouldBeFalse($"{context} must never request --remote submodule updates.");

        MatchCollection commands = RootSubmoduleUpdateCommandPattern().Matches(text);
        if (requireCommand)
        {
            commands.Count.ShouldBeGreaterThan(0, $"{context} must document an explicit root-level 'git submodule update --init --checkout <paths>' command.");
        }

        IReadOnlySet<string> declaredPaths = ReadRootSubmodulePaths();
        foreach (Match command in commands)
        {
            string tail = command.Groups["args"].Value.Trim().TrimEnd('.', ',', ';', ')');
            string[] tokens = tail.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            tokens.ShouldNotBeEmpty($"{context} root submodule init command must specify '--init --checkout' and at least one root-declared submodule path.");

            bool hasInit = false;
            bool hasCheckout = false;
            bool seenPath = false;
            HashSet<string> seenInCommand = new(StringComparer.Ordinal);
            foreach (string token in tokens)
            {
                if (token.StartsWith('-'))
                {
                    seenPath.ShouldBeFalse($"{context} submodule init command contains flag '{token}' after path operands.");

                    if (string.Equals(token, "--init", StringComparison.Ordinal))
                    {
                        hasInit.ShouldBeFalse($"{context} submodule init command duplicates '--init'.");
                        hasInit = true;
                        continue;
                    }

                    if (string.Equals(token, "--checkout", StringComparison.Ordinal))
                    {
                        hasCheckout.ShouldBeFalse($"{context} submodule init command duplicates '--checkout'.");
                        hasCheckout = true;
                        continue;
                    }

                    throw new ShouldAssertException($"{context} submodule init command contains unexpected flag '{token}'.");
                }

                seenPath = true;
                declaredPaths.ShouldContain(token, $"{context} references submodule path '{token}' which is not declared in root .gitmodules.");
                seenInCommand.Add(token).ShouldBeTrue($"{context} duplicates submodule path '{token}' in a single init command.");
            }

            hasInit.ShouldBeTrue($"{context} submodule init command must include '--init'.");
            hasCheckout.ShouldBeTrue($"{context} submodule init command must include '--checkout'.");
            seenInCommand.Count.ShouldBeGreaterThan(0, $"{context} root submodule init command must list at least one root-declared submodule path.");
        }
    }

    /// <summary>
    /// Positive control verifying the behavioral TRX helper accepts a complete passing TRX that matches
    /// every dynamically discovered test case (including parameterized Theory rows).
    /// </summary>
    [Fact]
    public void BehavioralTrxHelperAcceptsCompletePassingTrxMatchingDiscoveredTests()
    {
        string trx = BuildTrxXml(
            [
                ("11111111-1111-1111-1111-111111111111", "Demo.TargetTests.FirstFact", "Demo.TargetTests", "FirstFact", "Passed"),
                ("22222222-2222-2222-2222-222222222222", "Demo.TargetTests.ParameterizedTheory(x: 1)", "Demo.TargetTests", "ParameterizedTheory", "Passed"),
            ],
            executed: 2,
            passed: 2,
            failed: 0,
            notExecuted: 0);

        using JsonDocument result = InvokeBehavioralTrxHelper(
            trx,
            ["Demo.TargetTests"],
            ["Demo.TargetTests.FirstFact", "Demo.TargetTests.ParameterizedTheory(x: 1)"],
            runnerExitCode: 0);

        JsonElement root = result.RootElement;
        root.GetProperty("Passed").GetBoolean().ShouldBeTrue();
        root.GetProperty("Reason").GetString().ShouldBe("passed");
        root.GetProperty("DiscoveredCount").GetInt32().ShouldBe(2);
        root.GetProperty("ExecutedCount").GetInt32().ShouldBe(2);
        root.GetProperty("PassedCount").GetInt32().ShouldBe(2);
        root.GetProperty("NonPassingCount").GetInt32().ShouldBe(0);
        root.GetProperty("MissingCount").GetInt32().ShouldBe(0);
    }

    /// <summary>
    /// Negative control (i): verifies zero executed tests, empty discovery, missing TRX, and malformed TRX
    /// are all rejected fail-closed with a <c>GATE-VACUOUS</c> diagnostic even when the runner exited 0.
    /// </summary>
    [Fact]
    public void BehavioralTrxHelperRejectsZeroExecutedMissingAndMalformedTrxAsGateVacuous()
    {
        string emptyTrx = BuildTrxXml([], executed: 0, passed: 0, failed: 0, notExecuted: 0);
        using (JsonDocument zeroExecuted = InvokeBehavioralTrxHelper(
            emptyTrx,
            ["Demo.TargetTests"],
            ["Demo.TargetTests.FirstFact"],
            runnerExitCode: 0))
        {
            zeroExecuted.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            zeroExecuted.RootElement.GetProperty("Reason").GetString().ShouldBe("zero-executed-tests");
            zeroExecuted.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }

        using (JsonDocument zeroDiscovered = InvokeBehavioralTrxHelper(
            emptyTrx,
            ["Demo.TargetTests"],
            [],
            runnerExitCode: 0))
        {
            zeroDiscovered.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            zeroDiscovered.RootElement.GetProperty("Reason").GetString().ShouldBe("zero-discovered-tests");
            zeroDiscovered.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }

        using (JsonDocument malformed = InvokeBehavioralTrxHelper(
            "<TestRun><Results>",
            ["Demo.TargetTests"],
            ["Demo.TargetTests.FirstFact"],
            runnerExitCode: 0))
        {
            malformed.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            malformed.RootElement.GetProperty("Reason").GetString().ShouldBe("malformed-trx-report");
            malformed.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }

        using (JsonDocument missing = InvokeBehavioralTrxHelper(
            trxContent: null,
            ["Demo.TargetTests"],
            ["Demo.TargetTests.FirstFact"],
            runnerExitCode: 0))
        {
            missing.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            missing.RootElement.GetProperty("Reason").GetString().ShouldBe("missing-trx-report");
            missing.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }
    }

    /// <summary>
    /// Negative control (ii): verifies silent filtering (a discovered test case omitted from execution) and
    /// unexpected test-class execution both fail closed as <c>GATE-VACUOUS</c>.
    /// </summary>
    [Fact]
    public void BehavioralTrxHelperRejectsSilentFilteringAndUnexpectedTestClasses()
    {
        string partialTrx = BuildTrxXml(
            [
                ("11111111-1111-1111-1111-111111111111", "Demo.TargetTests.TestA", "Demo.TargetTests", "TestA", "Passed"),
                ("22222222-2222-2222-2222-222222222222", "Demo.TargetTests.TestB", "Demo.TargetTests", "TestB", "Passed"),
            ],
            executed: 2,
            passed: 2,
            failed: 0,
            notExecuted: 0);

        using (JsonDocument dropped = InvokeBehavioralTrxHelper(
            partialTrx,
            ["Demo.TargetTests"],
            ["Demo.TargetTests.TestA", "Demo.TargetTests.TestB", "Demo.TargetTests.TestC"],
            runnerExitCode: 0))
        {
            dropped.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            dropped.RootElement.GetProperty("Reason").GetString().ShouldBe("missing-discovered-tests");
            dropped.RootElement.GetProperty("MissingCount").GetInt32().ShouldBe(1);
            dropped.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }

        string wrongClassTrx = BuildTrxXml(
            [
                ("33333333-3333-3333-3333-333333333333", "Demo.OtherTests.UnrelatedTest", "Demo.OtherTests", "UnrelatedTest", "Passed"),
            ],
            executed: 1,
            passed: 1,
            failed: 0,
            notExecuted: 0);

        using (JsonDocument wrongClass = InvokeBehavioralTrxHelper(
            wrongClassTrx,
            ["Demo.TargetTests"],
            ["Demo.TargetTests.TestA"],
            runnerExitCode: 0))
        {
            wrongClass.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            wrongClass.RootElement.GetProperty("Reason").GetString().ShouldBe("unexpected-test-class");
            wrongClass.RootElement.GetProperty("UnexpectedClassCount").GetInt32().ShouldBe(1);
            wrongClass.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }
    }

    /// <summary>
    /// Negative control (iii): verifies any non-passing TRX outcome (<c>Failed</c>, <c>NotExecuted</c>,
    /// <c>Skipped</c>, <c>Inconclusive</c>) or non-zero runner exit code is rejected fail-closed.
    /// </summary>
    /// <param name="outcome">The non-passing TRX outcome attribute value to inject.</param>
    [Theory]
    [InlineData("Failed")]
    [InlineData("NotExecuted")]
    [InlineData("Skipped")]
    [InlineData("Inconclusive")]
    public void BehavioralTrxHelperRejectsNonPassingTrxOutcomes(string outcome)
    {
        int failedCount = string.Equals(outcome, "Failed", StringComparison.Ordinal) ? 1 : 0;
        int notExecutedCount = string.Equals(outcome, "NotExecuted", StringComparison.Ordinal) ? 1 : 0;

        string trx = BuildTrxXml(
            [
                ("11111111-1111-1111-1111-111111111111", "Demo.TargetTests.TestA", "Demo.TargetTests", "TestA", "Passed"),
                ("22222222-2222-2222-2222-222222222222", "Demo.TargetTests.TestB", "Demo.TargetTests", "TestB", outcome),
            ],
            executed: 2,
            passed: 1,
            failed: failedCount,
            notExecuted: notExecutedCount);

        using JsonDocument result = InvokeBehavioralTrxHelper(
            trx,
            ["Demo.TargetTests"],
            ["Demo.TargetTests.TestA", "Demo.TargetTests.TestB"],
            runnerExitCode: 0);

        result.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
        result.RootElement.GetProperty("Reason").GetString().ShouldBe("non-passing-outcomes");
        result.RootElement.GetProperty("NonPassingCount").GetInt32().ShouldBe(1);
    }

    /// <summary>
    /// Negative control verifying a non-zero runner exit code is rejected even when the TRX file shows passed results.
    /// </summary>
    [Fact]
    public void BehavioralTrxHelperRejectsNonZeroRunnerExitCode()
    {
        string trx = BuildTrxXml(
            [
                ("11111111-1111-1111-1111-111111111111", "Demo.TargetTests.TestA", "Demo.TargetTests", "TestA", "Passed"),
            ],
            executed: 1,
            passed: 1,
            failed: 0,
            notExecuted: 0);

        using JsonDocument result = InvokeBehavioralTrxHelper(
            trx,
            ["Demo.TargetTests"],
            ["Demo.TargetTests.TestA"],
            runnerExitCode: 1);

        result.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
        result.RootElement.GetProperty("Reason").GetString().ShouldBe("runner-nonzero-exit");
    }

    /// <summary>
    /// Verifies the MTP <c>--list-tests</c> parser accepts valid discovery output and fails closed on
    /// zero-test discovery, count mismatch, or non-zero exit codes.
    /// </summary>
    [Fact]
    public void MtpDiscoveryParserAcceptsValidOutputAndRejectsVacuousOrDriftedOutput()
    {
        string[] validLines =
        [
            "Discovering tests from Demo.Tests.dll (net11.0|x64)",
            string.Empty,
            "Discovered 2 tests in assembly - Demo.Tests.dll (net11.0|x64)",
            "  Demo.TargetTests.FirstFact",
            "  Demo.TargetTests.RowTheory(value: \"alpha\")",
            string.Empty,
            "Discovered 2 tests.",
        ];

        using (JsonDocument valid = InvokeMtpDiscoveryParser(validLines, exitCode: 0, ["Demo.TargetTests"]))
        {
            valid.RootElement.GetProperty("Passed").GetBoolean().ShouldBeTrue();
            valid.RootElement.GetProperty("Count").GetInt32().ShouldBe(2);
        }

        string[] zeroLines =
        [
            "Discovering tests from Demo.Tests.dll (net11.0|x64)",
            "Discovered 0 tests in assembly - Demo.Tests.dll (net11.0|x64)",
            string.Empty,
            "Discovered 0 tests.",
        ];

        using (JsonDocument zero = InvokeMtpDiscoveryParser(zeroLines, exitCode: 0, ["Demo.TargetTests"]))
        {
            zero.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            zero.RootElement.GetProperty("Reason").GetString().ShouldBe("zero-discovered-tests");
            zero.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }

        string[] mismatchedLines =
        [
            "Discovered 2 tests in assembly - Demo.Tests.dll (net11.0|x64)",
            "  Demo.TargetTests.FirstFact",
            string.Empty,
            "Discovered 2 tests.",
        ];

        using (JsonDocument mismatch = InvokeMtpDiscoveryParser(mismatchedLines, exitCode: 0, ["Demo.TargetTests"]))
        {
            mismatch.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            mismatch.RootElement.GetProperty("Reason").GetString().ShouldBe("discovery-count-mismatch");
            mismatch.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }

        using (JsonDocument nonzero = InvokeMtpDiscoveryParser(zeroLines, exitCode: 8, ["Demo.TargetTests"]))
        {
            nonzero.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            nonzero.RootElement.GetProperty("Reason").GetString().ShouldBe("discovery-nonzero-exit");
            nonzero.RootElement.GetProperty("Message").GetString().ShouldNotBeNull().ShouldContain("GATE-VACUOUS", Case.Sensitive);
        }
    }

    /// <summary>
    /// Behavioral control for multi-row <c>[Theory]</c> tests: verifies MTP <c>test-case</c> discovery and
    /// TRX matching passes when every parameterized row executes and fails closed when any row is omitted,
    /// skipped, or replaced by a stale TRX snapshot.
    /// </summary>
    [Fact]
    public void BehavioralTrxHelperVerifiesMultiRowTheoryExecutionAndRejectsMissingSkippedOrStaleRows()
    {
        string[] discoveredRows =
        [
            "Demo.TargetTests.ParameterizedTheory(row: \"one\")",
            "Demo.TargetTests.ParameterizedTheory(row: \"two\")",
            "Demo.TargetTests.ParameterizedTheory(row: \"three\")",
        ];

        string completeTheoryTrx = BuildTrxXml(
            [
                ("11111111-1111-1111-1111-111111111111", discoveredRows[0], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
                ("22222222-2222-2222-2222-222222222222", discoveredRows[1], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
                ("33333333-3333-3333-3333-333333333333", discoveredRows[2], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
            ],
            executed: 3,
            passed: 3,
            failed: 0,
            notExecuted: 0);

        using (JsonDocument complete = InvokeBehavioralTrxHelper(
            completeTheoryTrx,
            ["Demo.TargetTests"],
            discoveredRows,
            runnerExitCode: 0))
        {
            complete.RootElement.GetProperty("Passed").GetBoolean().ShouldBeTrue();
            complete.RootElement.GetProperty("DiscoveredCount").GetInt32().ShouldBe(3);
            complete.RootElement.GetProperty("PassedCount").GetInt32().ShouldBe(3);
        }

        string missingRowTrx = BuildTrxXml(
            [
                ("11111111-1111-1111-1111-111111111111", discoveredRows[0], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
                ("22222222-2222-2222-2222-222222222222", discoveredRows[1], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
            ],
            executed: 2,
            passed: 2,
            failed: 0,
            notExecuted: 0);

        using (JsonDocument missingRow = InvokeBehavioralTrxHelper(
            missingRowTrx,
            ["Demo.TargetTests"],
            discoveredRows,
            runnerExitCode: 0))
        {
            missingRow.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            missingRow.RootElement.GetProperty("Reason").GetString().ShouldBe("missing-discovered-tests");
            missingRow.RootElement.GetProperty("MissingCount").GetInt32().ShouldBe(1);
        }

        string skippedRowTrx = BuildTrxXml(
            [
                ("11111111-1111-1111-1111-111111111111", discoveredRows[0], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
                ("22222222-2222-2222-2222-222222222222", discoveredRows[1], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
                ("33333333-3333-3333-3333-333333333333", discoveredRows[2], "Demo.TargetTests", "ParameterizedTheory", "NotExecuted"),
            ],
            executed: 3,
            passed: 2,
            failed: 0,
            notExecuted: 1);

        using (JsonDocument skippedRow = InvokeBehavioralTrxHelper(
            skippedRowTrx,
            ["Demo.TargetTests"],
            discoveredRows,
            runnerExitCode: 0))
        {
            skippedRow.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            skippedRow.RootElement.GetProperty("Reason").GetString().ShouldBe("non-passing-outcomes");
            skippedRow.RootElement.GetProperty("NonPassingCount").GetInt32().ShouldBe(1);
        }

        string staleRowTrx = BuildTrxXml(
            [
                ("11111111-1111-1111-1111-111111111111", discoveredRows[0], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
                ("22222222-2222-2222-2222-222222222222", discoveredRows[1], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
                ("33333333-3333-3333-3333-333333333333", discoveredRows[2], "Demo.TargetTests", "ParameterizedTheory", "Passed"),
                ("44444444-4444-4444-4444-444444444444", "Demo.TargetTests.ParameterizedTheory(row: \"stale\")", "Demo.TargetTests", "ParameterizedTheory", "Passed"),
            ],
            executed: 4,
            passed: 4,
            failed: 0,
            notExecuted: 0);

        using (JsonDocument staleRow = InvokeBehavioralTrxHelper(
            staleRowTrx,
            ["Demo.TargetTests"],
            discoveredRows,
            runnerExitCode: 0))
        {
            staleRow.RootElement.GetProperty("Passed").GetBoolean().ShouldBeFalse();
            staleRow.RootElement.GetProperty("Reason").GetString().ShouldBe("unexpected-executed-tests");
            staleRow.RootElement.GetProperty("ExtraCount").GetInt32().ShouldBe(1);
        }
    }

    /// <summary>
    /// Verifies that all refactored module gate scripts use dynamic behavioral discovery without hardcoded
    /// method arrays or <c>.github/workflows/</c> coupling, and that every <c>runner_classes</c> selector in
    /// <c>run-baseline-ci-gates.ps1</c> resolves to a live compiled test class in this assembly.
    /// </summary>
    [Fact]
    public void RefactoredModuleGateScriptsUseDynamicDiscoveryWithoutHardcodedMethodListsOrWorkflowCoupling()
    {
        foreach (string scriptPath in RefactoredDynamicGateScripts)
        {
            string script = ReadText(scriptPath);
            script.ShouldContain("behavioral-trx-gate-helpers.ps1", Case.Sensitive, scriptPath);
            script.ShouldContain("--list-tests", Case.Sensitive, scriptPath);
            script.ShouldContain("Test-BehavioralTrxGateResult", Case.Sensitive, scriptPath);
            script.ShouldNotContain("$runnerMethods", Case.Sensitive, scriptPath);
            script.ShouldNotContain("runner_methods", Case.Sensitive, scriptPath);
            script.ShouldNotContain(".github/workflows/", Case.Insensitive, scriptPath);
        }

        ReadText(RetentionGateScriptPath).ShouldNotContain(".github/workflows/", Case.Insensitive);
        ReadText(CapacityCalibrationGateScriptPath).ShouldNotContain(".github/workflows/", Case.Insensitive);

        string baselineScript = ReadText(BaselineGateScriptPath);
        baselineScript.ShouldContain("Get-MtpDiscoveredTests", Case.Sensitive, BaselineGateScriptPath);
        baselineScript.ShouldContain("CreateTempSubdirectory", Case.Sensitive, BaselineGateScriptPath);
        baselineScript.ShouldContain("--report-xunit-trx", Case.Sensitive, BaselineGateScriptPath);
        baselineScript.ShouldContain("Test-BehavioralTrxGateResult", Case.Sensitive, BaselineGateScriptPath);
        baselineScript.ShouldNotContain("Get-XunitAssemblyDiscoveredMethods", Case.Sensitive, BaselineGateScriptPath);
        baselineScript.ShouldNotContain("test-method", Case.Sensitive, BaselineGateScriptPath);

        Match runnerClassesBlock = RunnerClassesBlockPattern().Match(baselineScript);
        runnerClassesBlock.Success.ShouldBeTrue("run-baseline-ci-gates.ps1 must declare a runner_classes block.");

        string[] selectors = QuotedSelectorPattern().Matches(runnerClassesBlock.Groups["body"].Value)
            .Select(static match => match.Groups["value"].Value)
            .ToArray();
        selectors.ShouldNotBeEmpty("run-baseline-ci-gates.ps1 runner_classes must not be empty.");

        var contractsTestsAssembly = typeof(BehavioralGateVerificationTests).Assembly;
        foreach (string selector in selectors)
        {
            contractsTestsAssembly.GetType(selector, throwOnError: false, ignoreCase: false)
                .ShouldNotBeNull($"run-baseline-ci-gates.ps1 references non-existent test class '{selector}'.");
        }
    }

    /// <summary>
    /// Negative control (iv): verifies both the C# and PowerShell behavioral <c>.gitmodules</c> validators
    /// reject bare, incomplete, recursive, remote, undeclared, nested, duplicate, unknown-flag, and missing
    /// submodule update commands while accepting valid root-declared subsets (including reordered required flags).
    /// </summary>
    [Fact]
    public void RootSubmoduleCommandValidationRejectsUnsafeFlagsAndUndeclaredPaths()
    {
        string[] declared = ReadRootSubmodulePaths().OrderBy(static p => p, StringComparer.Ordinal).ToArray();
        declared.Length.ShouldBeGreaterThanOrEqualTo(2);

        string validCommand = $"git submodule update --init --checkout {declared[0]} {declared[1]}";
        string validReorderedFlags = $"git submodule update --checkout --init {declared[0]} {declared[1]}";
        Should.NotThrow(() => AssertValidRootSubmoduleCommands(validCommand, "positive-control"));
        Should.NotThrow(() => AssertValidRootSubmoduleCommands(validReorderedFlags, "positive-reordered-flags"));

        string recursiveFlag = string.Concat("--", "recursive");
        string recurseSubmodulesFlag = string.Concat("--", "recurse-submodules");

        (string Command, string Context)[] unsafeCommands =
        [
            ("git submodule update", "bare-update-control"),
            ("git submodule update --init", "bare-init-control"),
            ("git submodule update --init --checkout", "missing-paths-control"),
            ($"git submodule update --init {declared[0]}", "missing-checkout-flag-control"),
            ($"git submodule update --checkout {declared[0]}", "missing-init-flag-control"),
            ("git submodule update --init references/Hexalith.NonExistent", "init-undeclared-path-control"),
            ($"git submodule update --init {declared[0]}/nested", "init-nested-path-control"),
            ("git submodule update --checkout --init references/Hexalith.NonExistent", "reordered-undeclared-path-control"),
            ($"git submodule update --init --checkout {declared[0]} --checkout", "flag-after-path-control"),
            ($"git submodule update --init --init --checkout {declared[0]}", "duplicate-flag-control"),
            ($"git submodule update --init --CHECKOUT {declared[0]}", "uppercase-flag-control"),
            ($"git submodule update --init {recursiveFlag}", "recursive-control"),
            ($"git clone {recurseSubmodulesFlag} https://git.invalid/repo.git", "recurse-submodules-control"),
            ($"git submodule update --init --remote {declared[0]}", "remote-control"),
            ($"git submodule update --init --checkout {declared[0]} references/Hexalith.UndeclaredModule", "undeclared-path-control"),
            ($"git submodule update --init --checkout {declared[0]}/nested", "nested-path-control"),
            ($"git submodule update --init --checkout {declared[0]} {declared[0]}", "duplicate-path-control"),
            ($"{validCommand}\ngit submodule update --init", "valid-plus-bare-init-control"),
        ];

        foreach ((string command, string context) in unsafeCommands)
        {
            Should.Throw<ShouldAssertException>(() => AssertValidRootSubmoduleCommands(command, context, requireCommand: false));
        }

        Should.Throw<ShouldAssertException>(() => AssertValidRootSubmoduleCommands(
            "No submodule setup instructions present.",
            "missing-command-control",
            requireCommand: true));

        Should.NotThrow(() => AssertValidRootSubmoduleCommands(
            "No submodule setup instructions present.",
            "optional-command-control",
            requireCommand: false));

        List<(string Text, bool RequireCommand, bool ExpectedPassed, string Context)> psCases =
        [
            (validCommand, true, true, "positive-control"),
            (validReorderedFlags, true, true, "positive-reordered-flags"),
            .. unsafeCommands.Select(static item => (item.Command, false, false, item.Context)),
            ("No submodule setup instructions present.", true, false, "missing-command-control"),
            ("No submodule setup instructions present.", false, true, "optional-command-control"),
        ];
        AssertPsSubmoduleHelperBatchResults(declared, psCases);
    }

    private JsonDocument InvokeBehavioralTrxHelper(
        string? trxContent,
        IReadOnlyList<string> expectedClasses,
        IReadOnlyList<string> discoveredTests,
        int runnerExitCode)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "folders-trx-gate-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDir);
        try
        {
            string trxPath = Path.Combine(tempDir, "sample.trx");
            if (trxContent is not null)
            {
                File.WriteAllText(trxPath, trxContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            string helperFullPath = RepositoryPath(HelperScriptPath);
            string payloadJson = JsonSerializer.Serialize(new
            {
                helperPath = helperFullPath,
                trxPath,
                expectedClasses,
                discoveredTests,
                runnerExitCode,
            });

            string payloadFile = Path.Combine(tempDir, "input.json");
            File.WriteAllText(payloadFile, payloadJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string script = $$"""
                $ErrorActionPreference = 'Stop'
                Set-StrictMode -Version Latest
                $inputData = Get-Content -Raw -LiteralPath '{{EscapePsSingleQuoted(payloadFile)}}' | ConvertFrom-Json
                . $inputData.helperPath
                $result = Test-BehavioralTrxGateResult `
                    -TrxPath $inputData.trxPath `
                    -ExpectedClasses @($inputData.expectedClasses) `
                    -DiscoveredTests @($inputData.discoveredTests) `
                    -DiscoveryMode 'test-case' `
                    -RunnerExitCode ([int]$inputData.runnerExitCode) `
                    -GatePrefix 'SYNTHETIC-TEST'
                $result | ConvertTo-Json -Compress
                """;

            string scriptFile = Path.Combine(tempDir, "invoke.ps1");
            File.WriteAllText(scriptFile, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return RunPowerShellJson(scriptFile);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private JsonDocument InvokeMtpDiscoveryParser(
        IReadOnlyList<string> lines,
        int exitCode,
        IReadOnlyList<string> expectedClasses)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "folders-mtp-parse-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDir);
        try
        {
            string helperFullPath = RepositoryPath(HelperScriptPath);
            string payloadFile = Path.Combine(tempDir, "input.json");
            string payloadJson = JsonSerializer.Serialize(new
            {
                helperPath = helperFullPath,
                lines,
                exitCode,
                expectedClasses,
            });
            File.WriteAllText(payloadFile, payloadJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string script = $$"""
                $ErrorActionPreference = 'Stop'
                Set-StrictMode -Version Latest
                $inputData = Get-Content -Raw -LiteralPath '{{EscapePsSingleQuoted(payloadFile)}}' | ConvertFrom-Json
                . $inputData.helperPath
                $result = Parse-MtpDiscoveredTests `
                    -CommandOutput @($inputData.lines) `
                    -CommandExitCode ([int]$inputData.exitCode) `
                    -ExpectedClasses @($inputData.expectedClasses) `
                    -GatePrefix 'SYNTHETIC-DISCOVERY'
                $result | ConvertTo-Json -Compress
                """;

            string scriptFile = Path.Combine(tempDir, "invoke.ps1");
            File.WriteAllText(scriptFile, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return RunPowerShellJson(scriptFile);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private void AssertPsSubmoduleHelperBatchResults(
        IReadOnlyList<string> declaredPaths,
        IReadOnlyList<(string Text, bool RequireCommand, bool ExpectedPassed, string Context)> cases)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "folders-submodule-ps-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDir);
        try
        {
            string helperFullPath = RepositoryPath(HelperScriptPath);
            string payloadFile = Path.Combine(tempDir, "input.json");
            string payloadJson = JsonSerializer.Serialize(new
            {
                helperPath = helperFullPath,
                declaredPaths,
                cases = cases.Select(static c => new
                {
                    text = c.Text,
                    requireCommand = c.RequireCommand,
                    context = c.Context,
                }),
            });
            File.WriteAllText(payloadFile, payloadJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string script = $$"""
                $ErrorActionPreference = 'Stop'
                Set-StrictMode -Version Latest
                $inputData = Get-Content -Raw -LiteralPath '{{EscapePsSingleQuoted(payloadFile)}}' | ConvertFrom-Json
                . $inputData.helperPath
                $declared = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
                foreach ($item in @($inputData.declaredPaths)) {
                    [void]$declared.Add([string]$item)
                }
                $outcomes = @()
                foreach ($c in @($inputData.cases)) {
                    $result = Test-RootSubmoduleCommandsInText `
                        -Text ([string]$c.text) `
                        -DeclaredSubmodulePaths $declared `
                        -RequireCommand:([bool]$c.requireCommand)
                    $outcomes += [ordered]@{
                        Context = [string]$c.context
                        Passed = [bool]$result.Passed
                        Reason = [string]$result.Reason
                    }
                }
                ConvertTo-Json -InputObject $outcomes -Compress
                """;

            string scriptFile = Path.Combine(tempDir, "invoke.ps1");
            File.WriteAllText(scriptFile, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            using JsonDocument document = RunPowerShellJson(scriptFile);
            JsonElement root = document.RootElement;
            root.ValueKind.ShouldBe(JsonValueKind.Array);
            root.GetArrayLength().ShouldBe(cases.Count);

            for (int index = 0; index < cases.Count; index++)
            {
                JsonElement outcome = root[index];
                bool actualPassed = outcome.GetProperty("Passed").GetBoolean();
                string reason = outcome.GetProperty("Reason").GetString() ?? string.Empty;
                actualPassed.ShouldBe(
                    cases[index].ExpectedPassed,
                    $"PowerShell Test-RootSubmoduleCommandsInText [{cases[index].Context}] returned Passed={actualPassed} (reason={reason}) for: {cases[index].Text}");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private JsonDocument RunPowerShellJson(string scriptFilePath)
    {
        WarmPowerShellResult result = pwsh.RunScriptFile(scriptFilePath, workingDirectory: null, environment: null);
        result.ExitCode.ShouldBe(0, $"pwsh helper invocation failed with exit code {result.ExitCode}: {result.StdErr}");
        return JsonDocument.Parse(result.StdOut.Trim());
    }

    private static string BuildTrxXml(
        IReadOnlyList<(string Id, string DisplayName, string ClassName, string MethodName, string Outcome)> tests,
        int executed,
        int passed,
        int failed,
        int notExecuted)
    {
        StringBuilder resultsBuilder = new();
        StringBuilder definitionsBuilder = new();
        foreach ((string id, string displayName, string className, string methodName, string outcome) in tests)
        {
            string escapedDisplay = System.Security.SecurityElement.Escape(displayName) ?? displayName;
            string escapedClass = System.Security.SecurityElement.Escape(className) ?? className;
            string escapedMethod = System.Security.SecurityElement.Escape(methodName) ?? methodName;

            resultsBuilder.AppendFormat(
                CultureInfo.InvariantCulture,
                "<UnitTestResult executionId=\"{0}\" testId=\"{0}\" testName=\"{1}\" outcome=\"{2}\" />",
                id,
                escapedDisplay,
                outcome);

            definitionsBuilder.AppendFormat(
                CultureInfo.InvariantCulture,
                "<UnitTest name=\"{0}\" id=\"{1}\"><TestMethod codeBase=\"Demo.Tests.dll\" className=\"{2}\" name=\"{3}\" /></UnitTest>",
                escapedDisplay,
                id,
                escapedClass,
                escapedMethod);
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            """<?xml version="1.0" encoding="utf-8"?><TestRun id="00000000-0000-0000-0000-000000000001" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>{0}</Results><TestDefinitions>{1}</TestDefinitions><ResultSummary outcome="Completed"><Counters total="{2}" executed="{3}" passed="{4}" failed="{5}" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="{6}" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" /></ResultSummary></TestRun>""",
            resultsBuilder,
            definitionsBuilder,
            tests.Count,
            executed,
            passed,
            failed,
            notExecuted);
    }

    private static string EscapePsSingleQuoted(string value)
        => value.Replace("'", "''", StringComparison.Ordinal);

    private static string ReadText(string relativePath)
        => File.ReadAllText(RepositoryPath(relativePath), Encoding.UTF8);

    private static string RepositoryPath(string relativePath)
        => Path.Combine(
            RepositoryTestPaths.FindRoot() ?? throw new DirectoryNotFoundException("Could not locate repository root."),
            relativePath);

    [GeneratedRegex(@"^\s*path\s*=\s*(?<path>.+?)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex GitmodulesPathLine();

    [GeneratedRegex(@"git\s+submodule\s+update\b[^\r\n]*--remote\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RemoteSubmoduleUpdatePattern();

    [GeneratedRegex(@"git\s+submodule\s+update\b(?<args>[^\r\n`]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RootSubmoduleUpdateCommandPattern();

    [GeneratedRegex(@"runner_classes\s*=\s*@\((?<body>[^)]*)\)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex RunnerClassesBlockPattern();

    [GeneratedRegex(@"'(?<value>Hexalith\.Folders\.[^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedSelectorPattern();
}

/// <summary>Result returned by an isolated runspace execution inside <see cref="WarmPowerShellFixture"/>.</summary>
public sealed record WarmPowerShellResult(int ExitCode, string StdOut, string StdErr);

/// <summary>
/// Keeps a single warm <c>pwsh</c> worker process alive per test class and executes each test script inside a
/// freshly created, isolated PowerShell <c>Runspace</c>, eliminating ~2.5s cold CLR/PowerShell startups per test
/// without sharing global functions, working directory, or environment mutations across tests.
/// </summary>
public sealed class WarmPowerShellFixture : IDisposable
{
    private const string WorkerScript = """
        $ErrorActionPreference = 'Stop'
        $origOut = [Console]::Out
        $origErr = [Console]::Error
        while ($null -ne ($line = [Console]::In.ReadLine())) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            $req = $line | ConvertFrom-Json
            $prevEnv = @{}
            if ($null -ne $req.env) {
                foreach ($prop in $req.env.PSObject.Properties) {
                    $prevEnv[$prop.Name] = [Environment]::GetEnvironmentVariable($prop.Name)
                    [Environment]::SetEnvironmentVariable($prop.Name, [string]$prop.Value)
                }
            }
            $iss = [System.Management.Automation.Runspaces.InitialSessionState]::CreateDefault2()
            $rs = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace($iss)
            $rs.Open()
            $ps = [System.Management.Automation.PowerShell]::Create()
            $ps.Runspace = $rs
            $stdoutLines = [System.Collections.Generic.List[string]]::new()
            $stderrLines = [System.Collections.Generic.List[string]]::new()
            $capturedOut = [System.IO.StringWriter]::new()
            $capturedErr = [System.IO.StringWriter]::new()
            $exitCode = 0
            [Console]::SetOut($capturedOut)
            [Console]::SetError($capturedErr)
            try {
                if (-not [string]::IsNullOrEmpty($req.workingDirectory)) {
                    $null = $ps.AddCommand('Set-Location').AddParameter('LiteralPath', $req.workingDirectory).Invoke()
                    $ps.Commands.Clear()
                    $ps.Streams.ClearStreams()
                }
                $null = $ps.AddScript('param($p) $global:LASTEXITCODE = 0; & $p').AddArgument($req.scriptPath)
                $results = $ps.Invoke()
                foreach ($item in $results) {
                    if ($null -ne $item) { $stdoutLines.Add($item.ToString()) }
                }
                foreach ($info in $ps.Streams.Information) {
                    if ($null -ne $info) { $stdoutLines.Add($info.ToString()) }
                }
                foreach ($warn in $ps.Streams.Warning) {
                    if ($null -ne $warn) { $stderrLines.Add($warn.ToString()) }
                }
                foreach ($err in $ps.Streams.Error) {
                    if ($null -ne $err) { $stderrLines.Add($err.ToString()) }
                }
                $rawCode = $ps.Runspace.SessionStateProxy.GetVariable('LASTEXITCODE')
                if ($null -ne $rawCode) { $exitCode = [int]$rawCode }
                if ($exitCode -eq 0 -and $ps.HadErrors) { $exitCode = 1 }
            } catch {
                $stderrLines.Add($_.ToString())
                $exitCode = 1
            } finally {
                [Console]::SetOut($origOut)
                [Console]::SetError($origErr)
                $directOut = $capturedOut.ToString()
                if (-not [string]::IsNullOrEmpty($directOut)) { $stdoutLines.Add($directOut) }
                $directErr = $capturedErr.ToString()
                if (-not [string]::IsNullOrEmpty($directErr)) { $stderrLines.Add($directErr) }
                $capturedOut.Dispose()
                $capturedErr.Dispose()
                $ps.Dispose()
                $rs.Dispose()
                foreach ($kv in $prevEnv.GetEnumerator()) {
                    [Environment]::SetEnvironmentVariable($kv.Key, $kv.Value)
                }
            }
            $resp = @{ exitCode = $exitCode; stdout = ($stdoutLines -join "`n"); stderr = ($stderrLines -join "`n") } | ConvertTo-Json -Compress
            $origOut.WriteLine($resp)
            $origOut.Flush()
        }
        """;

    private readonly Lock _gate = new();
    private string? _workerScriptPath;
    private Process? _process;

    /// <summary>Runs a PowerShell script file inside a fresh isolated runspace.</summary>
    public WarmPowerShellResult RunScriptFile(
        string scriptFilePath,
        string? workingDirectory,
        IReadOnlyDictionary<string, string>? environment)
    {
        lock (_gate)
        {
            Process process = EnsureStarted();
            string payload = JsonSerializer.Serialize(new
            {
                scriptPath = scriptFilePath,
                workingDirectory = workingDirectory ?? string.Empty,
                env = environment,
            });
            process.StandardInput.WriteLine(payload);
            process.StandardInput.Flush();

            Task<string?> readTask = process.StandardOutput.ReadLineAsync();
            if (!readTask.Wait(TimeSpan.FromSeconds(60)))
            {
                ResetWorker();
                throw new TimeoutException("Warm PowerShell worker timed out waiting for script completion.");
            }

            string? line = readTask.Result;
            if (line is null)
            {
                string err = process.StandardError.ReadToEnd();
                ResetWorker();
                throw new InvalidOperationException($"Warm PowerShell worker exited unexpectedly: {err}");
            }

            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            return new(
                root.GetProperty("exitCode").GetInt32(),
                root.GetProperty("stdout").GetString() ?? string.Empty,
                root.GetProperty("stderr").GetString() ?? string.Empty);
        }
    }

    /// <summary>Writes an inline PowerShell script to a temp file and runs it in an isolated runspace.</summary>
    public WarmPowerShellResult RunInlineScript(
        string scriptBody,
        string? workingDirectory,
        IReadOnlyDictionary<string, string>? environment)
    {
        string tempScript = Path.Combine(Path.GetTempPath(), $"hxf-pwsh-inline-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(tempScript, scriptBody, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        try
        {
            return RunScriptFile(tempScript, workingDirectory, environment);
        }
        finally
        {
            if (File.Exists(tempScript))
            {
                File.Delete(tempScript);
            }
        }
    }

    private Process EnsureStarted()
    {
        if (_process is { HasExited: false })
        {
            return _process;
        }

        ResetWorker();
        _workerScriptPath = Path.Combine(Path.GetTempPath(), $"hxf-pwsh-worker-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(_workerScriptPath, WorkerScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ProcessStartInfo start = new("pwsh")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-NoLogo");
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-File");
        start.ArgumentList.Add(_workerScriptPath);

        _process = Process.Start(start) ?? throw new InvalidOperationException("pwsh worker process could not start.");
        return _process;
    }

    private void ResetWorker()
    {
        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.StandardInput.Close();
                    if (!_process.WaitForExit(2_000))
                    {
                        _process.Kill(entireProcessTree: true);
                    }
                }
            }
            catch
            {
                // Best-effort cleanup during reset/dispose.
            }
            finally
            {
                _process.Dispose();
                _process = null;
            }
        }

        if (_workerScriptPath is not null && File.Exists(_workerScriptPath))
        {
            try
            {
                File.Delete(_workerScriptPath);
            }
            catch
            {
                // Best-effort temp cleanup.
            }

            _workerScriptPath = null;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            ResetWorker();
        }
    }
}

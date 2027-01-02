using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace Hexalith.Folders.Contracts.Tests.OpenApi;

[Collection("ParityOracleGenerator")]
public sealed class ParityOracleGeneratorTests
{
    private static readonly string _repositoryRootPath = FindRepositoryRoot();
    private static readonly string _openApiFilePath = Path.Combine(_repositoryRootPath, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml");
    private static readonly string _oracleFilePath = Path.Combine(_repositoryRootPath, "tests", "fixtures", "parity-contract.yaml");
    private static readonly string _schemaFilePath = Path.Combine(_repositoryRootPath, "tests", "fixtures", "parity-contract.schema.json");
    private static readonly string _previousSpineFilePath = Path.Combine(_repositoryRootPath, "tests", "fixtures", "previous-spine.yaml");
    private static readonly string _generatorProjectPath = Path.Combine(_repositoryRootPath, "tests", "tools", "parity-oracle-generator", "Hexalith.Folders.ParityOracleGenerator.csproj");
    private static readonly string _buildConfiguration = typeof(ParityOracleGeneratorTests).Assembly
        .GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly does not declare its build configuration.");

    [Fact]
    public void GeneratedParityOracleContainsEveryCurrentOperationExactlyOnce()
    {
        string[] openApiOperations = LoadOperationIds(_openApiFilePath);
        YamlMappingNode[] rows = LoadRows(_oracleFilePath);

        rows.Select(row => RequiredScalar(row, "operation_id")).Order(StringComparer.Ordinal).ToArray().ShouldBe(openApiOperations);
        rows.Select(row => RequiredScalar(row, "operation_id")).Distinct(StringComparer.Ordinal).Count().ShouldBe(rows.Length);
    }

    [Fact]
    public void GeneratedParityRowsValidateAgainstSeedSchemaEnumsAndRequiredColumns()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(_schemaFilePath));
        YamlMappingNode[] rows = LoadRows(_oracleFilePath);

        string[] rootRequired = ReadRequired(schema.RootElement).ToArray();
        string[] transportRequired = ReadRequired(schema.RootElement.GetProperty("properties").GetProperty("transport_parity")).ToArray();
        string[] behavioralRequired = ReadRequired(schema.RootElement.GetProperty("properties").GetProperty("behavioral_parity")).ToArray();
        string[] outcomeRequired = ReadRequired(schema.RootElement.GetProperty("properties").GetProperty("outcome_mapping").GetProperty("items")).ToArray();
        Dictionary<string, HashSet<string>> enums = LoadSchemaEnums(schema.RootElement);
        HashSet<int> cliExitCodes = ReadIntEnum(schema.RootElement.GetProperty("$defs").GetProperty("cli_exit_code"));
        Regex auditKeyPattern = new("^[a-z][a-z0-9_]*$");
        Regex correlationPattern = new(@"^(headers|problem|result|metadata)\.[A-Za-z0-9_.-]+$");
        Regex operationIdPattern = new("^[A-Z][A-Za-z0-9]*$");

        foreach (YamlMappingNode row in rows)
        {
            AssertRequired(row, rootRequired);
            string operationId = RequiredScalar(row, "operation_id");
            operationIdPattern.IsMatch(operationId).ShouldBeTrue($"operation_id '{operationId}' must match shape regex");

            RequiredSequence(row, "adapter_expectations").Children
                .Select(item => item.ShouldBeOfType<YamlScalarNode>().Value ?? string.Empty)
                .ShouldAllBe(adapter => enums["adapter_name"].Contains(adapter));

            enums["operation_family"].ShouldContain(RequiredScalar(row, "operation_family"));
            enums["read_consistency_class"].ShouldContain(RequiredScalar(row, "read_consistency_class"));

            YamlMappingNode transport = RequiredMapping(row, "transport_parity");
            AssertRequired(transport, transportRequired);
            enums["auth_outcome_class"].ShouldContain(RequiredScalar(transport, "auth_outcome_class"));
            enums["idempotency_key_rule"].ShouldContain(RequiredScalar(transport, "idempotency_key_rule"));
            RequiredSequence(transport, "error_code_set").Children
                .Select(item => item.ShouldBeOfType<YamlScalarNode>().Value ?? string.Empty)
                .ShouldAllBe(category => enums["canonical_error_category"].Contains(category));
            RequiredSequence(transport, "audit_metadata_keys").Children
                .Select(item => item.ShouldBeOfType<YamlScalarNode>().Value ?? string.Empty)
                .ShouldAllBe(key => auditKeyPattern.IsMatch(key));
            correlationPattern.IsMatch(RequiredScalar(transport, "correlation_field_path")).ShouldBeTrue();

            YamlMappingNode behavioral = RequiredMapping(row, "behavioral_parity");
            AssertRequired(behavioral, behavioralRequired);
            enums["pre_sdk_error_class"].ShouldContain(RequiredScalar(behavioral, "pre_sdk_error_class"));
            enums["idempotency_key_sourcing"].ShouldContain(RequiredScalar(behavioral, "idempotency_key_sourcing"));
            enums["correlation_id_sourcing"].ShouldContain(RequiredScalar(behavioral, "correlation_id_sourcing"));
            enums["task_id_sourcing"].ShouldContain(RequiredScalar(behavioral, "task_id_sourcing"));
            enums["credential_sourcing"].ShouldContain(RequiredScalar(behavioral, "credential_sourcing"));
            enums["mcp_failure_kind"].ShouldContain(RequiredScalar(behavioral, "mcp_failure_kind"));
            cliExitCodes.ShouldContain(int.Parse(RequiredScalar(behavioral, "cli_exit_code")));

            YamlSequenceNode outcomeMapping = RequiredSequence(row, "outcome_mapping");
            outcomeMapping.Children.Count.ShouldBeGreaterThan(0);
            foreach (YamlMappingNode mapping in outcomeMapping.Children.Cast<YamlMappingNode>())
            {
                AssertRequired(mapping, outcomeRequired);
                enums["canonical_error_category"].ShouldContain(RequiredScalar(mapping, "canonical_error_category"));
                enums["mcp_failure_kind"].ShouldContain(RequiredScalar(mapping, "mcp_failure_kind"));
                enums["pre_sdk_error_class"].ShouldContain(RequiredScalar(mapping, "pre_sdk_error_class"));
                cliExitCodes.ShouldContain(int.Parse(RequiredScalar(mapping, "cli_exit_code")));
            }
        }
    }

    [Fact]
    public void GeneratedParityRowsClassifyMutatingAndNonMutatingIdempotencyRules()
    {
        YamlMappingNode[] rows = LoadRows(_oracleFilePath);

        foreach (YamlMappingNode row in rows)
        {
            string family = RequiredScalar(row, "operation_family");
            string readConsistency = RequiredScalar(row, "read_consistency_class");
            string idempotencyRule = RequiredScalar(RequiredMapping(row, "transport_parity"), "idempotency_key_rule");
            YamlMappingNode contract = RequiredMapping(row, "idempotency_contract");

            if (family == "mutating_command")
            {
                readConsistency.ShouldBe("not_applicable");
                idempotencyRule.ShouldBeOneOf("required_for_mutating_command", "required_with_operation_id");
                RequiredScalar(contract, "retention_tier").ShouldBeOneOf("mutation", "commit");
                RequiredScalar(contract, "newKey").ShouldBe("execute_once");
                RequiredScalar(contract, "liveEquivalent").ShouldBe("replay_same_logical_result");
                RequiredScalar(contract, "liveDifferent").ShouldBe("idempotency_conflict");
                RequiredScalar(contract, "expiredEquivalent").ShouldBe("idempotency_key_expired");
                RequiredScalar(contract, "expiredDifferent").ShouldBe("idempotency_key_expired");
                RequiredScalar(contract, "read_key").ShouldBe("not_applicable");
            }
            else
            {
                readConsistency.ShouldNotBe("not_applicable");
                idempotencyRule.ShouldBe("not_accepted_for_non_mutating_operation");
                RequiredScalar(contract, "retention_tier").ShouldBe("not_applicable");
                RequiredScalar(contract, "read_key").ShouldBe("idempotency_key_not_allowed");
            }
        }
    }

    [Theory]
    [InlineData("        newKey: execute_once", "        newKey: omitted", "five-cell idempotency behavior matrix")]
    [InlineData("      x-hexalith-idempotency-ttl-tier: mutation", "      x-hexalith-idempotency-ttl-tier: omitted", "fixed idempotency retention tier")]
    [InlineData("      x-hexalith-read-idempotency-key: idempotency_key_not_allowed", "      x-hexalith-read-idempotency-key: omitted", "canonical read-key rejection")]
    public void GeneratorFailsClosedWhenIdempotencyMatrixMetadataDrifts(string before, string after, string expected)
    {
        string temp = NewTempDirectory("hexalith-parity-idempotency-matrix");
        string mutatedContract = Path.Combine(temp, "hexalith.folders.v2.yaml");
        string contract = NormalizeLineEndings(File.ReadAllText(_openApiFilePath));
        contract.ShouldContain(before, Case.Sensitive);
        File.WriteAllText(mutatedContract, contract.Replace(before, after, StringComparison.Ordinal), new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(mutatedContract, Path.Combine(temp, "parity-contract.yaml"));

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain(expected, Case.Insensitive);
    }

    [Theory]
    [InlineData("required", "false")]
    [InlineData("in", "query")]
    [InlineData("name", "Other-Key")]
    public void GeneratorRejectsMutationsWithoutARequiredWireIdempotencyHeader(string field, string value)
    {
        string directory = NewTempDirectory("hexalith-parity-wire-key");
        YamlMappingNode root = LoadYamlMapping(_openApiFilePath);
        YamlMappingNode parameter = RequiredMapping(RequiredMapping(root, "components"), "parameters")
            .Children[new YamlScalarNode("IdempotencyKey")].ShouldBeOfType<YamlMappingNode>();
        parameter.Children[new YamlScalarNode(field)] = new YamlScalarNode(value);
        string contract = Path.Combine(directory, "candidate.yaml");
        using (StreamWriter writer = new(contract, false, new UTF8Encoding(false)))
        {
            new YamlStream(new YamlDocument(root)).Save(writer, false);
        }

        AssertGeneratorRejectsWithoutWriting(contract, directory, "lacks required idempotency metadata");
    }

    [Fact]
    public void GeneratorRejectsAReadThatDeclaresAnOptionalIdempotencyHeader()
    {
        string directory = NewTempDirectory("hexalith-parity-read-wire-key");
        string contract = WriteMutatedContract(directory, operation =>
        {
            RequiredSequence(operation, "parameters").Add(new YamlMappingNode
            {
                { "name", "idempotency-key" },
                { "in", "header" },
                { "required", "false" },
                { "schema", new YamlMappingNode { { "type", "string" } } },
            });
        }, readOperation: true);

        AssertGeneratorRejectsWithoutWriting(contract, directory, "accepts idempotency metadata");
    }

    [Theory]
    [InlineData("      x-hexalith-idempotency-ttl-tier: commit\n", "      x-hexalith-idempotency-ttl-tier: mutation\n", "CommitWorkspace")]
    [InlineData("      - archive_reason_code\n      - folder_id\n", "      - folder_id\n", "ArchiveFolder")]
    public void GeneratorRejectsWellFormedIdempotencyDriftAgainstPreviousSpine(string before, string after, string operationId)
    {
        string directory = NewTempDirectory("hexalith-parity-idempotency-baseline");
        string candidate = Path.Combine(directory, "candidate.yaml");
        string output = Path.Combine(directory, "parity.yaml");
        string source = NormalizeLineEndings(File.ReadAllText(_openApiFilePath));
        source.ShouldContain(before);
        File.WriteAllText(candidate, source.Replace(before, after, StringComparison.Ordinal), new UTF8Encoding(false));
        File.WriteAllText(output, "unchanged oracle sentinel");

        GeneratorResult result = RunGeneratorDetailed(candidate, output);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain($"previous-spine-drift: idempotency contract fingerprint is missing or changed for '{operationId}'.");
        File.ReadAllText(output).ShouldBe("unchanged oracle sentinel");
    }

    [Fact]
    public void GeneratedOutcomeMappingPopulatesEveryDeclaredErrorCategory()
    {
        YamlMappingNode[] rows = LoadRows(_oracleFilePath);

        foreach (YamlMappingNode row in rows)
        {
            HashSet<string> errorCategories = RequiredSequence(RequiredMapping(row, "transport_parity"), "error_code_set")
                .Children
                .Select(item => item.ShouldBeOfType<YamlScalarNode>().Value ?? string.Empty)
                .ToHashSet(StringComparer.Ordinal);

            HashSet<string> outcomeCategories = RequiredSequence(row, "outcome_mapping")
                .Children
                .Cast<YamlMappingNode>()
                .Select(mapping => RequiredScalar(mapping, "canonical_error_category"))
                .ToHashSet(StringComparer.Ordinal);

            outcomeCategories.ShouldBe(errorCategories);
        }
    }

    [Fact]
    public void GeneratorOutputIsByteStableAndMetadataOnly()
    {
        string temp = NewTempDirectory("hexalith-parity");
        string first = Path.Combine(temp, "first.yaml");
        string second = Path.Combine(temp, "second.yaml");

        RunGenerator(_openApiFilePath, first).ShouldBe(0);
        RunGenerator(_openApiFilePath, second).ShouldBe(0);
        File.ReadAllBytes(second).ShouldBe(File.ReadAllBytes(first));

        string output = File.ReadAllText(first);
        AssertNoLeakage(output);

        // Committed parity-contract.yaml must match what the generator produces today. Normalize
        // line endings on both sides so a Windows checkout with git autocrlf=true (which rewrites
        // the committed LF to CRLF on disk) does not break this assertion; the contract is "the
        // generator output text is byte-stable", not "git's on-disk encoding is byte-stable".
        string committed = NormalizeLineEndings(File.ReadAllText(_oracleFilePath));
        string generated = NormalizeLineEndings(File.ReadAllText(first));
        committed.ShouldBe(generated, "Committed parity-contract.yaml is out of sync with generator output. Regenerate the oracle via `dotnet run --project tests/tools/parity-oracle-generator`.");
    }

    [Fact]
    public void ProvenanceReportsExactInputBytesAlongsideNormalizedHashes()
    {
        string temp = NewTempDirectory("hexalith-parity-provenance");
        string contract = Path.Combine(temp, "contract.yaml");
        string schema = Path.Combine(temp, "schema.json");
        string output = Path.Combine(temp, "parity.yaml");

        File.WriteAllText(contract, NormalizeLineEndings(File.ReadAllText(_openApiFilePath)), new UTF8Encoding(false));
        File.WriteAllText(schema, NormalizeLineEndings(File.ReadAllText(_schemaFilePath)), new UTF8Encoding(false));
        GeneratorResult plain = RunGeneratorDetailed(contract, output, schemaPath: schema);
        plain.ExitCode.ShouldBe(0, customMessage: plain.Output + plain.Error);
        string[] plainHeaders = File.ReadAllLines(output);
        string plainContractHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(contract)));
        string plainSchemaHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(schema)));

        File.WriteAllText(contract, File.ReadAllText(contract).Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(false));
        File.WriteAllText(schema, File.ReadAllText(schema), new UTF8Encoding(true));
        GeneratorResult rewritten = RunGeneratorDetailed(contract, output, schemaPath: schema);
        rewritten.ExitCode.ShouldBe(0, customMessage: rewritten.Output + rewritten.Error);
        string[] rewrittenHeaders = File.ReadAllLines(output);
        string rawContractHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(contract)));
        string rawSchemaHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(schema)));

        plainHeaders.ShouldContain($"# contract_spine_raw_sha256: {plainContractHash}");
        plainHeaders.ShouldContain($"# parity_schema_raw_sha256: {plainSchemaHash}");
        rewrittenHeaders.ShouldContain($"# contract_spine_sha256: {plainContractHash}");
        rewrittenHeaders.ShouldContain($"# parity_schema_sha256: {plainSchemaHash}");
        rewrittenHeaders.ShouldContain($"# contract_spine_raw_sha256: {rawContractHash}");
        rewrittenHeaders.ShouldContain($"# parity_schema_raw_sha256: {rawSchemaHash}");
        rawContractHash.ShouldNotBe(plainContractHash);
        rawSchemaHash.ShouldNotBe(plainSchemaHash);
    }

    [Fact]
    public void ProvenancePreservesBomAwareSchemaDecoding()
    {
        string temp = NewTempDirectory("hexalith-parity-encoded-schema");
        string schema = Path.Combine(temp, "schema.json");
        string output = Path.Combine(temp, "parity.yaml");
        File.WriteAllText(schema, File.ReadAllText(_schemaFilePath), Encoding.Unicode);

        GeneratorResult result = RunGeneratorDetailed(_openApiFilePath, output, schemaPath: schema);

        result.ExitCode.ShouldBe(0, customMessage: result.Output + result.Error);
        string rawHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(schema)));
        File.ReadLines(output).ShouldContain($"# parity_schema_raw_sha256: {rawHash}");
    }

    [Fact]
    public void GeneratorFailsClosedWhenMutatingIdempotencyMetadataIsMissing()
    {
        string temp = NewTempDirectory("hexalith-parity-negative");
        string mutatedContract = Path.Combine(temp, "hexalith.folders.v2.yaml");
        string contract = File.ReadAllText(_openApiFilePath);
        File.WriteAllText(mutatedContract, contract.Replace("x-hexalith-idempotency-equivalence:", "x-disabled-idempotency-equivalence:", StringComparison.Ordinal), Encoding.UTF8);

        GeneratorResult result = RunGeneratorDetailed(mutatedContract, Path.Combine(temp, "parity-contract.yaml"));

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("prerequisite-drift", Case.Insensitive);
    }

    [Fact]
    public void GeneratorFailsClosedForDuplicateIdempotencyFields()
    {
        string temp = NewTempDirectory("hexalith-parity-duplicate");
        string mutatedContract = Path.Combine(temp, "hexalith.folders.v2.yaml");
        string contract = NormalizeLineEndings(File.ReadAllText(_openApiFilePath));
        string before = "      - parent_folder_id\n      - request_schema_version";
        string after = "      - parent_folder_id\n      - parent_folder_id\n      - request_schema_version";
        int firstIndex = contract.IndexOf(before, StringComparison.Ordinal);
        firstIndex.ShouldBeGreaterThanOrEqualTo(0, customMessage: "Test fixture anchor not found in OpenAPI; adjust the anchor.");
        contract.IndexOf(before, firstIndex + 1, StringComparison.Ordinal).ShouldBe(-1, "Test fixture anchor matches more than one operation; adjust the anchor so the mutation is targeted.");
        string mutated = contract.Replace(before, after, StringComparison.Ordinal);
        File.WriteAllText(mutatedContract, mutated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        GeneratorResult result = RunGeneratorDetailed(mutatedContract, Path.Combine(temp, "parity-contract.yaml"));

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("duplicate idempotency fields", Case.Insensitive);
    }

    [Fact]
    public void GeneratorFailsClosedForNonScalarResponseKeys()
    {
        string temp = NewTempDirectory("hexalith-parity-response-nonscalar");
        string mutatedContract = Path.Combine(temp, "hexalith.folders.v2.yaml");
        string contract = NormalizeLineEndings(File.ReadAllText(_openApiFilePath));
        const string before = "        '202':\n          $ref: '#/components/responses/AcceptedCommand'";
        const string after = "        ? [202]\n        :\n          $ref: '#/components/responses/AcceptedCommand'";
        contract.ShouldContain(before, Case.Sensitive);
        File.WriteAllText(mutatedContract, contract.Replace(before, after, StringComparison.Ordinal), new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(mutatedContract, Path.Combine(temp, "parity-contract.yaml"));

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("non-scalar or empty OpenAPI response key", Case.Insensitive);
    }

    [Fact]
    public void GeneratorFailsClosedForMalformedScalarResponseKeys()
    {
        string temp = NewTempDirectory("hexalith-parity-response-malformed");
        string mutatedContract = Path.Combine(temp, "hexalith.folders.v2.yaml");
        string contract = NormalizeLineEndings(File.ReadAllText(_openApiFilePath));
        const string before = "        '202':\n          $ref: '#/components/responses/AcceptedCommand'";
        const string after = "        2O2:\n          $ref: '#/components/responses/AcceptedCommand'";
        contract.ShouldContain(before, Case.Sensitive);
        File.WriteAllText(mutatedContract, contract.Replace(before, after, StringComparison.Ordinal), new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(mutatedContract, Path.Combine(temp, "parity-contract.yaml"));

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("malformed OpenAPI response key", Case.Insensitive);
    }

    [Fact]
    public void GeneratorValidatesRenderedRowsAgainstNestedSchemaTypes()
    {
        string temp = NewTempDirectory("hexalith-parity-schema-type");
        string mutatedSchema = Path.Combine(temp, "parity-contract.schema.json");
        string schema = File.ReadAllText(_schemaFilePath);
        const string before = "\"cli_exit_code\": {\n          \"$ref\": \"#/$defs/cli_exit_code\"";
        const string after = "\"cli_exit_code\": {\n          \"type\": \"boolean\"";
        schema.ShouldContain(before, Case.Sensitive);
        File.WriteAllText(mutatedSchema, schema.Replace(before, after, StringComparison.Ordinal), new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(
            _openApiFilePath,
            Path.Combine(temp, "parity-contract.yaml"),
            schemaPath: mutatedSchema);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("parity-schema-drift", Case.Insensitive);
    }

    [Fact]
    public void GeneratorValidatesEveryRequiredSchemaProperty()
    {
        string temp = NewTempDirectory("hexalith-parity-schema-required");
        string mutatedSchema = Path.Combine(temp, "parity-contract.schema.json");
        string schema = File.ReadAllText(_schemaFilePath);
        const string before = "\"operation_id\",\n    \"operation_family\",";
        const string after = "\"operation_id\",\n    \"schema_probe\",\n    \"operation_family\",";
        schema.ShouldContain(before, Case.Sensitive);
        File.WriteAllText(mutatedSchema, schema.Replace(before, after, StringComparison.Ordinal), new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(
            _openApiFilePath,
            Path.Combine(temp, "parity-contract.yaml"),
            schemaPath: mutatedSchema);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("missing required property 'schema_probe'", Case.Insensitive);
    }

    [Fact]
    public void GeneratorFailsClosedForRemovedPreviousSpineOperationWithoutDeprecation()
    {
        string temp = NewTempDirectory("hexalith-parity-removed");
        string previousSpine = Path.Combine(temp, "previous-spine.yaml");
        File.WriteAllText(previousSpine, """
version: test
operations:
  - operation_id: RemovedSyntheticOperation
    method: get
    path: /api/v1/synthetic/removed
""", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        GeneratorResult result = RunGeneratorDetailed(_openApiFilePath, Path.Combine(temp, "parity-contract.yaml"), previousSpine);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("removed without approved deprecation", Case.Insensitive);
    }

    [Fact]
    public void GeneratorFailsClosedForEmptyBaselineWithoutOverride()
    {
        string temp = NewTempDirectory("hexalith-parity-empty-baseline");
        string previousSpine = Path.Combine(temp, "previous-spine.yaml");
        File.WriteAllText(previousSpine, "version: synthetic\noperations: []\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        GeneratorResult result = RunGeneratorDetailed(_openApiFilePath, Path.Combine(temp, "parity-contract.yaml"), previousSpine);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("empty operations", Case.Insensitive);
    }

    [Fact]
    public void BaselineInitializationRejectsDuplicateOperationIdsBeforeReplacingOutput()
    {
        string temp = NewTempDirectory("hexalith-parity-baseline-duplicate");
        string mutatedContract = Path.Combine(temp, "candidate.yaml");
        string baselineOutput = Path.Combine(temp, "previous-spine.yaml");
        string contract = File.ReadAllText(_openApiFilePath);
        contract.ShouldContain("operationId: BindRepository", Case.Sensitive);
        File.WriteAllText(mutatedContract,
            contract.Replace("operationId: BindRepository", "operationId: CreateRepositoryBackedFolder", StringComparison.Ordinal),
            new UTF8Encoding(false));
        File.WriteAllText(baselineOutput, "unchanged baseline sentinel", new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(mutatedContract, Path.Combine(temp, "parity-contract.yaml"),
            previousSpinePath: baselineOutput, initializeBaseline: true, forceBaselineOverwrite: true);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("duplicate", Case.Insensitive);
        File.ReadAllText(baselineOutput).ShouldBe("unchanged baseline sentinel");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BaselineInitializationRequiresExplicitForceToReplaceExistingOutput(bool existing, bool force)
    {
        string temp = NewTempDirectory("hexalith-parity-baseline-force");
        string baseline = Path.Combine(temp, "previous-spine.yaml");
        string oracle = Path.Combine(temp, "parity-contract.yaml");
        if (existing)
        {
            File.WriteAllText(baseline, "unchanged baseline sentinel", new UTF8Encoding(false));
        }

        GeneratorResult result = RunGeneratorDetailed(_openApiFilePath, oracle,
            previousSpinePath: baseline, initializeBaseline: true, forceBaselineOverwrite: force);

        if (existing && !force)
        {
            result.ExitCode.ShouldNotBe(0);
            (result.Output + result.Error).ShouldContain("--force-baseline-overwrite", Case.Sensitive);
            File.ReadAllText(baseline).ShouldBe("unchanged baseline sentinel");
        }
        else
        {
            result.ExitCode.ShouldBe(0, customMessage: result.Output + result.Error);
            File.ReadAllBytes(baseline).ShouldBe(File.ReadAllBytes(_previousSpineFilePath));
        }

        File.Exists(oracle).ShouldBeFalse();
    }

    [Fact]
    public void GeneratorAcceptsOptionPrefixedPathBeforeTerminalSentinel()
    {
        string temp = NewTempDirectory("hexalith-parity-end-of-options");

        GeneratorResult result = RunGeneratorArguments(
            ["--repository-root", _repositoryRootPath, "--output=--oracle.yaml", "--"],
            temp);

        result.ExitCode.ShouldBe(0, customMessage: result.Output + result.Error);
        File.Exists(Path.Combine(temp, "--oracle.yaml")).ShouldBeTrue();
    }

    [Fact]
    public void GeneratorRejectsOperandsAfterEndOfOptionsWithoutWritingOutput()
    {
        string output = Path.Combine(NewTempDirectory("hexalith-parity-positional-argument"), "parity.yaml");

        GeneratorResult result = RunGeneratorArguments(
            ["--repository-root", _repositoryRootPath, "--output", output, "--", "--allow-empty-baseline"]);

        result.ExitCode.ShouldNotBe(0);
        result.Error.ShouldContain("Positional arguments after '--' are not supported.");
        File.Exists(output).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratorRejectsUnknownOptionsWithoutWritingOutput(bool inlineValue)
    {
        string output = Path.Combine(NewTempDirectory("hexalith-parity-unknown-option"), "parity.yaml");
        List<string> arguments = ["--repository-root", _repositoryRootPath, "--output", output];
        arguments.AddRange(inlineValue ? ["--ouptut=ignored", "--"] : ["--ouptut", "ignored", "--"]);

        GeneratorResult result = RunGeneratorArguments(arguments);

        result.ExitCode.ShouldNotBe(0);
        result.Error.ShouldContain("Unknown argument '--ouptut'.");
        File.Exists(output).ShouldBeFalse();
    }

    [Fact]
    public void BaselineOverwriteFlagRequiresInitialization()
    {
        string output = Path.Combine(NewTempDirectory("hexalith-parity-force-without-init"), "parity.yaml");

        GeneratorResult result = RunGeneratorDetailed(_openApiFilePath, output, forceBaselineOverwrite: true);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("--force-baseline-overwrite requires --initialize-baseline", Case.Sensitive);
        File.Exists(output).ShouldBeFalse();
    }

    [Theory]
    [InlineData("folder_id", "duplicate x-hexalith-audit-metadata-keys")]
    [InlineData("Folder_id", "violates pattern")]
    public void GeneratorRejectsDuplicateOrNonCanonicalAuditKeys(string name, string diagnostic)
    {
        string temp = NewTempDirectory("hexalith-parity-audit-keys");
        string contract = WriteMutatedContract(temp, operation =>
        {
            RequiredSequence(operation, "x-hexalith-audit-metadata-keys").Add(
                new YamlMappingNode { { "name", name } });
        });

        AssertGeneratorRejectsWithoutWriting(contract, temp, diagnostic);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-taskId")]
    [InlineData("_taskId")]
    [InlineData("1taskId")]
    [InlineData("task.id")]
    [InlineData("task id")]
    [InlineData("tâskId")]
    [InlineData("taskId\n")]
    public void GeneratorRejectsParameterNamesThatCannotBeSafelyNormalized(string name)
    {
        string temp = NewTempDirectory("hexalith-parity-parameter-name");
        string contract = WriteMutatedContract(temp, operation =>
        {
            RequiredSequence(operation, "parameters").Add(
                new YamlMappingNode { { "name", name }, { "in", "header" } });
        });

        AssertGeneratorRejectsWithoutWriting(contract, temp, "parameter name");
    }

    [Theory]
    [InlineData("-invalid")]
    [InlineData("1invalid")]
    [InlineData("")]
    public void GeneratorRejectsMalformedReferencedParameterNames(string name)
    {
        string temp = NewTempDirectory("hexalith-parity-referenced-parameter");
        YamlMappingNode root = LoadYamlMapping(_openApiFilePath);
        YamlMappingNode parameter = RequiredMapping(RequiredMapping(root, "components"), "parameters")
            .Children[new YamlScalarNode("IdempotencyKey")].ShouldBeOfType<YamlMappingNode>();
        parameter.Children[new YamlScalarNode("name")] = new YamlScalarNode(name);
        string contract = Path.Combine(temp, "candidate.yaml");
        using (StreamWriter writer = new(contract, false, new UTF8Encoding(false)))
        {
            new YamlStream(new YamlDocument(root)).Save(writer, false);
        }

        AssertGeneratorRejectsWithoutWriting(contract, temp, "#/components/parameters/IdempotencyKey");
    }

    [Fact]
    public void GeneratorRejectsAuditKeyLineBreaksBeforeForcedBaselineReplacement()
    {
        string temp = NewTempDirectory("hexalith-parity-audit-baseline");
        string contract = WriteMutatedContract(temp, operation =>
        {
            RequiredSequence(operation, "x-hexalith-audit-metadata-keys").Add(
                new YamlMappingNode { { "name", "folder_id\n" } });
        });
        string baseline = Path.Combine(temp, "previous-spine.yaml");
        File.WriteAllText(baseline, "unchanged baseline sentinel");

        GeneratorResult result = RunGeneratorDetailed(contract, Path.Combine(temp, "parity.yaml"),
            previousSpinePath: baseline, initializeBaseline: true, forceBaselineOverwrite: true);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("audit metadata key", Case.Sensitive);
        File.ReadAllText(baseline).ShouldBe("unchanged baseline sentinel");
    }

    [Theory]
    [InlineData("eventually_consistent")]
    [InlineData("null")]
    [InlineData("class: eventually_consistent")]
    [InlineData("class: eventually_consistent\nfreshnessBehavior: bounded\nextra: ignored")]
    [InlineData("class: unknown\nfreshnessBehavior: bounded")]
    [InlineData("class: ''\nfreshnessBehavior: bounded")]
    [InlineData("class: [eventually_consistent]\nfreshnessBehavior: bounded")]
    [InlineData("class: eventually_consistent\nfreshnessBehavior: {}")]
    [InlineData("class: eventually_consistent\nfreshnessBehavior: ''")]
    [InlineData("class: eventually_consistent\nfreshnessBehavior: null")]
    [InlineData("class: eventually_consistent\nfreshnessBehavior: NULL")]
    [InlineData("class: eventually_consistent\nfreshnessBehavior: ~")]
    [InlineData("class: eventually_consistent\nfreshnessBehavior: !!null 'null'")]
    public void GeneratorReportsPrerequisiteDriftForMalformedReadConsistency(string metadata)
    {
        string temp = NewTempDirectory("hexalith-parity-read-consistency");
        YamlStream yaml = new();
        yaml.Load(new StringReader(metadata));
        string contract = WriteMutatedContract(temp,
            operation => operation.Children[new YamlScalarNode("x-hexalith-read-consistency")] = yaml.Documents[0].RootNode,
            readOperation: true);

        AssertGeneratorRejectsWithoutWriting(contract, temp, "x-hexalith-read-consistency");
    }

    [Theory]
    [InlineData("'null'")]
    [InlineData("\"line one\\nline two\"")]
    public void GeneratorAcceptsValidFreshnessStrings(string scalar)
    {
        string temp = NewTempDirectory("hexalith-parity-freshness-string");
        YamlStream yaml = new();
        yaml.Load(new StringReader(scalar));
        string contract = WriteMutatedContract(temp, operation =>
            RequiredMapping(operation, "x-hexalith-read-consistency").Children[new YamlScalarNode("freshnessBehavior")] = yaml.Documents[0].RootNode,
            readOperation: true);

        GeneratorResult result = RunGeneratorDetailed(contract, Path.Combine(temp, "parity.yaml"));

        result.ExitCode.ShouldBe(0, customMessage: result.Output + result.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratorRejectsApprovalSourcesThroughFileOrDirectorySymlinks(bool directoryLink)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unprivileged symbolic-link fixtures run on Unix.");
        string temp = NewTempDirectory("hexalith-parity-approval-link");
        string repository = CreateApprovalRepository(temp);
        string outside = Path.Combine(temp, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "approval.md"), "synthetic approval");
        string source;
        if (directoryLink)
        {
            Directory.CreateSymbolicLink(Path.Combine(repository, "linked"), outside);
            source = "linked/approval.md";
        }
        else
        {
            File.CreateSymbolicLink(Path.Combine(repository, "linked.md"), Path.Combine(outside, "approval.md"));
            source = "linked.md";
        }

        GeneratorResult result = RunGeneratorWithApprovalSource(temp, repository, source);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("approval_source must not traverse symbolic links", Case.Sensitive);
        File.Exists(Path.Combine(temp, "parity.yaml")).ShouldBeFalse();
    }

    [Fact]
    public void GeneratorRejectsApprovalSymlinksBeforeCollapsingParentSegments()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unprivileged symbolic-link fixtures run on Unix.");
        string temp = NewTempDirectory("hexalith-parity-approval-parent-link");
        string repository = CreateApprovalRepository(temp);
        string outside = Path.Combine(temp, "outside");
        Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(Path.Combine(repository, "linked"), outside);
        File.WriteAllText(Path.Combine(repository, "approval.md"), "synthetic inside approval");
        File.WriteAllText(Path.Combine(temp, "approval.md"), "synthetic outside approval");

        GeneratorResult result = RunGeneratorWithApprovalSource(temp, repository, "linked/../approval.md");

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("approval_source must not traverse symbolic links", Case.Sensitive);
        File.Exists(Path.Combine(temp, "parity.yaml")).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForcedBaselineInitializationRejectsLinkedOutputWithoutChangingCandidate(bool directoryLink)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unprivileged symbolic-link fixtures run on Unix.");
        string temp = NewTempDirectory("hexalith-parity-baseline-linked-output");
        string candidate = Path.Combine(temp, "candidate.yaml");
        byte[] original = File.ReadAllBytes(_openApiFilePath);
        File.WriteAllBytes(candidate, original);
        string baseline;
        if (directoryLink)
        {
            Directory.CreateSymbolicLink(Path.Combine(temp, "linked"), temp);
            baseline = Path.Combine(temp, "linked", "candidate.yaml");
        }
        else
        {
            baseline = Path.Combine(temp, "baseline.yaml");
            File.CreateSymbolicLink(baseline, candidate);
        }

        GeneratorResult result = RunGeneratorDetailed(candidate, Path.Combine(temp, "parity.yaml"),
            previousSpinePath: baseline, initializeBaseline: true, forceBaselineOverwrite: true);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("baseline output must not traverse symbolic links", Case.Sensitive);
        File.ReadAllBytes(candidate).ShouldBe(original);
        File.Exists(Path.Combine(temp, "parity.yaml")).ShouldBeFalse();
    }

    [Fact]
    public void GeneratorUsesPlatformPathComparisonForApprovalSourceContainment()
    {
        string temp = NewTempDirectory("hexalith-parity-approval-case");
        string repository = CreateApprovalRepository(temp);
        string otherCase = Path.Combine(temp, "REPO");
        Directory.CreateDirectory(otherCase);
        File.WriteAllText(Path.Combine(otherCase, "approval.md"), "synthetic approval");

        GeneratorResult result = RunGeneratorWithApprovalSource(temp, repository, "../REPO/approval.md");

        if (OperatingSystem.IsWindows())
        {
            result.ExitCode.ShouldBe(0, customMessage: result.Output + result.Error);
        }
        else
        {
            result.ExitCode.ShouldNotBe(0);
            (result.Output + result.Error).ShouldContain("approval_source escapes the repository root", Case.Sensitive);
            File.Exists(Path.Combine(temp, "parity.yaml")).ShouldBeFalse();
        }
    }

    [Fact]
    public void GeneratorAcceptsOrdinaryRepositoryRelativeApprovalSource()
    {
        string temp = NewTempDirectory("hexalith-parity-approval-contained");
        string repository = CreateApprovalRepository(temp);
        File.WriteAllText(Path.Combine(repository, "approval.md"), "synthetic approval");

        GeneratorResult result = RunGeneratorWithApprovalSource(temp, repository, "approval.md");

        result.ExitCode.ShouldBe(0, customMessage: result.Output + result.Error);
    }

    [Fact]
    public void GeneratorRejectsBaselineOperationAbsentFromHistoricalV1()
    {
        string temp = NewTempDirectory("hexalith-parity-absent-v1");
        string mutatedContract = Path.Combine(temp, "candidate.yaml");
        string mutatedBaseline = Path.Combine(temp, "previous-spine.yaml");
        const string syntheticId = "SyntheticBindRepository";
        string contract = File.ReadAllText(_openApiFilePath);
        string baseline = File.ReadAllText(_previousSpineFilePath);
        contract.ShouldContain("operationId: BindRepository", Case.Sensitive);
        baseline.ShouldContain("operation_id: 'BindRepository'", Case.Sensitive);
        File.WriteAllText(mutatedContract,
            contract.Replace("operationId: BindRepository", $"operationId: {syntheticId}", StringComparison.Ordinal),
            new UTF8Encoding(false));
        File.WriteAllText(mutatedBaseline,
            baseline.Replace("operation_id: 'BindRepository'", $"operation_id: '{syntheticId}'", StringComparison.Ordinal),
            new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(mutatedContract, Path.Combine(temp, "parity-contract.yaml"), mutatedBaseline);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("absent from the immutable historical v1 spine", Case.Insensitive);
    }

    [Fact]
    public void GeneratorAcceptsApprovedDeprecationWithYamlBooleanLiteral()
    {
        string temp = NewTempDirectory("hexalith-parity-yaml-bool");
        string previousSpine = Path.Combine(temp, "previous-spine.yaml");
        File.WriteAllText(previousSpine, """
version: test
operations:
  - operation_id: RemovedSyntheticOperation
    method: get
    path: /api/v1/synthetic/removed
    deprecation:
      approved: yes
      rationale: Synthetic removal fixture for Story 1.14 evidence validation.
      approval_reference: story-1.14-test
      effective_date: 2026-05-17
      approval_source: docs/contract/parity-oracle-generator.md
""", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        GeneratorResult result = RunGeneratorDetailed(_openApiFilePath, Path.Combine(temp, "parity-contract.yaml"), previousSpine);

        result.ExitCode.ShouldBe(0, customMessage: result.Output + result.Error);
    }

    [Fact]
    public void GeneratorFailsClosedForApprovedDeprecationWithoutEvidence()
    {
        string temp = NewTempDirectory("hexalith-parity-missing-deprecation-evidence");
        string previousSpine = Path.Combine(temp, "previous-spine.yaml");
        File.WriteAllText(previousSpine, """
version: test
operations:
  - operation_id: RemovedSyntheticOperation
    method: get
    path: /api/v1/synthetic/removed
    deprecation:
      approved: true
""", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        GeneratorResult result = RunGeneratorDetailed(_openApiFilePath, Path.Combine(temp, "parity-contract.yaml"), previousSpine);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("previous-spine-drift", Case.Insensitive);
        (result.Output + result.Error).ShouldContain("rationale", Case.Insensitive);
    }

    [Fact]
    public void GeneratorFailsClosedForDanglingDeprecationApprovalSource()
    {
        string temp = NewTempDirectory("hexalith-parity-dangling-deprecation-source");
        string previousSpine = Path.Combine(temp, "previous-spine.yaml");
        File.WriteAllText(previousSpine, """
version: test
operations:
  - operation_id: RemovedSyntheticOperation
    method: get
    path: /api/v1/synthetic/removed
    deprecation:
      approved: true
      rationale: Synthetic removal fixture for Story 1.14 evidence validation.
      approval_reference: story-1.14-test
      effective_date: 2026-05-17
      approval_source: docs/contract/missing-approval-source.md
""", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        GeneratorResult result = RunGeneratorDetailed(_openApiFilePath, Path.Combine(temp, "parity-contract.yaml"), previousSpine);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("previous-spine-drift", Case.Insensitive);
        (result.Output + result.Error).ShouldContain("approval_source", Case.Insensitive);
    }

    [Fact]
    public void PreviousSpineBaselineCoversEveryCurrentOperation()
    {
        string[] currentOps = LoadOperationIds(_openApiFilePath);
        YamlMappingNode baseline = LoadYamlMapping(_previousSpineFilePath);

        baseline.Children.TryGetValue(new YamlScalarNode("operations"), out YamlNode? operationsNode).ShouldBeTrue();
        YamlSequenceNode seq = operationsNode.ShouldBeOfType<YamlSequenceNode>();
        HashSet<string> baselineOps = seq.Children
            .Cast<YamlMappingNode>()
            .Select(op => RequiredScalar(op, "operation_id"))
            .ToHashSet(StringComparer.Ordinal);

        HashSet<string> approvedAdditions = new(StringComparer.Ordinal);
        if (baseline.Children.TryGetValue(new YamlScalarNode("approved_additions"), out YamlNode? additionsNode) && additionsNode is YamlSequenceNode additionsSeq)
        {
            foreach (YamlNode entry in additionsSeq.Children)
            {
                if (entry is YamlScalarNode scalar && !string.IsNullOrWhiteSpace(scalar.Value))
                {
                    approvedAdditions.Add(scalar.Value!);
                }
            }
        }

        string[] unaccountedAdditions = currentOps
            .Where(op => !baselineOps.Contains(op) && !approvedAdditions.Contains(op))
            .ToArray();

        unaccountedAdditions.ShouldBeEmpty(
            "These operationIds are present in the OpenAPI Contract Spine but absent from both the previous-spine baseline and the approved_additions list. "
            + "Either add them to `approved_additions:` in tests/fixtures/previous-spine.yaml or rerun the generator with `--initialize-baseline` after an intentional sweep.");
    }

    [Fact]
    public void GeneratorRequiresHistoricalFingerprintsForEveryCurrentOperation()
    {
        string temp = NewTempDirectory("hexalith-parity-historical-fingerprints");
        string previousSpine = Path.Combine(temp, "previous-spine.yaml");
        string baseline = File.ReadAllText(_previousSpineFilePath);
        const string requiredField = "    historical_v1_status_codes:\n";
        baseline.ShouldContain(requiredField, Case.Sensitive);
        File.WriteAllText(
            previousSpine,
            baseline.Replace(requiredField, string.Empty, StringComparison.Ordinal),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        GeneratorResult result = RunGeneratorDetailed(
            _openApiFilePath,
            Path.Combine(temp, "parity-contract.yaml"),
            previousSpine);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("missing required historical field 'historical_v1_status_codes'", Case.Insensitive);
    }

    [Fact]
    public void OperationAbsentFromHistoricalV1TakesTheDeclaredBranch()
    {
        string temp = NewTempDirectory("hexalith-parity-candidate-only");
        string contractPath = Path.Combine(temp, "hexalith.folders.v2.yaml");
        string previousSpinePath = Path.Combine(temp, "previous-spine.yaml");
        const string existing = "GetFolderLifecycleStatus";
        const string synthetic = "SyntheticCandidateOnlyOperation";
        string contract = File.ReadAllText(_openApiFilePath);
        contract.ShouldContain($"operationId: {existing}", Case.Sensitive);
        File.WriteAllText(contractPath,
            contract.Replace($"operationId: {existing}", $"operationId: {synthetic}", StringComparison.Ordinal),
            new UTF8Encoding(false));
        string baseline = File.ReadAllText(_previousSpineFilePath);
        baseline.ShouldContain($"operation_id: '{existing}'", Case.Sensitive);
        File.WriteAllText(previousSpinePath,
            baseline.Replace($"operation_id: '{existing}'", $"operation_id: '{synthetic}'", StringComparison.Ordinal),
            new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(contractPath, Path.Combine(temp, "parity.yaml"), previousSpinePath);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain(
            $"operation '{synthetic}' is absent from the immutable historical v1 spine", Case.Sensitive);
    }

    [Fact]
    public void InitializeBaselineRejectsDuplicateOperationIdsBeforeWriting()
    {
        string temp = NewTempDirectory("hexalith-parity-baseline-duplicate-operation");
        string contractPath = Path.Combine(temp, "hexalith.folders.v2.yaml");
        string previousSpinePath = Path.Combine(temp, "previous-spine.yaml");
        File.Copy(
            Path.Combine(_repositoryRootPath, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v1.yaml"),
            Path.Combine(temp, "hexalith.folders.v1.yaml"));
        string contract = File.ReadAllText(_openApiFilePath);
        contract.ShouldContain("operationId: GetFolderLifecycleStatus", Case.Sensitive);
        File.WriteAllText(contractPath,
            contract.Replace("operationId: GetFolderLifecycleStatus", "operationId: GetEffectivePermissions", StringComparison.Ordinal),
            new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(
            contractPath, Path.Combine(temp, "parity.yaml"), previousSpinePath,
            initializeBaseline: true);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("duplicate operationId 'GetEffectivePermissions'", Case.Sensitive);
        File.Exists(previousSpinePath).ShouldBeFalse();
    }

    [Fact]
    public void ParitySchemaCanonicalEnumDoesNotDuplicateProviderOutcomeUnknown()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(_schemaFilePath));
        HashSet<string> categoryEnum = ReadEnum(schema.RootElement.GetProperty("$defs").GetProperty("canonical_error_category"));
        HashSet<string> mcpEnum = ReadEnum(schema.RootElement.GetProperty("$defs").GetProperty("mcp_failure_kind"));

        categoryEnum.ShouldContain("unknown_provider_outcome");
        categoryEnum.ShouldNotContain("provider_outcome_unknown");
        mcpEnum.ShouldContain("unknown_provider_outcome");
        mcpEnum.ShouldNotContain("provider_outcome_unknown");
    }

    [Fact]
    public void ParitySchemaOutcomeMappingShapeIsBounded()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(_schemaFilePath));
        JsonElement outcomeMapping = schema.RootElement.GetProperty("properties").GetProperty("outcome_mapping");

        outcomeMapping.GetProperty("type").GetString().ShouldBe("array");
        outcomeMapping.GetProperty("uniqueItems").GetBoolean().ShouldBeTrue();
        outcomeMapping.GetProperty("minItems").GetInt32().ShouldBe(1);
        JsonElement item = outcomeMapping.GetProperty("items");
        item.GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        string[] required = item.GetProperty("required").EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToArray();
        required.ShouldBe(["canonical_error_category", "cli_exit_code", "mcp_failure_kind", "pre_sdk_error_class"], ignoreOrder: true);
    }

    private static string NewTempDirectory(string prefix)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void AssertNoLeakage(string output)
    {
        string[] forbidden =
        [
            "diff --git",
            "provider_token",
            "credential_material",
            "contentBytes",
            "raw provider payload",
            "https://",
            _repositoryRootPath,
            _repositoryRootPath.Replace("\\", "/", StringComparison.Ordinal),
            _repositoryRootPath.Replace("\\", "\\\\", StringComparison.Ordinal),
        ];
        foreach (string value in forbidden)
        {
            output.ShouldNotContain(value, Case.Insensitive);
        }
    }

    private static string NormalizeLineEndings(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);

    private static int RunGenerator(string contractPath, string outputPath) =>
        RunGeneratorDetailed(contractPath, outputPath).ExitCode;

    [Theory]
    [InlineData(true, "request body")]
    [InlineData(false, "response")]
    public void UnresolvedOperationSchemaReferencesPreventEmission(bool request, string location)
    {
        string directory = NewTempDirectory("hexalith-parity-schema-reference");
        string contract = WriteMutatedContract(directory, operation =>
        {
            YamlStream yaml = new();
            using StringReader reader = new("""
                description: Synthetic body
                content:
                  application/json:
                    schema:
                      allOf:
                      - !!str '$ref': '#/components/schemas/MissingSchema'
                """);
            yaml.Load(reader);
            YamlNode container = yaml.Documents.Single().RootNode;

            if (request)
            {
                operation.Children[new YamlScalarNode("requestBody")] = container;
            }
            else
            {
                YamlMappingNode responses = RequiredMapping(operation, "responses");
                responses.Children[responses.Children.Keys.First()] = container;
            }
        });

        AssertGeneratorRejectsWithoutWriting(contract, directory, $"unresolved OpenAPI {location} schema reference");
    }

    [Fact]
    public void ExcludedMethodDiagnosticsOmitRawPaths()
    {
        string directory = NewTempDirectory("hexalith-parity-excluded-method");
        string contract = Path.Combine(directory, "candidate.yaml");
        string output = Path.Combine(directory, "parity.yaml");
        const string sentinel = "synthetic-diagnostic-path";
        YamlMappingNode root = LoadYamlMapping(_openApiFilePath);
        RequiredMapping(root, "paths").Add(
            new YamlScalarNode($"/{sentinel}"),
            new YamlMappingNode
            {
                { "head", new YamlMappingNode() },
                { "parameters", new YamlSequenceNode(new YamlMappingNode { { "$ref", "#/components/parameters/Unused" } }) },
            });
        using (StreamWriter writer = new(contract, false, new UTF8Encoding(false)))
        {
            new YamlStream(new YamlDocument(root)).Save(writer, false);
        }

        GeneratorResult result = RunGeneratorDetailed(contract, output);

        result.ExitCode.ShouldBe(0, result.Error);
        string oracle = File.ReadAllText(output);
        oracle.ShouldContain("category=non_inventory_method operation=- source=paths");
        oracle.ShouldNotContain(sentinel);
        (result.Output + result.Error).ShouldNotContain(sentinel);
    }

    private static string WriteMutatedContract(string directory, Action<YamlMappingNode> mutate, bool readOperation = false)
    {
        YamlMappingNode root = LoadYamlMapping(_openApiFilePath);
        YamlMappingNode operation = RequiredMapping(root, "paths").Children.Values
            .Cast<YamlMappingNode>()
            .SelectMany(path => path.Children.Values.OfType<YamlMappingNode>())
            .First(candidate => candidate.Children.ContainsKey(new YamlScalarNode("operationId"))
                && (!readOperation || candidate.Children.ContainsKey(new YamlScalarNode("x-hexalith-read-consistency"))));
        mutate(operation);
        string path = Path.Combine(directory, "candidate.yaml");
        using StreamWriter writer = new(path, false, new UTF8Encoding(false));
        new YamlStream(new YamlDocument(root)).Save(writer, false);
        return path;
    }

    private static void AssertGeneratorRejectsWithoutWriting(string contract, string directory, string diagnostic)
    {
        string output = Path.Combine(directory, "parity.yaml");
        File.WriteAllText(output, "unchanged oracle sentinel", new UTF8Encoding(false));

        GeneratorResult result = RunGeneratorDetailed(contract, output);

        result.ExitCode.ShouldNotBe(0);
        (result.Output + result.Error).ShouldContain("prerequisite-drift", Case.Sensitive);
        (result.Output + result.Error).ShouldContain(diagnostic, Case.Sensitive);
        File.ReadAllText(output).ShouldBe("unchanged oracle sentinel");
    }

    private static string CreateApprovalRepository(string directory)
    {
        string repository = Path.Combine(directory, "repo");
        string historyDirectory = Path.Combine(repository, "src", "Hexalith.Folders.Contracts", "openapi", "baselines");
        Directory.CreateDirectory(historyDirectory);
        File.Copy(Path.Combine(_repositoryRootPath, "src", "Hexalith.Folders.Contracts", "openapi", "baselines", "hexalith.folders.v1.pd10.yaml"),
            Path.Combine(historyDirectory, "hexalith.folders.v1.pd10.yaml"));
        return repository;
    }

    private static GeneratorResult RunGeneratorWithApprovalSource(string directory, string repository, string source)
    {
        string previousSpine = Path.Combine(directory, "previous-spine.yaml");
        File.WriteAllText(previousSpine, $$"""
version: synthetic
operations:
  - operation_id: RemovedSyntheticOperation
    method: get
    path: /api/v1/synthetic/removed
    deprecation:
      approved: true
      rationale: Synthetic removal fixture.
      approval_reference: synthetic-approval
      effective_date: 2026-10-28
      approval_source: '{{source}}'
""", new UTF8Encoding(false));
        return RunGeneratorDetailed(_openApiFilePath, Path.Combine(directory, "parity.yaml"),
            previousSpine, _schemaFilePath, repositoryRoot: repository);
    }

    private static GeneratorResult RunGeneratorDetailed(
        string contractPath,
        string outputPath,
        string? previousSpinePath = null,
        string? schemaPath = null,
        bool initializeBaseline = false,
        bool forceBaselineOverwrite = false,
        string? repositoryRoot = null)
    {
        List<string> arguments = ["--repository-root", repositoryRoot ?? _repositoryRootPath,
            "--contract", contractPath, "--output", outputPath];
        if (previousSpinePath is not null) arguments.AddRange(["--previous-spine", previousSpinePath]);
        if (schemaPath is not null) arguments.AddRange(["--schema", schemaPath]);
        if (initializeBaseline) arguments.Add("--initialize-baseline");
        if (forceBaselineOverwrite) arguments.Add("--force-baseline-overwrite");
        return RunGeneratorArguments(arguments);
    }

    private static readonly Lazy<MethodInfo> _generatorEntryPoint = new(() =>
    {
        string targetFramework = "net" + new System.Runtime.Versioning.FrameworkName(AppContext.TargetFrameworkName!).Version.ToString(2);
        string generatorAssembly = Path.Combine(Path.GetDirectoryName(_generatorProjectPath)!, "bin",
            _buildConfiguration, targetFramework, Path.GetFileNameWithoutExtension(_generatorProjectPath) + ".dll");
        Assembly loaded = Assembly.LoadFrom(generatorAssembly);
        return loaded.EntryPoint
            ?? throw new InvalidOperationException($"Generator assembly '{generatorAssembly}' does not expose an entry point.");
    });

    private static readonly Lock _consoleCaptureLock = new();

    private static GeneratorResult RunGeneratorArguments(
        IEnumerable<string> arguments,
        string? workingDirectory = null)
    {
        string[] args = arguments.ToArray();
        bool requiresSubprocess = workingDirectory is not null
            || args.Any(static arg => string.Equals(arg, "--help", StringComparison.Ordinal)
                || string.Equals(arg, "-h", StringComparison.Ordinal));
        if (!requiresSubprocess)
        {
            return RunGeneratorInProcess(args);
        }

        ProcessStartInfo info = new()
        {
            FileName = "dotnet",
            WorkingDirectory = workingDirectory ?? _repositoryRootPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        string targetFramework = "net" + new System.Runtime.Versioning.FrameworkName(AppContext.TargetFrameworkName!).Version.ToString(2);
        string generatorAssembly = Path.Combine(Path.GetDirectoryName(_generatorProjectPath)!, "bin",
            _buildConfiguration, targetFramework, Path.GetFileNameWithoutExtension(_generatorProjectPath) + ".dll");
        info.ArgumentList.Add(generatorAssembly);
        foreach (string argument in args)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info)!;

        // Drain stdout/stderr concurrently so a full pipe buffer cannot deadlock the child.
        StringBuilder stdout = new();
        StringBuilder stderr = new();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { stdout.AppendLine(e.Data); } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { stderr.AppendLine(e.Data); } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            if (!process.WaitForExit(180_000))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
                throw new TimeoutException("Generator did not exit within 180 seconds.");
            }

            // After a successful timed wait, call the parameterless overload to guarantee the
            // async output/error readers have flushed their final buffered lines. Without this,
            // assertions that grep for trailing `prerequisite-drift` messages can be flaky.
            process.WaitForExit();
        }
        catch
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
            }

            throw;
        }

        return new(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private static GeneratorResult RunGeneratorInProcess(string[] args)
    {
        MethodInfo entryPoint = _generatorEntryPoint.Value;
        bool capturesStdout = args.Any(static arg => string.Equals(arg, "--initialize-baseline", StringComparison.Ordinal));
        if (!capturesStdout)
        {
            try
            {
                object? result = entryPoint.Invoke(null, [args]);
                return new(result is int exitCode ? exitCode : 0, string.Empty, string.Empty);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is { } inner)
            {
                return new(1, string.Empty, inner.ToString());
            }
        }

        lock (_consoleCaptureLock)
        {
            TextWriter originalOut = Console.Out;
            using StringWriter capturedOut = new();
            Console.SetOut(capturedOut);
            try
            {
                object? result = entryPoint.Invoke(null, [args]);
                return new(result is int exitCode ? exitCode : 0, capturedOut.ToString(), string.Empty);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is { } inner)
            {
                return new(1, capturedOut.ToString(), inner.ToString());
            }
            finally
            {
                Console.SetOut(originalOut);
            }
        }
    }

    private static string[] LoadOperationIds(string path)
    {
        YamlMappingNode root = LoadYamlMapping(path);
        List<string> operations = [];
        foreach (KeyValuePair<YamlNode, YamlNode> pathEntry in RequiredMapping(root, "paths").Children)
        {
            YamlMappingNode pathItem = pathEntry.Value.ShouldBeOfType<YamlMappingNode>();
            foreach (KeyValuePair<YamlNode, YamlNode> methodEntry in pathItem.Children)
            {
                string method = (methodEntry.Key.ShouldBeOfType<YamlScalarNode>().Value ?? string.Empty).ToLowerInvariant();
                if (method is "get" or "post" or "put" or "patch" or "delete")
                {
                    operations.Add(RequiredScalar(methodEntry.Value.ShouldBeOfType<YamlMappingNode>(), "operationId"));
                }
            }
        }

        return operations.Order(StringComparer.Ordinal).ToArray();
    }

    private static YamlMappingNode[] LoadRows(string path)
    {
        using StreamReader reader = File.OpenText(path);
        YamlStream yaml = new();
        yaml.Load(reader);
        return yaml.Documents[0].RootNode.ShouldBeOfType<YamlSequenceNode>()
            .Children
            .Select(row => row.ShouldBeOfType<YamlMappingNode>())
            .ToArray();
    }

    private static Dictionary<string, HashSet<string>> LoadSchemaEnums(JsonElement root)
    {
        Dictionary<string, HashSet<string>> values = new(StringComparer.Ordinal)
        {
            ["operation_family"] = ReadEnum(root.GetProperty("properties").GetProperty("operation_family")),
            ["read_consistency_class"] = ReadEnum(root.GetProperty("properties").GetProperty("read_consistency_class")),
            ["auth_outcome_class"] = ReadEnum(root.GetProperty("properties").GetProperty("transport_parity").GetProperty("properties").GetProperty("auth_outcome_class")),
            ["idempotency_key_rule"] = ReadEnum(root.GetProperty("properties").GetProperty("transport_parity").GetProperty("properties").GetProperty("idempotency_key_rule")),
            ["pre_sdk_error_class"] = ReadEnum(root.GetProperty("properties").GetProperty("behavioral_parity").GetProperty("properties").GetProperty("pre_sdk_error_class")),
            ["idempotency_key_sourcing"] = ReadEnum(root.GetProperty("properties").GetProperty("behavioral_parity").GetProperty("properties").GetProperty("idempotency_key_sourcing")),
            ["correlation_id_sourcing"] = ReadEnum(root.GetProperty("properties").GetProperty("behavioral_parity").GetProperty("properties").GetProperty("correlation_id_sourcing")),
            ["task_id_sourcing"] = ReadEnum(root.GetProperty("properties").GetProperty("behavioral_parity").GetProperty("properties").GetProperty("task_id_sourcing")),
            ["credential_sourcing"] = ReadEnum(root.GetProperty("properties").GetProperty("behavioral_parity").GetProperty("properties").GetProperty("credential_sourcing")),
            ["adapter_name"] = ReadEnum(root.GetProperty("$defs").GetProperty("adapter_name")),
            ["canonical_error_category"] = ReadEnum(root.GetProperty("$defs").GetProperty("canonical_error_category")),
            ["mcp_failure_kind"] = ReadEnum(root.GetProperty("$defs").GetProperty("mcp_failure_kind")),
        };

        return values;
    }

    private static HashSet<string> ReadEnum(JsonElement element) =>
        element.GetProperty("enum").EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToHashSet(StringComparer.Ordinal);

    private static HashSet<int> ReadIntEnum(JsonElement element) =>
        element.GetProperty("enum").EnumerateArray().Select(item => item.GetInt32()).ToHashSet();

    private static IEnumerable<string> ReadRequired(JsonElement element) =>
        element.GetProperty("required").EnumerateArray().Select(item => item.GetString() ?? string.Empty);

    private static void AssertRequired(YamlMappingNode mapping, IEnumerable<string> required)
    {
        foreach (string key in required)
        {
            mapping.Children.ContainsKey(new YamlScalarNode(key)).ShouldBeTrue(key);
        }
    }

    private static YamlMappingNode LoadYamlMapping(string path)
    {
        using StreamReader reader = File.OpenText(path);
        YamlStream yaml = new();
        yaml.Load(reader);
        return yaml.Documents[0].RootNode.ShouldBeOfType<YamlMappingNode>();
    }

    private static YamlMappingNode RequiredMapping(YamlMappingNode mapping, string key)
    {
        mapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue(key);
        return value.ShouldBeOfType<YamlMappingNode>();
    }

    private static YamlSequenceNode RequiredSequence(YamlMappingNode mapping, string key)
    {
        mapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue(key);
        return value.ShouldBeOfType<YamlSequenceNode>();
    }

    private static string RequiredScalar(YamlMappingNode mapping, string key)
    {
        mapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value).ShouldBeTrue(key);
        return value.ShouldBeOfType<YamlScalarNode>().Value ?? string.Empty;
    }

    private static string FindRepositoryRoot()
        => RepositoryTestPaths.FindRoot()
            ?? throw new InvalidOperationException("Could not locate repository root.");

    private sealed record GeneratorResult(int ExitCode, string Output, string Error);
}

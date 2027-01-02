using System.Reflection;
using System.Xml.Linq;
using Hexalith.Folders.Client.Idempotency;
using Newtonsoft.Json.Linq;
using Shouldly;
using Xunit;
using YamlDotNet.RepresentationModel;
using static Hexalith.Folders.Client.Generation.Shared.YamlContractLoader;

namespace Hexalith.Folders.Client.Tests;

public sealed partial class ClientGenerationTests
{
    private static readonly Lazy<string> InputValidationGenerator = new(() =>
    {
        string project = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generation", "Hexalith.Folders.Client.Generation.csproj");
        string assembly = Path.Combine(Path.GetDirectoryName(project)!, "bin", BuildConfiguration, "net11.0", "Hexalith.Folders.Client.Generation.dll");
        if (File.Exists(assembly))
        {
            return assembly;
        }

        ProcessResult build = RunProcess("dotnet", $"build \"{project}\" -c \"{BuildConfiguration}\" -m:1 -nr:false -p:NuGetAudit=false -v:q", RepositoryRoot, 120_000);
        build.ExitCode.ShouldBe(0, RedactDiagnosticOutput(build.Output, RepositoryRoot));
        return assembly;
    });

    private static readonly Lazy<MethodInfo> InputValidationGeneratorEntryPoint = new(() =>
    {
        Assembly loaded = Assembly.LoadFrom(InputValidationGenerator.Value);
        return loaded.EntryPoint
            ?? throw new InvalidOperationException($"Generator assembly '{InputValidationGenerator.Value}' does not expose an entry point.");
    });

    private static ProcessResult RunInputValidationGeneratorInProcess(
        string repositoryRoot,
        string contractPath,
        string configurationPath,
        string outputPath,
        string clientPath)
    {
        string[] args =
        [
            "--repository-root",
            repositoryRoot,
            "--contract",
            contractPath,
            "--configuration",
            configurationPath,
            "--output",
            outputPath,
            "--client",
            clientPath,
        ];
        try
        {
            object? result = InputValidationGeneratorEntryPoint.Value.Invoke(null, [args]);
            return new(result is int exitCode ? exitCode : 0, string.Empty);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is { } inner)
        {
            return new(1, inner.ToString());
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("relative/repository")]
    [InlineData("../repository")]
    public void GeneratorRejectsNonAbsoluteRepositoryRootBeforeReadingInputs(string repositoryRoot)
    {
        WithInputValidationDirectory(temp =>
        {
            ProcessResult result = RunInputValidationGenerator(temp, repositoryRoot, Path.Combine(temp, "missing-contract.yaml"));
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp).ShouldContain("--repository-root must be a fully qualified path.");
            AssertInputValidationOutputsUntouched(temp);
        });
    }

    [Theory]
    [InlineData("$ref", "")]
    [InlineData("$ref", " ")]
    [InlineData("$ref", "#/components/parameters/")]
    [InlineData("$ref", "#/components/parameters/ ")]
    [InlineData("$ref", "#/components/parameters/FolderId/extra")]
    [InlineData("$ref", "#/components/schemas/FolderId")]
    [InlineData("$ref", "external.yaml#/components/parameters/FolderId")]
    [InlineData("name", "")]
    [InlineData("name", " ")]
    [InlineData("description", "missing name and reference")]
    public void GeneratorRejectsMalformedParametersBeforePublishing(string key, string value)
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode path = RequiredMapping(contract, "paths").Children.Values.Cast<YamlMappingNode>().First();
            path.Children[new YamlScalarNode("parameters")] = new YamlSequenceNode(new YamlMappingNode
            {
                { key, value },
            });
            string contractPath = SaveInputValidationContract(temp, contract);
            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, contractPath);
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp).ShouldContain("Parameter");
            AssertInputValidationOutputsUntouched(temp);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void GeneratorRejectsReferencedParametersWithoutNames(string? name)
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode parameter = RequiredMapping(RequiredMapping(RequiredMapping(contract, "components"), "parameters"), "FolderId");
            if (name is null)
            {
                parameter.Children.Remove(new YamlScalarNode("name"));
            }
            else
            {
                parameter.Children[new YamlScalarNode("name")] = new YamlScalarNode(name);
            }

            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, SaveInputValidationContract(temp, contract));
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp).ShouldContain("Parameter name must be non-empty.");
            AssertInputValidationOutputsUntouched(temp);
        });
    }

    [Fact]
    public void GeneratorRejectsMissingParameterReferenceTargets()
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            RequiredMapping(RequiredMapping(contract, "components"), "parameters").Children.Remove(new YamlScalarNode("FolderId"));
            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, SaveInputValidationContract(temp, contract));
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp).ShouldContain("could not be resolved");
            AssertInputValidationOutputsUntouched(temp);
        });
    }

    [Theory]
    [InlineData("_")]
    [InlineData("---")]
    public void GeneratorPreservesLegalUnusedParametersWithoutHelperIdentifiers(string name)
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode path = RequiredMapping(contract, "paths").Children.Values.Cast<YamlMappingNode>().First();
            path.Children[new YamlScalarNode("parameters")] = new YamlSequenceNode(new YamlMappingNode
            {
                { "name", name },
                { "in", "query" },
                { "schema", new YamlMappingNode { { "type", "string" } } },
            });
            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, SaveInputValidationContract(temp, contract));
            result.ExitCode.ShouldBe(0, RedactDiagnosticOutput(result.Output, temp));
            File.ReadAllText(Path.Combine(temp, "helpers.cs")).ShouldStartWith("// <auto-generated />");
        });
    }

    [Theory]
    [InlineData("field\0")]
    [InlineData("field\t")]
    [InlineData("field\r")]
    [InlineData("field\n")]
    [InlineData("field\u007f")]
    [InlineData("field\u0085")]
    [InlineData("field\uFEFF")]
    [InlineData("field\u2028")]
    [InlineData("field\u2029")]
    public void DirectCanonicalLineRejectsTheSameUnsafePathsAsCompute(string path)
    {
        AssertCanonicalPathRejected(path);
    }

    [Fact]
    public void DirectCanonicalLineRejectsMalformedUtf16Paths()
    {
        AssertCanonicalPathRejected("field" + (char)0xD800);
        AssertCanonicalPathRejected("field" + (char)0xDC00);
        AssertCanonicalPathRejected("field" + (char)0xD800 + "x");
    }

    [Fact]
    public void CanonicalLinePreservesEscapedValuesAndValidUnicodePaths()
    {
        string path = "field_" + char.ConvertFromUtf32(0x1F600);
        new IdempotencyField(path, true, "line\n\uFEFF").ToCanonicalLine()
            .ShouldBe("field=" + path + ";present=true;value=s:line\\n\\uFEFF");
        new IdempotencyField(path, false, "ignored").ToCanonicalLine()
            .ShouldBe("field=" + path + ";present=false;value=omitted");
        new IdempotencyField(path, true, null).ToCanonicalLine()
            .ShouldBe("field=" + path + ";present=true;value=null");
    }

    [Fact]
    public void DuplicateFieldDiagnosticPrecedesOrderDiagnosticWithoutChangingCaseSensitivity()
    {
        InvalidOperationException duplicate = Should.Throw<InvalidOperationException>(() => HexalithIdempotencyHasher.Compute("Probe",
        [
            new("z_field", true, 1),
            new("a_field", true, 2),
            new("z_field", true, 3),
        ], TestContext.Current.CancellationToken));
        duplicate.Message.ShouldBe("Duplicate idempotency field 'z_field'.");

        Should.NotThrow(() => HexalithIdempotencyHasher.Compute("Probe", [new("A", true, 1), new("a", true, 2)], TestContext.Current.CancellationToken));
        InvalidOperationException order = Should.Throw<InvalidOperationException>(() => HexalithIdempotencyHasher.Compute("Probe",
            [new("a", true, 1), new("A", true, 2)], TestContext.Current.CancellationToken));
        order.Message.ShouldContain("ordinal-ascending order");
    }

    [Theory]
    [InlineData("callbackURL", "callback_url")]
    [InlineData("HTTPStatusCode", "http_status_code")]
    [InlineData("X-Hexalith-Task-ID", "task_id")]
    public void GeneratorNormalizesAcronymsAsWords(string name, string field) =>
        NormalizeName(name).ShouldBe(field);

    [Fact]
    public void GeneratorRejectsAmbiguousAcronymParametersBeforePublishing()
    {
        WithInputValidationDirectory(temp =>
        {
            string project = RestoreIsolatedGenerationProject(temp);
            string output = Path.Combine(Path.GetDirectoryName(project)!, "Generated");
            Directory.CreateDirectory(output);
            string client = Path.Combine(output, "HexalithFoldersClient.g.cs");
            string helpers = Path.Combine(output, "HexalithFoldersIdempotencyHelpers.g.cs");
            File.WriteAllText(client, "existing client");
            File.WriteAllText(helpers, "existing helpers");
            File.SetLastWriteTimeUtc(client, DateTime.UnixEpoch);

            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode path = RequiredMapping(RequiredMapping(contract, "paths"), "/api/v2/folders");
            path.Children[new YamlScalarNode("parameters")] = new YamlSequenceNode(QueryParameter("callbackUrl"), QueryParameter("callbackURL"));
            string contractPath = Path.Combine(temp, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml");
            File.Copy(SaveInputValidationContract(temp, contract), contractPath, overwrite: true);
            ProcessResult result = RunIsolatedGeneration(project, temp, BuildConfiguration, 180_000);
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp).ShouldContain("duplicate normalized parameter 'callback_url' from 'callbackUrl' and 'callbackURL'");
            File.ReadAllText(client).ShouldBe("existing client");
            File.ReadAllText(helpers).ShouldBe("existing helpers");
        });
    }

    [Theory]
    [InlineData("CreateFolderRequest", "#/components/schemas/CreateFolderRequest", "Cyclic schema composition")]
    [InlineData("AddFileRequest", "#/components/schemas/MissingBase", "MissingBase")]
    [InlineData("CreateFolderRequest", "#/components/parameters/FolderId", "requires a local schema reference")]
    public void GeneratorRejectsInvalidSchemaCompositionBeforePublishing(string schemaName, string reference, string diagnostic)
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
            YamlMappingNode schema = RequiredMapping(schemas, schemaName);
            YamlScalarNode allOf = new("allOf");
            if (!schema.Children.ContainsKey(allOf))
            {
                schema.Add(allOf, new YamlSequenceNode());
            }

            ((YamlSequenceNode)schema.Children[allOf]).Add(new YamlMappingNode { { "$ref", reference } });
            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, SaveInputValidationContract(temp, contract));
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp).ShouldContain(diagnostic);
            AssertInputValidationOutputsUntouched(temp);
        });
    }

    [Theory]
    [InlineData("folder_metadata.missing", "does not resolve at property 'missing'")]
    [InlineData("variant_only", "does not resolve to a request property")]
    public void GeneratorRejectsUnresolvablePropertyPaths(string field, string diagnostic)
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode operation = RequiredMapping(RequiredMapping(RequiredMapping(contract, "paths"), "/api/v2/folders"), "post");
            operation.Children[new YamlScalarNode("x-hexalith-idempotency-equivalence")] = new YamlSequenceNode(field);
            YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
            schemas.Add("VariantProbe", new YamlMappingNode
            {
                { "properties", new YamlMappingNode { { "variantOnly", new YamlMappingNode { { "type", "string" } } } } },
            });
            RequiredMapping(schemas, "CreateFolderRequest").Add("oneOf", new YamlSequenceNode(
                new YamlMappingNode { { "$ref", "#/components/schemas/VariantProbe" } }, new YamlMappingNode { { "type", "object" } }));
            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, SaveInputValidationContract(temp, contract));
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp).ShouldContain(diagnostic);
            AssertInputValidationOutputsUntouched(temp);
        });
    }

    [Fact]
    public void GeneratorFailsClosedWhenOptionalNumericRequestPropertyIsMissingFromClient()
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
            YamlMappingNode properties = RequiredMapping(RequiredMapping(schemas, "ContextIndexSearchRequest"), "properties");
            properties.Add("missingOptionalNumeric", new YamlMappingNode { { "type", "integer" } });

            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, SaveInputValidationContract(temp, contract));
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp)
                .ShouldContain("Generated-client optional numeric request property 'ContextIndexSearchRequest.missingOptionalNumeric' matched 0 time(s); expected 1.");
            AssertInputValidationOutputsUntouched(temp);
        });
    }

    [Fact]
    public void GeneratorPostProcessingIsIdempotentForOptionalNumericRequestProperties()
    {
        WithInputValidationDirectory(temp =>
        {
            string contractPath = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml");
            ProcessResult first = RunInputValidationGenerator(temp, RepositoryRoot, contractPath);
            first.ExitCode.ShouldBe(0, RedactDiagnosticOutput(first.Output, temp));

            string client = Path.Combine(temp, "client.cs");
            string output = Path.Combine(temp, "helpers.cs");
            string afterFirstClient = File.ReadAllText(client);
            string afterFirstHelpers = File.ReadAllText(output);

            string configuration = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "nswag.json");
            ProcessResult second = RunInputValidationGeneratorInProcess(RepositoryRoot, contractPath, configuration, output, client);
            second.ExitCode.ShouldBe(0, RedactDiagnosticOutput(second.Output, temp));

            File.ReadAllText(client).ShouldBe(afterFirstClient);
            File.ReadAllText(output).ShouldBe(afterFirstHelpers);
        });
    }

    [Fact]
    public void GeneratorPostProcessorExcludesAllOfEnumNumericProperties()
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
            schemas.Add("SyntheticNumericEnum", new YamlMappingNode
            {
                { "type", "integer" },
                { "enum", new YamlSequenceNode("1", "2") },
            });
            YamlMappingNode properties = RequiredMapping(RequiredMapping(schemas, "ContextIndexSearchRequest"), "properties");
            properties.Add("directEnumAllOf", new YamlMappingNode
            {
                { "allOf", new YamlSequenceNode(
                    new YamlMappingNode { { "type", "integer" } },
                    new YamlMappingNode { { "enum", new YamlSequenceNode("1", "2") } }) },
            });
            properties.Add("refEnumAllOf", new YamlMappingNode
            {
                { "allOf", new YamlSequenceNode(
                    new YamlMappingNode { { "$ref", "#/components/schemas/SyntheticNumericEnum" } }) },
            });

            string extraProperties = """

        [Newtonsoft.Json.JsonProperty("directEnumAllOf", Required = Newtonsoft.Json.Required.DisallowNull, NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public int DirectEnumAllOf { get; set; }

        [Newtonsoft.Json.JsonProperty("refEnumAllOf", Required = Newtonsoft.Json.Required.DisallowNull, NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public int RefEnumAllOf { get; set; }
""";
            (ProcessResult result, string clientPath, _) = RunPostProcessorWithMutatedClient(
                temp,
                contract,
                source => InsertIntoClass(source, "ContextIndexSearchRequest", extraProperties));

            result.ExitCode.ShouldBe(0, RedactDiagnosticOutput(result.Output, temp));
            string processed = File.ReadAllText(clientPath);
            processed.ShouldContain("public int DirectEnumAllOf { get; set; }");
            processed.ShouldContain("public int RefEnumAllOf { get; set; }");
        });
    }

    [Fact]
    public void GeneratorPostProcessorMakesOneOfAndAnyOfNullableNumericAndAllOfRefSiblingPropertiesNullable()
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
            schemas.Add("SyntheticNumericValue", new YamlMappingNode { { "type", "integer" } });
            schemas.Add("SyntheticBaseMarker", new YamlMappingNode { { "type", "object" } });
            YamlMappingNode searchSchema = RequiredMapping(schemas, "ContextIndexSearchRequest");
            YamlMappingNode properties = RequiredMapping(searchSchema, "properties");
            properties.Add("anyOfNullableInt", new YamlMappingNode
            {
                { "anyOf", new YamlSequenceNode(
                    new YamlMappingNode { { "type", "integer" } },
                    new YamlMappingNode { { "type", "null" } }) },
            });
            properties.Add("oneOfRefNullableLong", new YamlMappingNode
            {
                { "oneOf", new YamlSequenceNode(
                    new YamlMappingNode { { "$ref", "#/components/schemas/SyntheticNumericValue" } },
                    new YamlMappingNode { { "type", "null" } }) },
            });
            searchSchema.Add("allOf", new YamlSequenceNode(new YamlMappingNode
            {
                { "$ref", "#/components/schemas/SyntheticBaseMarker" },
                { "properties", new YamlMappingNode
                    {
                        { "allOfRefSiblingCount", new YamlMappingNode { { "type", "integer" } } },
                    }
                },
            }));

            string extraProperties = """

        [Newtonsoft.Json.JsonProperty("anyOfNullableInt", Required = Newtonsoft.Json.Required.DisallowNull, NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public int AnyOfNullableInt { get; set; }

        [Newtonsoft.Json.JsonProperty("oneOfRefNullableLong", Required = Newtonsoft.Json.Required.DisallowNull, NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public long OneOfRefNullableLong { get; set; }

        [Newtonsoft.Json.JsonProperty("allOfRefSiblingCount", Required = Newtonsoft.Json.Required.DisallowNull, NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public int AllOfRefSiblingCount { get; set; }
""";
            (ProcessResult result, string clientPath, _) = RunPostProcessorWithMutatedClient(
                temp,
                contract,
                source => InsertIntoClass(source, "ContextIndexSearchRequest", extraProperties));

            result.ExitCode.ShouldBe(0, RedactDiagnosticOutput(result.Output, temp));
            string processed = File.ReadAllText(clientPath);
            processed.ShouldContain("public int? AnyOfNullableInt { get; set; }");
            processed.ShouldContain("public long? OneOfRefNullableLong { get; set; }");
            processed.ShouldContain("public int? AllOfRefSiblingCount { get; set; }");
        });
    }

    [Fact]
    public void GeneratorPostProcessorHandlesBareJsonPropertyAndDefaultInitializersIdempotently()
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
            YamlMappingNode properties = RequiredMapping(RequiredMapping(schemas, "ContextIndexSearchRequest"), "properties");
            properties.Add("bareOptionalCount", new YamlMappingNode { { "type", "integer" } });
            properties.Add("defaultedOptionalCount", new YamlMappingNode { { "type", "integer" } });

            string extraProperties = """

        [Newtonsoft.Json.JsonProperty("bareOptionalCount")]
        public int BareOptionalCount { get; set; }

        [Newtonsoft.Json.JsonProperty("defaultedOptionalCount", Required = Newtonsoft.Json.Required.Always)]
        public int DefaultedOptionalCount { get; set; } = 10;
""";
            (ProcessResult first, string clientPath, string outputPath) = RunPostProcessorWithMutatedClient(
                temp,
                contract,
                source => InsertIntoClass(source, "ContextIndexSearchRequest", extraProperties));

            first.ExitCode.ShouldBe(0, RedactDiagnosticOutput(first.Output, temp));
            string afterFirst = File.ReadAllText(clientPath);
            afterFirst.ShouldContain("[Newtonsoft.Json.JsonProperty(\"bareOptionalCount\", NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]\n        public int? BareOptionalCount { get; set; }");
            afterFirst.ShouldContain("[Newtonsoft.Json.JsonProperty(\"defaultedOptionalCount\", Required = Newtonsoft.Json.Required.DisallowNull, NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]\n        public int? DefaultedOptionalCount { get; set; } = 10;");

            string configuration = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "nswag.json");
            string contractPath = Path.Combine(temp, "contract.yaml");
            ProcessResult second = RunInputValidationGeneratorInProcess(RepositoryRoot, contractPath, configuration, outputPath, clientPath);
            second.ExitCode.ShouldBe(0, RedactDiagnosticOutput(second.Output, temp));
            File.ReadAllText(clientPath).ShouldBe(afterFirst);
        });
    }

    [Fact]
    public void GeneratorPostProcessorPreservesRequireJsonPropertiesOverOptionalNumericNullability()
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
            YamlMappingNode fileMutation = RequiredMapping(schemas, "FileMutationRequest");
            YamlSequenceNode required = (YamlSequenceNode)fileMutation.Children[new YamlScalarNode("required")];
            YamlNode expectedVersionNode = required.Children.Single(
                static node => node is YamlScalarNode scalar && string.Equals(scalar.Value, "expectedFileVersion", StringComparison.Ordinal));
            required.Children.Remove(expectedVersionNode);

            (ProcessResult result, string clientPath, _) = RunPostProcessorWithMutatedClient(
                temp,
                contract,
                source => source);

            result.ExitCode.ShouldBe(0, RedactDiagnosticOutput(result.Output, temp));
            string processed = File.ReadAllText(clientPath);
            processed.ShouldContain("[Newtonsoft.Json.JsonProperty(\"expectedFileVersion\", Required = Newtonsoft.Json.Required.Always)]");
        });
    }

    [Theory]
    [InlineData("#/components/schemas/CreateFolderRequest", "Request body '$ref' must start with '#/components/requestBodies/'")]
    [InlineData("#/components/requestBodies/MissingBody", "could not be resolved in components.requestBodies")]
    public void GeneratorPostProcessorRejectsInvalidOrMissingRequestBodyReferences(string reference, string expectedDiagnostic)
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            YamlMappingNode components = RequiredMapping(contract, "components");
            if (!components.Children.ContainsKey(new YamlScalarNode("requestBodies")))
            {
                components.Add("requestBodies", new YamlMappingNode());
            }

            RequiredMapping(contract, "paths").Add("/bad-request-body-ref", new YamlMappingNode
            {
                { "post", new YamlMappingNode
                    {
                        { "operationId", "BadRequestBodyRef" },
                        { "requestBody", new YamlMappingNode
                            {
                                { "$ref", reference },
                                { "content", new YamlMappingNode
                                    {
                                        { "application/json", new YamlMappingNode
                                            {
                                                { "schema", new YamlMappingNode { { "$ref", "#/components/schemas/CreateFolderRequest" } } },
                                            }
                                        },
                                    }
                                },
                            }
                        },
                        { "responses", new YamlMappingNode { { "200", new YamlMappingNode { { "description", "ok" } } } } },
                    }
                },
            });

            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, SaveInputValidationContract(temp, contract));
            result.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(result.Output, temp).ShouldContain(expectedDiagnostic);
            AssertInputValidationOutputsUntouched(temp);
        });
    }

    private static (ProcessResult Result, string ClientPath, string OutputPath) RunPostProcessorWithMutatedClient(
        string temp,
        YamlMappingNode contract,
        Func<string, string> mutateClient)
    {
        string client = Path.Combine(temp, "client.cs");
        string output = Path.Combine(temp, "helpers.cs");
        string rawClient = File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersClient.g.cs"))
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
        File.WriteAllText(client, mutateClient(rawClient));
        File.WriteAllText(output, "existing-helper-output");
        string contractPath = SaveInputValidationContract(temp, contract);
        string configuration = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "nswag.json");
        ProcessResult result = RunInputValidationGeneratorInProcess(RepositoryRoot, contractPath, configuration, output, client);
        return (result, client, output);
    }

    private static string InsertIntoClass(string source, string typeName, string snippet)
    {
        string declaration = $"    public partial class {typeName}";
        int start = source.IndexOf(declaration, StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0);
        int end = source.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        end.ShouldBeGreaterThan(start);
        return source.Insert(end, snippet.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    private static YamlMappingNode QueryParameter(string name) => new()
    {
        { "name", name },
        { "in", "query" },
        { "schema", new YamlMappingNode { { "type", "string" } } },
    };

    [Fact]
    public void GeneratedNestedHelperHandlesNullAtEveryDepthAndRetainsPresenceSemantics()
    {
        WithInputValidationDirectory(temp =>
        {
            YamlMappingNode contract = LoadInputValidationContract();
            RequiredMapping(RequiredMapping(contract, "components"), "parameters").Add("TraceParameter", QueryParameter("traceURL"));
            RequiredMapping(contract, "paths").Add("/nested-probe", new YamlMappingNode
            {
                { "post", new YamlMappingNode
                    {
                        { "operationId", "NestedProbe" },
                        { "parameters", new YamlSequenceNode(new YamlMappingNode { { "$ref", "#/components/parameters/TraceParameter" } }, QueryParameter("requestID")) },
                        { "requestBody", new YamlMappingNode
                            {
                                { "content", new YamlMappingNode
                                    {
                                        { "application/json", new YamlMappingNode
                                            {
                                                { "schema", new YamlMappingNode { { "$ref", "#/components/schemas/NestedProbeRequest" } } },
                                            }
                                        },
                                    }
                                },
                            }
                        },
                        { "responses", new YamlMappingNode { { "200", new YamlMappingNode { { "description", "Probe result" } } } } },
                        { "x-hexalith-idempotency-equivalence", new YamlSequenceNode("request_id", "root.middle.leaf", "trace_url") },
                    }
                },
            });
            YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
            schemas.Add("NestedProbeRequest", new YamlMappingNode
            {
                { "allOf", new YamlSequenceNode(new YamlMappingNode { { "$ref", "#/components/schemas/NestedProbeBase" } }) },
            });
            schemas.Add("NestedProbeBase", new YamlMappingNode
            {
                { "type", "object" },
                { "properties", new YamlMappingNode
                    {
                        { "root", new YamlMappingNode { { "$ref", "#/components/schemas/NestedProbeRoot" } } },
                    }
                },
            });
            schemas.Add("NestedProbeRoot", new YamlMappingNode
            {
                { "type", "object" },
                { "properties", new YamlMappingNode
                    {
                        { "middle", new YamlMappingNode { { "$ref", "#/components/schemas/NestedProbeMiddle" } } },
                    }
                },
            });
            schemas.Add("NestedProbeMiddle", new YamlMappingNode
            {
                { "type", "object" },
                { "properties", new YamlMappingNode
                    {
                        { "leaf", new YamlMappingNode { { "type", "string" } } },
                    }
                },
            });
            string contractPath = SaveInputValidationContract(temp, contract);
            ProcessResult result = RunInputValidationGenerator(temp, RepositoryRoot, contractPath);
            result.ExitCode.ShouldBe(0, RedactDiagnosticOutput(result.Output, temp));

            string output = File.ReadAllText(Path.Combine(temp, "helpers.cs"));
            int start = output.IndexOf("public partial class NestedProbeRequest", StringComparison.Ordinal);
            start.ShouldBeGreaterThanOrEqualTo(0);
            int end = output.IndexOf("\n}\n", start, StringComparison.Ordinal) + 3;
            end.ShouldBeGreaterThan(start);
            File.WriteAllText(Path.Combine(temp, "NestedProbeRequest.g.cs"),
                "using Hexalith.Folders.Client.Idempotency;\nnamespace NestedProbe.Generated;\n" + output[start..end]);
            // Compile the emitted helper against DTOs generated from the same nested schemas.
            File.Delete(Path.Combine(temp, "helpers.cs"));
            File.Delete(Path.Combine(temp, "client.cs"));
            GenerateNestedProbeDtos(temp, contract, schemas);
            File.WriteAllText(Path.Combine(temp, "Program.cs"), """
                using Hexalith.Folders.Client.Idempotency;
                using NestedProbe.Generated;
                NestedProbeRequest request = new();
                Check(false, null);
                request.Root = new();
                Check(true, null);
                request.Root.Middle = new();
                Check(true, null);
                request.Root.Middle.Leaf = "synthetic-value";
                Check(true, "synthetic-value");
                void Check(bool present, object? value)
                {
                    string expected = HexalithIdempotencyHasher.Compute("NestedProbe", [
                        new("request_id", true, "request"),
                        new("root.middle.leaf", present, value),
                        new("trace_url", true, "trace"),
                    ]);
                    if (request.ComputeIdempotencyHash("trace", "request") != expected) throw new InvalidOperationException("Nested hash mismatch.");
                }
                Console.WriteLine("nested-probe-passed");
                """);
            string probeProject = Path.Combine(temp, "probe.csproj");
            string targetFramework = "net" + new System.Runtime.Versioning.FrameworkName(AppContext.TargetFrameworkName!).Version.ToString(2);
            new XDocument(new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
                new XElement("PropertyGroup", new XElement("TargetFramework", targetFramework), new XElement("OutputType", "Exe"),
                    new XElement("Nullable", "enable"), new XElement("ImplicitUsings", "enable")),
                new XElement("ItemGroup", new[] { typeof(HexalithIdempotencyHasher).Assembly, typeof(JToken).Assembly }
                    .Select(assembly => new XElement("Reference", new XAttribute("Include", assembly.GetName().Name!),
                        new XElement("HintPath", assembly.Location)))))).Save(probeProject);
            ProcessResult probe = RunProcess("dotnet", $"run --project \"{probeProject}\" --configuration \"{BuildConfiguration}\" -p:NuGetAudit=false", temp, 120_000);
            probe.ExitCode.ShouldBe(0, RedactDiagnosticOutput(probe.Output, temp));
            RedactDiagnosticOutput(probe.Output, temp).ShouldContain("nested-probe-passed");
        });
    }

    private static void GenerateNestedProbeDtos(string temp, YamlMappingNode contract, YamlMappingNode schemas)
    {
        YamlMappingNode probeSchemas = new();
        foreach (string name in new[] { "NestedProbeRequest", "NestedProbeBase", "NestedProbeRoot", "NestedProbeMiddle" })
        {
            probeSchemas.Add(name, RequiredMapping(schemas, name));
        }

        YamlMappingNode probeContract = new()
        {
            { "openapi", "3.1.0" },
            { "info", new YamlMappingNode { { "title", "Synthetic nested probe" }, { "version", "1.0.0" } } },
            { "paths", new YamlMappingNode { { "/nested-probe", RequiredMapping(RequiredMapping(contract, "paths"), "/nested-probe") } } },
            { "components", new YamlMappingNode
                {
                    { "schemas", probeSchemas },
                    { "parameters", new YamlMappingNode { { "TraceParameter", QueryParameter("traceURL") } } },
                }
            },
        };
        string probeContractPath = SaveInputValidationContract(temp, probeContract);
        JObject configuration = JObject.Parse(File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "nswag.json")));
        configuration["documentGenerator"]!["fromDocument"]!["url"] = probeContractPath;
        JToken generator = configuration["codeGenerators"]!["openApiToCSharpClient"]!;
        generator["generateClientClasses"] = false;
        generator["generateClientInterfaces"] = false;
        generator["generateNullableReferenceTypes"] = true;
        generator["namespace"] = "NestedProbe.Generated";
        generator["output"] = Path.Combine(temp, "NestedProbeDtos.g.cs");
        string configurationPath = Path.Combine(temp, "nswag.json");
        File.WriteAllText(configurationPath, configuration.ToString());

        string clientProject = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Hexalith.Folders.Client.csproj");
        ProcessResult tool = RunProcess("dotnet", $"msbuild \"{clientProject}\" -getProperty:NSwagExe_Net110 -verbosity:quiet", RepositoryRoot, 120_000);
        tool.ExitCode.ShouldBe(0, RedactDiagnosticOutput(tool.Output, temp));
        string command = tool.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith("dotnet ", StringComparison.Ordinal))
            .ShouldHaveSingleItem(RedactDiagnosticOutput(tool.Output, temp));
        ProcessResult generation = RunProcess("dotnet", command["dotnet ".Length..] + $" run \"{configurationPath}\"", temp, 120_000);
        generation.ExitCode.ShouldBe(0, RedactDiagnosticOutput(generation.Output, temp));
    }

    private static void AssertCanonicalPathRejected(string path)
    {
        foreach (bool present in new[] { false, true })
        {
            IdempotencyField field = new(path, present, null);
            InvalidOperationException direct = Should.Throw<InvalidOperationException>(() => field.ToCanonicalLine());
            InvalidOperationException compute = Should.Throw<InvalidOperationException>(() => HexalithIdempotencyHasher.Compute("Probe", [field], TestContext.Current.CancellationToken));
            direct.Message.ShouldBe(compute.Message);
        }
    }

    private static YamlMappingNode LoadInputValidationContract() =>
        LoadYaml(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml"));

    private static string SaveInputValidationContract(string temp, YamlMappingNode contract)
    {
        string path = Path.Combine(temp, "contract.yaml");
        using StreamWriter writer = File.CreateText(path);
        new YamlStream(new YamlDocument(contract)).Save(writer, assignAnchors: false);
        return path;
    }

    private static ProcessResult RunInputValidationGenerator(string temp, string repositoryRoot, string contractPath)
    {
        string client = Path.Combine(temp, "client.cs");
        string output = Path.Combine(temp, "helpers.cs");
        File.Copy(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersClient.g.cs"), client);
        File.WriteAllText(output, "existing-helper-output");
        string configuration = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "nswag.json");
        return RunInputValidationGeneratorInProcess(repositoryRoot, contractPath, configuration, output, client);
    }

    private static void AssertInputValidationOutputsUntouched(string temp)
    {
        File.ReadAllText(Path.Combine(temp, "helpers.cs")).ShouldBe("existing-helper-output");
        File.ReadAllBytes(Path.Combine(temp, "client.cs")).ShouldBe(
            File.ReadAllBytes(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersClient.g.cs")));
    }

    private static void WithInputValidationDirectory(Action<string> action)
    {
        string temp = Path.Combine(Path.GetTempPath(), "hexalith-sdk-inputs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            action(temp);
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }
}

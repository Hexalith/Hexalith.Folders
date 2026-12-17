using System.Diagnostics;
using System.Security.Cryptography;

using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Contracts.Tests.OpenApi;

public sealed class Pd10V2GeneratorTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();
    private static readonly string GeneratorPath = Path.Combine(RepositoryRoot, "scripts", "generate-pd10-v2-contract.py");
    private static readonly string SourcePath = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "baselines", "hexalith.folders.v1.pd10.yaml");
    private static readonly string ActiveV1Path = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v1.yaml");
    private static readonly string MatrixPath = Path.Combine(RepositoryRoot, "docs", "contract", "authorization-matrix.md");
    private static readonly string CandidatePath = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml");
    private static readonly string RuntimeCatalogGeneratorPath = Path.Combine(RepositoryRoot, "scripts", "generate-pd10-v2-runtime-catalog.py");
    private static readonly string RuntimeCatalogPath = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Server", "Pd10V2RuntimeResponseCatalog.g.cs");

    [Fact]
    public void GeneratorReproducesTheCommittedCandidateByteForByte()
    {
        string output = NewTempPath("candidate.yaml");

        Run(SourcePath, MatrixPath, output, out string diagnostics).ShouldBe(0, diagnostics);

        File.ReadAllBytes(output).ShouldBe(File.ReadAllBytes(CandidatePath));
    }

    [Theory]
    [InlineData("AddFileInlineRequest", "byteLength: 33", "byteLength: invalid", "AddFile request body", "$.byteLength")]
    [InlineData("FileRangeReadCompleteResult", "endOffset: 1", "endOffset: invalid", "ReadFileRange response 200", "$.range.endOffset")]
    public void GeneratorRejectsFileContextExamplesThatViolateTheirBoundSchema(
        string example, string original, string replacement, string operation, string instancePath)
    {
        ArgumentNullException.ThrowIfNull(original);
        string source = NewTempPath("historical-v1.yaml");
        string output = NewTempPath("candidate.yaml");
        string text = File.ReadAllText(SourcePath);
        int exampleStart = text.IndexOf($"\n    {example}:\n", StringComparison.Ordinal);
        exampleStart.ShouldBeGreaterThanOrEqualTo(0);
        int valueStart = text.IndexOf(original, exampleStart, StringComparison.Ordinal);
        valueStart.ShouldBeGreaterThan(exampleStart);
        File.WriteAllText(source, string.Concat(text.AsSpan(0, valueStart), replacement, text.AsSpan(valueStart + original.Length)));

        Run(source, MatrixPath, output, out string diagnostics).ShouldNotBe(0);

        diagnostics.ShouldContain(operation, Case.Sensitive);
        diagnostics.ShouldContain(instancePath, Case.Sensitive);
        File.Exists(output).ShouldBeFalse();
    }

    [Theory]
    [InlineData("examples: [1, 2]", null)]
    [InlineData("examples: [1, invalid]", "examples[1]")]
    [InlineData("example: invalid", "example")]
    public void GeneratorValidatesSchemaAnnotationsInTheirReferenceScope(string annotation, string? failure)
    {
        string source = NewTempPath("historical-v1.yaml");
        string output = NewTempPath("candidate.yaml");
        string text = File.ReadAllText(SourcePath);
        const string existingSchema = "    OpaqueIdentifier:";
        string probe = $$"""
                ExampleScope:
                  $id: scope/root.json
                  properties:
                    inner:
                      $id: nested/schema.json
                      $defs:
                        Value:
                          $anchor: value
                          type: integer
                      properties:
                        payload:
                          $ref: '#value'
                ExampleReference:
                  $ref: '#/components/schemas/ExampleScope/properties/inner/properties/payload'
                  {{annotation}}
                ExamplePayload:
                  type: object
                  examples:
                    - properties: { embedded: { type: integer, example: ignored } }
            """;
        text.ShouldContain(existingSchema);
        File.WriteAllText(source, text.Replace(existingSchema, probe + "\n" + existingSchema, StringComparison.Ordinal));

        int exitCode = Run(source, MatrixPath, output, out string diagnostics);

        if (failure is null)
        {
            exitCode.ShouldBe(0, diagnostics);
            File.Exists(output).ShouldBeTrue();
        }
        else
        {
            exitCode.ShouldNotBe(0);
            diagnostics.ShouldContain($"#/components/schemas/ExampleReference {failure} violates its bound schema at $ (type).");
            File.Exists(output).ShouldBeFalse();
        }
    }

    [Fact]
    public void GeneratorRejectsAnInvalidExampleOnANestedSchema()
    {
        string source = NewTempPath("historical-v1.yaml");
        string output = NewTempPath("candidate.yaml");
        string text = File.ReadAllText(SourcePath);
        const string existingSchema = "    OpaqueIdentifier:";
        string probe = """
                NestedExample:
                  properties:
                    "count/~":
                      type: integer
                      example: invalid
            """;
        text.ShouldContain(existingSchema);
        File.WriteAllText(source, text.Replace(existingSchema, probe + "\n" + existingSchema, StringComparison.Ordinal));

        Run(source, MatrixPath, output, out string diagnostics).ShouldNotBe(0);

        diagnostics.ShouldContain("#/components/schemas/NestedExample/properties/count~1~0 example violates its bound schema");
        File.Exists(output).ShouldBeFalse();
    }

    [Fact]
    public void GeneratorValidatesExamplesInCustomResponseHeaderSchemas()
    {
        string source = NewTempPath("historical-v1.yaml");
        string output = NewTempPath("candidate.yaml");
        string text = File.ReadAllText(SourcePath);
        const string responses = "\n  responses:\n";
        string probe = """
                x-example-response:
                  description: Synthetic response.
                  headers:
                    x-example-count:
                      schema:
                        type: integer
                        examples: [invalid]
            """;
        text.ShouldContain(responses);
        File.WriteAllText(source, text.Replace(responses, responses + probe + "\n", StringComparison.Ordinal));

        Run(source, MatrixPath, output, out string diagnostics).ShouldNotBe(0);

        diagnostics.ShouldContain("#/components/responses/x-example-response/headers/x-example-count/schema examples[0] violates its bound schema");
        File.Exists(output).ShouldBeFalse();
    }

    [Fact]
    public void GeneratorRejectsAnUnsupportedSchemaExampleDialect()
    {
        string source = NewTempPath("historical-v1.yaml");
        string output = NewTempPath("candidate.yaml");
        File.WriteAllText(source, "jsonSchemaDialect: http://json-schema.org/draft-07/schema#\n" + File.ReadAllText(SourcePath));

        Run(source, MatrixPath, output, out string diagnostics).ShouldNotBe(0);

        diagnostics.ShouldContain("Schema examples require the OpenAPI 3.1 or JSON Schema Draft 2020-12 dialect.");
        File.Exists(output).ShouldBeFalse();
    }

    [Fact]
    public void GeneratorRejectsAnOutputAliasWithoutChangingHistoricalV1()
    {
        string before = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(SourcePath)));

        Run(SourcePath, MatrixPath, SourcePath, out string diagnostics).ShouldNotBe(0);

        diagnostics.ShouldContain("must not alias", Case.Insensitive);
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(SourcePath))).ShouldBe(before);
    }

    [Fact]
    public void GeneratorRejectsAnOutputAliasWithoutChangingAuthorizationMatrix()
    {
        string before = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(MatrixPath)));

        Run(SourcePath, MatrixPath, MatrixPath, out string diagnostics).ShouldNotBe(0);

        diagnostics.ShouldContain("must not alias", Case.Insensitive);
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(MatrixPath))).ShouldBe(before);
    }

    [Fact]
    public void GeneratorAcceptsExplicitActiveV1OverlayAndRejectsOutputAlias()
    {
        string output = NewTempPath("candidate-explicit-active-v1.yaml");

        Run(SourcePath, MatrixPath, output, out string diagnostics, ActiveV1Path).ShouldBe(0, diagnostics);
        File.ReadAllBytes(output).ShouldBe(File.ReadAllBytes(CandidatePath));

        string before = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(ActiveV1Path)));
        Run(SourcePath, MatrixPath, ActiveV1Path, out string aliasDiagnostics, ActiveV1Path).ShouldNotBe(0);
        aliasDiagnostics.ShouldContain("must not alias", Case.Insensitive);
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(ActiveV1Path))).ShouldBe(before);
    }

    [Fact]
    public void RuntimeCatalogGeneratorReproducesTheCommittedCatalogByteForByte()
    {
        string output = NewTempPath("Pd10V2RuntimeResponseCatalog.g.cs");

        RunRuntimeCatalog(CandidatePath, output, out string diagnostics).ShouldBe(0, diagnostics);

        File.ReadAllBytes(output).ShouldBe(File.ReadAllBytes(RuntimeCatalogPath));
    }

    [Fact]
    public void GeneratorRejectsDuplicateMethodAndCandidateRoute()
    {
        string matrix = NewTempPath("authorization-matrix.md");
        string text = File.ReadAllText(MatrixPath);
        const string original = "| `GetEffectivePermissions` | GET | `/api/v2/folders/{folderId}/effective-permissions` |";
        const string duplicate = "| `GetEffectivePermissions` | GET | `/api/v2/folders/{folderId}/lifecycle-status` |";
        text.ShouldContain(original);
        File.WriteAllText(matrix, text.Replace(original, duplicate, StringComparison.Ordinal));

        Run(SourcePath, matrix, NewTempPath("candidate.yaml"), out string diagnostics).ShouldNotBe(0);

        diagnostics.ShouldContain("Duplicate generated route", Case.Sensitive);
    }

    [Fact]
    public void GeneratorRejectsDuplicateMatrixOperationBeforeInsertion()
    {
        string matrix = NewTempPath("authorization-matrix.md");
        string text = File.ReadAllText(MatrixPath);
        string row = text.Split('\n').Single(line => line.StartsWith("| `GetEffectivePermissions` |", StringComparison.Ordinal));
        File.WriteAllText(matrix, text.Replace(row, row + Environment.NewLine + row, StringComparison.Ordinal));

        Run(SourcePath, matrix, NewTempPath("candidate.yaml"), out string diagnostics).ShouldNotBe(0);

        diagnostics.ShouldContain("Duplicate operation row", Case.Sensitive);
    }

    private static int Run(string source, string matrix, string output, out string diagnostics, string? activeV1 = null)
    {
        ProcessStartInfo startInfo = new("python3")
        {
            WorkingDirectory = RepositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(GeneratorPath);
        startInfo.ArgumentList.Add("--source");
        startInfo.ArgumentList.Add(source);
        startInfo.ArgumentList.Add("--matrix");
        startInfo.ArgumentList.Add(matrix);
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(output);
        if (!string.IsNullOrWhiteSpace(activeV1))
        {
            startInfo.ArgumentList.Add("--active-v1");
            startInfo.ArgumentList.Add(activeV1);
        }

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the PD10 v2 generator.");
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        diagnostics = stdout + stderr;
        return process.ExitCode;
    }

    private static int RunRuntimeCatalog(string contract, string output, out string diagnostics)
    {
        ProcessStartInfo startInfo = new("python3")
        {
            WorkingDirectory = RepositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(RuntimeCatalogGeneratorPath);
        startInfo.ArgumentList.Add("--contract");
        startInfo.ArgumentList.Add(contract);
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(output);

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the PD10 v2 runtime catalog generator.");
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        diagnostics = stdout + stderr;
        return process.ExitCode;
    }

    private static string NewTempPath(string fileName)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"pd10-v2-generator-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, fileName);
    }

    private static string FindRepositoryRoot()
        => RepositoryTestPaths.FindRoot()
            ?? throw new DirectoryNotFoundException("Could not locate Hexalith.Folders repository root.");
}

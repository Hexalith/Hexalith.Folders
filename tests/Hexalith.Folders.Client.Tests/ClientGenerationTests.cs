using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using System.Diagnostics;
using System.Net;
using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Client.Generation.Shared;
using Hexalith.Folders.Client.Idempotency;
using Hexalith.Folders.Client.Serialization;
using Hexalith.Folders.Parity.Testing;
using Hexalith.Folders.Testing.Paths;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Shouldly;
using Xunit;
using YamlDotNet.RepresentationModel;
using static Hexalith.Folders.Client.Generation.Shared.YamlContractLoader;

namespace Hexalith.Folders.Client.Tests;

public sealed partial class ClientGenerationTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();
    private static readonly string BuildConfiguration = typeof(ClientGenerationTests).Assembly
        .GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly does not declare its build configuration.");

    [Fact]
    public void CanonicalErrorCodeNumberingIsPinned()
    {
        string actual = string.Join('\n', Enum.GetValues<CanonicalErrorCode>().Select(code => $"{code}={(int)code}"));
        actual.ShouldBe("""
Acl_entry_id_mismatch=0
Archive_state_unsupported=1
Authentication_required=2
Authorization_revocation_detected=3
C4_input_limit_exceeded=4
C4_query_timeout=5
C4_range_limit_exceeded=6
C4_response_budget_exceeded=7
Commit_failed=8
Concurrency_conflict=9
Content_evidence_invalid=10
Cursor_tampered=11
D9_inline_limit_exceeded=12
Dirty_workspace=13
Duplicate_binding=14
Evidence_unavailable=15
File_content_limit_exceeded=16
File_policy_unavailable=17
Filter_not_yet_supported=18
Idempotency_admission_unavailable=19
Idempotency_conflict=20
Idempotency_key_expired=21
Idempotency_key_not_allowed=22
Input_limit_exceeded=23
Invalid_pagination=24
Invalid_sort=25
Lock_expired=26
Projection_stale=27
Projection_unavailable=28
Provider_failure_known=29
Provider_rate_limited=30
Provider_readiness_failed=31
Provider_unavailable=32
Query_timeout=33
Range_reversed=34
Range_unsatisfiable=35
Read_model_unavailable=36
Reconciliation_required=37
Repository_conflict=38
Resource_unavailable=39
Response_limit_exceeded=40
State_transition_invalid=41
Tampered_cursor_or_changed_filter=42
Unknown_provider_outcome=43
Unsupported_archive_reason_code=44
Unsupported_provider_capability=45
Unsupported_read_consistency=46
Unsupported_request_schema_version=47
Validation_error=48
Workspace_locked=49
Workspace_preparation_failed=50
Confidential_operation_not_durable=51
Lock_not_owned=52
Endpoint_destination_prohibited=53
""");
    }

    [Fact]
    public void NswagConfigurationUsesContractSpineAsOnlyInput()
    {
        string configurationPath = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "nswag.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(configurationPath));

        JsonElement fromDocument = document.RootElement
            .GetProperty("documentGenerator")
            .GetProperty("fromDocument");
        JsonElement generator = document.RootElement
            .GetProperty("codeGenerators")
            .GetProperty("openApiToCSharpClient");

        fromDocument.GetProperty("url").GetString().ShouldBe("../../src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml");
        fromDocument.TryGetProperty("newLineBehavior", out _).ShouldBeFalse();
        generator.GetProperty("newLineBehavior").GetString().ShouldBe("LF");
        generator.GetProperty("output").GetString().ShouldBe("Generated/HexalithFoldersClient.g.cs");
        generator.GetProperty("namespace").GetString().ShouldBe("Hexalith.Folders.Client.Generated");
        generator.GetProperty("injectHttpClient").GetBoolean().ShouldBeTrue();
        generator.GetProperty("disposeHttpClient").GetBoolean().ShouldBeFalse();
        generator.GetProperty("generateSyncMethods").GetBoolean().ShouldBeFalse();
        generator.GetProperty("generateClientInterfaces").GetBoolean().ShouldBeTrue();
        generator.GetProperty("generateExceptionClasses").GetBoolean().ShouldBeTrue();
        generator.GetProperty("requiredPropertiesMustBeDefined").GetBoolean().ShouldBeFalse(
            "problem-only Required.Always enforcement is applied by the deterministic postprocessor without changing request DTO compatibility");
        generator.GetProperty("useBaseUrl").GetBoolean().ShouldBeFalse();
        generator.GetProperty("excludedTypeNames").EnumerateArray()
            .Select(item => item.GetString()).ShouldBe(["MutateFilesRequest", "MutateFilesRequestRequestSchemaVersion"]);
        typeof(CreateFolderRequest).Assembly.GetType("Hexalith.Folders.Client.Generated.MutateFilesRequest").ShouldBeNull(
            "the canonical internal batch shape must not become a public SDK type");
    }

    [Fact]
    public void GeneratedOutputCarriesStableSafeProvenance()
    {
        string generatedPath = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersIdempotencyHelpers.g.cs");
        string generated = File.ReadAllText(generatedPath);

        generated.ShouldContain("<auto-generated />");
        generated.ShouldContain("ContractSpineSha256");
        generated.ShouldContain("GenerationConfigurationSha256");
        generated.ShouldContain("GeneratedHelpersSha256");
        generated.ShouldNotContain(RepositoryRoot, Case.Insensitive);
        generated.ShouldNotContain("https://", Case.Insensitive);
        generated.ShouldNotContain("provider_token", Case.Insensitive);
        generated.ShouldNotContain("credential_material", Case.Insensitive);
    }

    [Fact]
    public void RequiredNonNullableEnumFieldsDoNotEmitNullChecks()
    {
        string contractPath = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v1.yaml");
        YamlMappingNode root = LoadYaml(contractPath);
        YamlMappingNode pathMetadata = RequiredMapping(RequiredMapping(RequiredMapping(root, "components"), "schemas"), "PathMetadata");
        ReadStringSequence(pathMetadata, "required").ShouldContain("pathPolicyClass");
        YamlMappingNode pathPolicyClassSchema = RequiredMapping(RequiredMapping(pathMetadata, "properties"), "pathPolicyClass");
        RequiredScalar(pathPolicyClassSchema, "type").ShouldBe("string");
        ReadStringSequence(pathPolicyClassSchema, "enum").ShouldNotBeEmpty();

        PropertyInfo pathPolicyClass = typeof(PathMetadata).GetProperty(nameof(PathMetadata.PathPolicyClass)).ShouldNotBeNull();
        pathPolicyClass.PropertyType.ShouldBe(typeof(PathMetadataPathPolicyClass));
        Nullable.GetUnderlyingType(pathPolicyClass.PropertyType).ShouldBeNull();

        string generatedPath = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersIdempotencyHelpers.g.cs");
        string generated = File.ReadAllText(generatedPath);
        generated.ShouldContain("new IdempotencyField(\"path_policy_class\", PathMetadata is not null, PathMetadata?.PathPolicyClass),");
        generated.ShouldNotContain("PathMetadata.PathPolicyClass is not null");
    }

    [Fact]
    public void MutatingRequestsExposeIdempotencyHelpersAndQueriesDoNot()
    {
        OpenApiOperation[] operations = LoadOperations().ToArray();
        Assembly clientAssembly = typeof(CreateFolderRequest).Assembly;

        foreach (IGrouping<string, OpenApiOperation> group in operations.Where(o => o.IdempotencyFields.Count > 0).Where(o => o.RequestSchema is not null).GroupBy(
            o => o.RequestSchema is "AddFileRequest" or "ChangeFileRequest" or "RemoveFileRequest" ? "FileMutationRequest" : o.RequestSchema!,
            StringComparer.Ordinal))
        {
            Type type = clientAssembly.GetType("Hexalith.Folders.Client.Generated." + group.Key).ShouldNotBeNull();
            MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public).Where(m => m.Name == "ComputeIdempotencyHash").ToArray();
            methods.Length.ShouldBe(1, group.Key);
            methods[0].ReturnType.ShouldBe(typeof(string), group.Key);

            OpenApiParameter[] expectedSpineParameters = group
                .SelectMany(o => o.Parameters.Where(p => o.IdempotencyFields.Contains(p.Field, StringComparer.Ordinal)))
                .GroupBy(p => p.Field, StringComparer.Ordinal)
                .Select(g => g.OrderBy(p => p.Name, StringComparer.Ordinal).First())
                .ToArray();
            string[] expectedParameterTypes = expectedSpineParameters.Select(_ => typeof(string).FullName!).ToArray();
            string[] expectedParameterNames = expectedSpineParameters.Select(p => ToCamelCase(p.Field)).ToArray();

            ParameterInfo[] actualParameters = methods[0].GetParameters();
            actualParameters.Select(p => p.ParameterType.FullName).ToArray().ShouldBe(expectedParameterTypes, group.Key);
            actualParameters.Select(p => p.Name).ToArray().ShouldBe(expectedParameterNames, group.Key + " parameter names must match spine path-parameter declaration order");
        }

        foreach (string schema in operations.Where(o => o.IdempotencyFields.Count == 0).Select(o => o.RequestSchema).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            Type type = clientAssembly.GetType("Hexalith.Folders.Client.Generated." + schema).ShouldNotBeNull();
            type.GetMethods(BindingFlags.Instance | BindingFlags.Public).Any(m => m.Name == "ComputeIdempotencyHash").ShouldBeFalse(schema);
        }
    }

    [Fact]
    public void BranchRefPolicyHelperUsesDeclaredSpineFields()
    {
        var request = new BranchRefPolicyRequest
        {
            AllowedRefPatterns = ["branch_ref_main"],
            DefaultRef = "branch_ref_main",
            PolicyRef = "branch_ref_default",
            ProtectedRefPatterns = ["branch_ref_release"],
            RepositoryBindingId = "repository_binding_01HZY7Z6N7J4Q2X8Y9V0RBI001",
            RequestSchemaVersion = BranchRefPolicyRequestRequestSchemaVersion.V2,
        };

        request.ComputeIdempotencyHash("folder_01HZY7Z6N7J4Q2X8Y9V0FLD001").ShouldBe(ExpectedHash(
            "operation=ConfigureBranchRefPolicy",
            "field=branch_ref_policy.allowed_ref_patterns;present=true;value=j:[\"branch_ref_main\"]",
            "field=branch_ref_policy.default_ref;present=true;value=s:branch_ref_main",
            "field=branch_ref_policy.policy_ref;present=true;value=s:branch_ref_default",
            "field=branch_ref_policy.protected_ref_patterns;present=true;value=j:[\"branch_ref_release\"]",
            "field=folder_id;present=true;value=s:folder_01HZY7Z6N7J4Q2X8Y9V0FLD001",
            "field=repository_binding_id;present=true;value=s:repository_binding_01HZY7Z6N7J4Q2X8Y9V0RBI001"));
    }

    [Fact]
    public void FileMutationKindWireValuesMatchTheContract()
    {
        YamlMappingNode schemas = RequiredMapping(RequiredMapping(LoadInputValidationContract(), "components"), "schemas");
        YamlMappingNode kind = RequiredMapping(RequiredMapping(RequiredMapping(schemas, "FileMutationRequest"), "properties"), "fileOperationKind");
        string?[] wireValues = typeof(FileMutationRequestFileOperationKind).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => field.GetCustomAttribute<EnumMemberAttribute>()?.Value)
            .Order(StringComparer.Ordinal)
            .ToArray();
        wireValues.ShouldBe(ReadStringSequence(kind, "enum").Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void FileMutationHashReportsUnsupportedKindDirectly()
    {
        const int unsupportedKind = 999;
        FileMutationRequest validMutation = CreateFileMutation(
            FileMutationRequestFileOperationKind.Add,
            FileMutationRequestTransportOperation.PutFileInline);
        CreateFolderRequest validCreate = new() { RequestSchemaVersion = CreateFolderRequestRequestSchemaVersion.V2 };
        string mutationHash = validMutation.ComputeIdempotencyHash("workspace", "task");
        string createHash = validCreate.ComputeIdempotencyHash();
        FileMutationRequest request = new() { FileOperationKind = (FileMutationRequestFileOperationKind)unsupportedKind };

        InvalidOperationException error = Should.Throw<InvalidOperationException>(() => request.ComputeIdempotencyHash("workspace", "task"));

        error.Message.ShouldBe("Unsupported file operation kind '999'.");
        validMutation.ComputeIdempotencyHash("workspace", "task").ShouldBe(mutationHash);
        validCreate.ComputeIdempotencyHash().ShouldBe(createHash);
    }

    [Theory]
    [InlineData(FileMutationRequestFileOperationKind.Add, "sha256:ca55f3bb79efabfb43d6282813f63fcb77ccb3782785861e48357ecfd782bccd")]
    [InlineData(FileMutationRequestFileOperationKind.Change, "sha256:b5855ed47bfddc0bd1833f42cfbe908eef6a1b781dfe243bc27cd12729b07e42")]
    [InlineData(FileMutationRequestFileOperationKind.Remove, "sha256:8524370bca858aaece3a104c30f8f0896e61b5d1e295d061f8fa5b896410c700")]
    public void FileMutationHashRequiresDeclaredNfcWithoutRewritingAcceptedMetadata(
        FileMutationRequestFileOperationKind kind,
        string expectedHash)
    {
        bool remove = kind == FileMutationRequestFileOperationKind.Remove;
        FileMutationRequest request = CreateFileMutation(kind, remove
            ? FileMutationRequestTransportOperation.MetadataOnlyRemoval
            : FileMutationRequestTransportOperation.PutFileInline);
        request.ContentHashReference = remove
            ? null
            : "hashref_e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
        if (!remove)
        {
            request.ByteLength = 0;
            request.InlineContent = new PutFileInline { MediaType = "text/plain", ContentBytes = "" };
        }

        request.PathMetadata.DisplayName = "Cafe\u0301.txt";
        Should.Throw<JsonSerializationException>(() => request.ComputeIdempotencyHash("workspace", "task"))
            .Message.ShouldBe("Path metadata must use NFC.");
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(request));

        request.PathMetadata.DisplayName = "Caf\u00e9.txt";
        request.ComputeIdempotencyHash("workspace", "task").ShouldBe(expectedHash);
        _ = JsonConvert.SerializeObject(request);
        request.ComputeIdempotencyHash("workspace", "task").ShouldBe(expectedHash);
        request.PathMetadata.DisplayName.ShouldBe("Caf\u00e9.txt");

        request.PathMetadata.NormalizedPath = "Cafe\u0301.txt";
        Should.Throw<JsonSerializationException>(() => request.ComputeIdempotencyHash("workspace", "task"));
    }

    [Theory]
    [InlineData(typeof(PathMetadata))]
    [InlineData(typeof(VisiblePathMetadata))]
    [InlineData(typeof(ContentAllowedPathMetadata))]
    public void DecodedPathMetadataRequiresDeclaredNfc(Type metadataType)
    {
        const string composed = """
            {"normalizedPath":"docs/readme.md","displayName":"Caf\u00e9.txt","pathPolicyClass":"content_allowed","unicodeNormalization":"NFC"}
            """;
        string decomposed = composed.Replace(@"\u00e9", @"e\u0301", StringComparison.Ordinal);

        JsonConvert.DeserializeObject(composed, metadataType).ShouldNotBeNull();
        Should.Throw<JsonSerializationException>(() => JsonConvert.DeserializeObject(decomposed, metadataType))
            .Message.ShouldBe("Path metadata must use NFC.");
    }

    [Theory]
    [InlineData(FileMutationRequestFileOperationKind.Add, "AddFile")]
    [InlineData(FileMutationRequestFileOperationKind.Change, "ChangeFile")]
    [InlineData(FileMutationRequestFileOperationKind.Remove, "RemoveFile")]
    public void FileMutationHelperSeparatesAddChangeAndRemove(FileMutationRequestFileOperationKind kind, string operationId)
    {
        OpenApiOperation operation = LoadOperations().Single(o => o.OperationId == operationId);
        YamlMappingNode schemas = RequiredMapping(RequiredMapping(LoadInputValidationContract(), "components"), "schemas");
        YamlMappingNode requestSchema = RequiredMapping(schemas, operation.RequestSchema!);
        YamlMappingNode kindProperty = ((YamlSequenceNode)requestSchema.Children[new YamlScalarNode("allOf")]).Children
            .Cast<YamlMappingNode>()
            .Where(branch => branch.Children.ContainsKey(new YamlScalarNode("properties")))
            .Select(branch => RequiredMapping(branch, "properties"))
            .Where(properties => properties.Children.ContainsKey(new YamlScalarNode("fileOperationKind")))
            .Select(properties => RequiredMapping(properties, "fileOperationKind"))
            .Single();
        string wireKind = ReadStringSequence(kindProperty, "enum").Single();
        const string workspaceId = "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001";
        const string taskId = "task_01HZY7Z6N7J4Q2X8Y9V0TSK001";
        var request = CreateFileMutation(kind, kind == FileMutationRequestFileOperationKind.Remove
            ? FileMutationRequestTransportOperation.MetadataOnlyRemoval
            : FileMutationRequestTransportOperation.PutFileInline);
        List<IdempotencyField> fields = [];
        if (operation.IdempotencyFields.Contains("content_hash_reference"))
        {
            fields.Add(new("content_hash_reference", true, request.ContentHashReference));
        }

        fields.AddRange([
            new("expected_file_version", true, request.ExpectedFileVersion),
            new("expected_lock_fence", true, request.ExpectedLockFence),
            new("file_operation_kind", true, wireKind),
            new("operation_id", true, request.OperationId),
        ]);
        if (operation.IdempotencyFields.Contains("owner_file_id"))
            fields.Add(new("owner_file_id", request.OwnerFileId is not null, request.OwnerFileId));
        fields.AddRange([
            new("path_metadata", true, request.PathMetadata),
            new("path_policy_class", true, request.PathMetadata.PathPolicyClass),
            new("task_id", true, taskId),
            new("workspace_id", true, workspaceId),
        ]);
        request.ComputeIdempotencyHash(workspaceId, taskId).ShouldBe(HexalithIdempotencyHasher.Compute(operationId, fields, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(FileMutationRequestFileOperationKind.Add)]
    [InlineData(FileMutationRequestFileOperationKind.Change)]
    [InlineData(FileMutationRequestFileOperationKind.Remove)]
    public void ConcreteFileMutationHashUsesWireKindBeforeAndAfterSerialization(FileMutationRequestFileOperationKind kind)
    {
        FileMutationRequest request = kind switch
        {
            FileMutationRequestFileOperationKind.Add => new AddFileRequest(),
            FileMutationRequestFileOperationKind.Change => new ChangeFileRequest(),
            FileMutationRequestFileOperationKind.Remove => new RemoveFileRequest(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        bool remove = kind == FileMutationRequestFileOperationKind.Remove;
        var expected = CreateFileMutation(kind, remove
            ? FileMutationRequestTransportOperation.MetadataOnlyRemoval
            : FileMutationRequestTransportOperation.PutFileInline);
        request.ExpectedLockFence = expected.ExpectedLockFence;
        request.RequestSchemaVersion = expected.RequestSchemaVersion;
        request.OperationId = expected.OperationId = "operation_01HZY7Z6N7J4Q2X8";
        request.PathMetadata = expected.PathMetadata;
        request.TransportOperation = expected.TransportOperation;
        if (!remove)
        {
            request.ContentHashReference = expected.ContentHashReference = "hashref_e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
            request.ByteLength = 0;
            request.InlineContent = new PutFileInline { MediaType = "text/plain", ContentBytes = "" };
        }

        string hash = expected.ComputeIdempotencyHash("workspace", "task");
        request.ComputeIdempotencyHash("workspace", "task").ShouldBe(hash);
        _ = JsonConvert.SerializeObject(request);
        request.ComputeIdempotencyHash("workspace", "task").ShouldBe(hash);
    }

    [Fact]
    public void CreateFolderHelperUsesDeclaredLexicographicFields()
    {
        var request = new CreateFolderRequest
        {
            FolderMetadata = new FolderMetadata
            {
                DisplayName = "Synthetic Folder",
            },
            ParentFolderId = null,
            ParentFolderIdSpecified = true,
            RequestSchemaVersion = CreateFolderRequestRequestSchemaVersion.V2,
        };

        request.ComputeIdempotencyHash().ShouldBe(ExpectedHash(
            "operation=CreateFolder",
            "field=folder_metadata.display_name;present=true;value=s:Synthetic Folder",
            "field=parent_folder_id;present=true;value=null",
            "field=request_schema_version;present=true;value=s:v2"));
    }

    [Fact]
    public void CreateRepositoryBackedFolderHelperIncludesExistingFolderIdentity()
    {
        var request = new CreateRepositoryBackedFolderRequest
        {
            BranchRefPolicy = new BranchRefPolicyRequest
            {
                PolicyRef = "branch_ref_default",
                RepositoryBindingId = "repository_binding_01HZY7Z6N7J4Q2X8Y9V0RBI001",
            },
            FolderId = "folder_01HZY7Z6N7J4Q2X8Y9V0FLD001",
            FolderMetadata = new FolderMetadata
            {
                DisplayName = "Synthetic Folder",
            },
            ProviderBindingRef = "provider_binding_01HZY7Z6N7J4Q2X8Y9V0PBR001",
            RepositoryProfileRef = "repository_profile_01HZY7Z6N7J4Q2X8Y9V0RPF001",
            RequestSchemaVersion = CreateRepositoryBackedFolderRequestRequestSchemaVersion.V2,
        };

        request.ComputeIdempotencyHash().ShouldBe(ExpectedHash(
            "operation=CreateRepositoryBackedFolder",
            "field=branch_ref_policy.policy_ref;present=true;value=s:branch_ref_default",
            "field=branch_ref_policy.repository_binding_id;present=true;value=s:repository_binding_01HZY7Z6N7J4Q2X8Y9V0RBI001",
            "field=folder_id;present=true;value=s:folder_01HZY7Z6N7J4Q2X8Y9V0FLD001",
            "field=folder_metadata.display_name;present=true;value=s:Synthetic Folder",
            "field=provider_binding_ref;present=true;value=s:provider_binding_01HZY7Z6N7J4Q2X8Y9V0PBR001",
            "field=repository_profile_ref;present=true;value=s:repository_profile_01HZY7Z6N7J4Q2X8Y9V0RPF001"));
    }

    [Fact]
    public void NullAndOmittedValuesProduceDifferentCanonicalHashes()
    {
        var nullParent = new CreateFolderRequest
        {
            FolderMetadata = new FolderMetadata
            {
                DisplayName = "Synthetic Folder",
            },
            ParentFolderId = null,
            ParentFolderIdSpecified = true,
            RequestSchemaVersion = CreateFolderRequestRequestSchemaVersion.V2,
        };

        var omittedParent = new CreateFolderRequest
        {
            FolderMetadata = new FolderMetadata
            {
                DisplayName = "Synthetic Folder",
            },
            RequestSchemaVersion = CreateFolderRequestRequestSchemaVersion.V2,
        };

        nullParent.ComputeIdempotencyHash().ShouldNotBe(omittedParent.ComputeIdempotencyHash());
    }

    [Fact]
    public void FileMutationHelpersIgnoreRawContentAndLocalPaths()
    {
        FileMutationRequest first = CreateFileMutation(FileMutationRequestFileOperationKind.Add, FileMutationRequestTransportOperation.PutFileInline);
        FileMutationRequest second = CreateFileMutation(first.FileOperationKind, first.TransportOperation);

        first.ComputeIdempotencyHash("workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001")
            .ShouldBe(second.ComputeIdempotencyHash("workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001", "task_01HZY7Z6N7J4Q2X8Y9V0TSK001"));
    }

    [Fact]
    public void StaleGeneratedOutputDetectionUsesAllContentHashes()
    {
        HexalithFoldersGeneratedArtifacts.VerifyCurrentDetailed(RepositoryRoot).IsCurrent.ShouldBeTrue();
        HexalithFoldersGeneratedArtifacts.VerifyCurrent("relative-root").ShouldBeFalse();

        string spine = File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml"));
        string configuration = File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "nswag.json"));
        string helpers = File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersIdempotencyHelpers.g.cs"));

        HexalithFoldersGeneratedArtifacts.IsCurrent(spine + "\n# controlled stale-output test", configuration, helpers).ShouldBeFalse();
        HexalithFoldersGeneratedArtifacts.IsCurrent(spine, configuration.Replace("LF", "CRLF", StringComparison.Ordinal), helpers).ShouldBeFalse();
        HexalithFoldersGeneratedArtifacts.IsCurrent(spine, configuration, helpers + "\n// controlled stale-output test").ShouldBeFalse();
    }

    [Fact]
    public void VerifyCurrentDetectsClientDriftAndReportsRelativePathsForMissingInputs()
    {
        string[] inputs =
        [
            "src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml",
            "src/Hexalith.Folders.Client/nswag.json",
            "src/Hexalith.Folders.Client/Generated/HexalithFoldersIdempotencyHelpers.g.cs",
            "src/Hexalith.Folders.Client/Generated/HexalithFoldersClient.g.cs",
        ];
        WithInputValidationDirectory(temp =>
        {
            string checkout = Directory.CreateDirectory(Path.Combine(temp, "checkout")).FullName;
            string rootAlias = Path.Combine(checkout, ".");
            string? symbolicRoot = null;
            if (!OperatingSystem.IsWindows())
            {
                symbolicRoot = Directory.CreateSymbolicLink(Path.Combine(temp, "linked-checkout"), checkout).FullName;
            }

            var missingDirectory = HexalithFoldersGeneratedArtifacts.VerifyCurrentDetailed(rootAlias);
            missingDirectory.IsCurrent.ShouldBeFalse();
            (missingDirectory.Diagnostic == $"DirectoryNotFoundException: {inputs[0]}").ShouldBeTrue();
            if (symbolicRoot is not null)
            {
                HexalithFoldersGeneratedArtifacts.VerifyCurrentDetailed(symbolicRoot).ShouldBe(missingDirectory);
            }

            foreach (string input in inputs)
            {
                string target = Path.Combine(checkout, input);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(RepositoryRoot, input), target);
            }

            string client = Path.Combine(checkout, inputs[^1]);
            string source = NormalizeLineEndings(File.ReadAllText(client));
            File.WriteAllText(client, source.Replace("\n", "\r\n", StringComparison.Ordinal));
            HexalithFoldersGeneratedArtifacts.VerifyCurrent(rootAlias).ShouldBeTrue();
            if (symbolicRoot is not null)
            {
                HexalithFoldersGeneratedArtifacts.VerifyCurrent(symbolicRoot).ShouldBeTrue();
            }

            string helperPath = Path.Combine(checkout, inputs[2]);
            string helpers = File.ReadAllText(helperPath);
            string expectedDigest = HexalithFoldersGeneratedArtifacts.GeneratedHelpersSha256;
            string wrongDigest = (expectedDigest[0] == '0' ? "1" : "0") + expectedDigest[1..];
            foreach ((string value, string diagnostic) in new[]
            {
                (wrongDigest, "mismatched GeneratedHelpersSha256 constant"),
                ("__GENERATED_HELPERS_SHA256__", "GeneratedHelpersSha256 placeholder"),
            })
            {
                string changed = helpers.Replace($"GeneratedHelpersSha256 = \"{expectedDigest}\"", $"GeneratedHelpersSha256 = \"{value}\"", StringComparison.Ordinal);
                changed.ShouldNotBe(helpers);
                File.WriteAllText(helperPath, changed);
                var verification = HexalithFoldersGeneratedArtifacts.VerifyCurrentDetailed(rootAlias);
                verification.IsCurrent.ShouldBeFalse();
                verification.Diagnostic.ShouldContain(diagnostic);
                HexalithFoldersGeneratedArtifacts.IsCurrent(File.ReadAllText(Path.Combine(checkout, inputs[0])),
                    File.ReadAllText(Path.Combine(checkout, inputs[1])), changed).ShouldBeTrue();
            }

            File.WriteAllText(helperPath, helpers);
            File.AppendAllText(client, "\r\n// controlled client drift");
            HexalithFoldersGeneratedArtifacts.VerifyCurrent(rootAlias).ShouldBeFalse();
            HexalithFoldersGeneratedArtifacts.VerifyCurrentDetailed(rootAlias).Diagnostic
                .ShouldBe("generated client content hash does not match SDK generation output");

            foreach (string input in inputs.Reverse())
            {
                File.Delete(Path.Combine(checkout, input));
                var missingFile = HexalithFoldersGeneratedArtifacts.VerifyCurrentDetailed(rootAlias);
                missingFile.IsCurrent.ShouldBeFalse();
                (missingFile.Diagnostic == $"FileNotFoundException: {input}").ShouldBeTrue();
            }
        });
    }

    [Fact]
    public void GeneratedClientAndHelpersMatchIsolatedRegeneration()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "hexalith-folders-golden-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            string project = RestoreIsolatedGenerationProject(tempRoot);

            ProcessResult generation = RunIsolatedGeneration(project, tempRoot, "Debug", 240_000);
            generation.ExitCode.ShouldBe(0, RedactDiagnosticOutput(generation.Output, tempRoot));

            string generatedClient = Path.Combine(tempRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersClient.g.cs");
            string generatedHelpers = Path.Combine(tempRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersIdempotencyHelpers.g.cs");
            string expectedClient = NormalizeLineEndings(File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersClient.g.cs")));
            string expectedHelpers = NormalizeLineEndings(File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generated", "HexalithFoldersIdempotencyHelpers.g.cs")));
            NormalizeLineEndings(File.ReadAllText(generatedClient)).ShouldBe(expectedClient);
            NormalizeLineEndings(File.ReadAllText(generatedHelpers)).ShouldBe(expectedHelpers);

            File.AppendAllText(generatedClient, "\n// locally edited client");
            File.SetLastWriteTimeUtc(generatedHelpers, DateTime.UnixEpoch);
            generation = RunIsolatedGeneration(project, tempRoot, "Debug", 240_000);
            generation.ExitCode.ShouldBe(0, RedactDiagnosticOutput(generation.Output, tempRoot));
            NormalizeLineEndings(File.ReadAllText(generatedClient)).ShouldBe(expectedClient);
            NormalizeLineEndings(File.ReadAllText(generatedHelpers)).ShouldBe(expectedHelpers);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void RepositoryRootUsesWorkingDirectoryWhenAssemblyAndApplicationPathsAreEmpty()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "hexalith-folders-root-" + Guid.NewGuid().ToString("N"));
        string workingDirectory = Path.Combine(tempRoot, "tests", "bin", "published");
        Directory.CreateDirectory(workingDirectory);
        try
        {
            File.WriteAllText(Path.Combine(tempRoot, "Hexalith.Folders.slnx"), "<Solution />");

            LocateRepositoryRoot(string.Empty, string.Empty, () => workingDirectory).ShouldBe(tempRoot);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void HelperGenerationTargetRegeneratesWhenContractSpineChanges()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "hexalith-folders-generation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            string project = RestoreIsolatedGenerationProject(tempRoot);
            string contract = Path.Combine(tempRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml");
            File.AppendAllText(contract, "\n# controlled regeneration input change\n", Encoding.UTF8);

            ProcessResult generation = RunIsolatedGeneration(project, tempRoot, "Debug", 120_000);
            generation.ExitCode.ShouldBe(0, RedactDiagnosticOutput(generation.Output, tempRoot));

            string generated = Path.Combine("src", "Hexalith.Folders.Client", "Generated");
            string client = "HexalithFoldersClient.g.cs";
            string helpers = "HexalithFoldersIdempotencyHelpers.g.cs";
            File.ReadAllBytes(Path.Combine(tempRoot, generated, client)).ShouldBe(File.ReadAllBytes(Path.Combine(RepositoryRoot, generated, client)));
            File.ReadAllText(Path.Combine(tempRoot, generated, helpers)).ShouldNotBe(File.ReadAllText(Path.Combine(RepositoryRoot, generated, helpers)));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void GeneratorFailsClosedBeforeWritingHelpersWhenClientShapeDrifts()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "hexalith-folders-postprocess-drift-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            string client = Path.Combine(tempRoot, "HexalithFoldersClient.g.cs");
            string output = Path.Combine(tempRoot, "HexalithFoldersIdempotencyHelpers.g.cs");
            File.WriteAllText(client, "// deliberately unrecognized generated-client shape\n", Encoding.UTF8);

            string project = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generation", "Hexalith.Folders.Client.Generation.csproj");
            string contract = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml");
            string configuration = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "nswag.json");
            ProcessResult generation = RunProcess(
                "dotnet",
                $"run --project \"{project}\" --configuration \"{BuildConfiguration}\" -- --repository-root \"{RepositoryRoot}\" --contract \"{contract}\" --configuration \"{configuration}\" --output \"{output}\" --client \"{client}\"",
                RepositoryRoot,
                120_000);

            generation.ExitCode.ShouldNotBe(0);
            RedactDiagnosticOutput(generation.Output, tempRoot)
                .ShouldContain("Generated-client range return shape was neither raw nor already post-processed.");
            File.Exists(output).ShouldBeFalse("helper output must not be published after postprocessor drift");
            File.ReadAllText(client).ShouldBe("// deliberately unrecognized generated-client shape\n");
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void OptionalNumericRequestPropertiesAreNullableAndOmitNullOnSerialization()
    {
        typeof(ContextIndexSearchRequest).GetProperty(nameof(ContextIndexSearchRequest.Limit))
            .ShouldNotBeNull()
            .PropertyType.ShouldBe(typeof(int?));
        typeof(FileMutationRequest).GetProperty(nameof(FileMutationRequest.ByteLength))
            .ShouldNotBeNull()
            .PropertyType.ShouldBe(typeof(int?));

        // Required numeric request properties remain non-nullable value types.
        typeof(FileSearchRequest).GetProperty(nameof(FileSearchRequest.Limit))
            .ShouldNotBeNull()
            .PropertyType.ShouldBe(typeof(int));
        typeof(FileGlobRequest).GetProperty(nameof(FileGlobRequest.Limit))
            .ShouldNotBeNull()
            .PropertyType.ShouldBe(typeof(int));
        typeof(FileRangeReadRequest).GetProperty(nameof(FileRangeReadRequest.StartOffset))
            .ShouldNotBeNull()
            .PropertyType.ShouldBe(typeof(long));
        typeof(FileRangeReadRequest).GetProperty(nameof(FileRangeReadRequest.EndOffset))
            .ShouldNotBeNull()
            .PropertyType.ShouldBe(typeof(long));
        typeof(LockWorkspaceRequest).GetProperty(nameof(LockWorkspaceRequest.RequestedLeaseSeconds))
            .ShouldNotBeNull()
            .PropertyType.ShouldBe(typeof(int));

        // Spine-wide check: every non-required non-enum numeric property on any reachable request schema DTO
        // (including nested referenced schemas, allOf branches, $ref-typed numeric properties, type arrays, and oneOf/anyOf nullable numerics) is nullable.
        YamlMappingNode root = LoadInputValidationContract();
        YamlMappingNode components = RequiredMapping(root, "components");
        YamlMappingNode schemas = RequiredMapping(components, "schemas");
        Assembly clientAssembly = typeof(ContextIndexSearchRequest).Assembly;
        HashSet<string> requestSchemaNames = CollectRequestSchemaNamesForTest(root, components, schemas);
        requestSchemaNames.ShouldContain(nameof(ContextIndexSearchRequest));
        requestSchemaNames.ShouldContain(nameof(FileMutationRequest));
        foreach (string schemaName in requestSchemaNames.Order(StringComparer.Ordinal))
        {
            Type? dtoType = clientAssembly.GetType("Hexalith.Folders.Client.Generated." + schemaName);
            if (dtoType is null || !schemas.Children.TryGetValue(new YamlScalarNode(schemaName), out YamlNode? schemaNode))
            {
                continue;
            }

            YamlMappingNode schema = schemaNode.ShouldBeMapping($"schema {schemaName}");
            HashSet<string> required = ReadStringSequence(schema, "required").ToHashSet(StringComparer.Ordinal);
            Dictionary<string, YamlMappingNode> ownProperties = new(StringComparer.Ordinal);
            if (schema.Children.TryGetValue(new YamlScalarNode("properties"), out YamlNode? propertiesNode))
            {
                foreach ((YamlNode propKey, YamlNode propValue) in propertiesNode.ShouldBeMapping($"{schemaName}.properties").Children)
                {
                    string wireName = propKey.ShouldBeScalar($"{schemaName} property").Value ?? string.Empty;
                    ownProperties[wireName] = propValue.ShouldBeMapping($"{schemaName}.{wireName}");
                }
            }

            if (schema.Children.TryGetValue(new YamlScalarNode("allOf"), out YamlNode? allOfNode))
            {
                foreach (YamlNode branchNode in allOfNode.ShouldBeSequence($"{schemaName}.allOf"))
                {
                    if (branchNode is not YamlMappingNode branch)
                    {
                        continue;
                    }

                    required.UnionWith(ReadStringSequence(branch, "required"));
                    if (branch.Children.TryGetValue(new YamlScalarNode("properties"), out YamlNode? branchPropertiesNode))
                    {
                        foreach ((YamlNode propKey, YamlNode propValue) in branchPropertiesNode.ShouldBeMapping($"{schemaName}.allOf.properties").Children)
                        {
                            string wireName = propKey.ShouldBeScalar($"{schemaName} property").Value ?? string.Empty;
                            ownProperties[wireName] = propValue.ShouldBeMapping($"{schemaName}.{wireName}");
                        }
                    }
                }
            }

            foreach ((string wireName, YamlMappingNode propSchema) in ownProperties.OrderBy(static entry => entry.Key, StringComparer.Ordinal))
            {
                if (required.Contains(wireName)
                    || !IsNonEnumNumericSchemaForTest(propSchema, schemas, new HashSet<YamlMappingNode>(ReferenceEqualityComparer.Instance)))
                {
                    continue;
                }

                PropertyInfo property = dtoType.GetProperty(ToPropertyName(wireName)).ShouldNotBeNull($"{schemaName}.{wireName}");
                Nullable.GetUnderlyingType(property.PropertyType).ShouldNotBeNull($"{schemaName}.{wireName} must be nullable");
            }
        }

        var omitted = new ContextIndexSearchRequest
        {
            RequestSchemaVersion = "v2",
            QueryFamily = "semantic_reference_pending",
            QueryText = "needle",
        };
        omitted.Limit.ShouldBeNull();
        JObject omittedJson = JObject.Parse(JsonConvert.SerializeObject(omitted));
        omittedJson.ContainsKey("limit").ShouldBeFalse("omitted optional Limit must not serialize limit:0 or limit:null");

        var zero = new ContextIndexSearchRequest
        {
            RequestSchemaVersion = "v2",
            QueryFamily = "semantic_reference_pending",
            QueryText = "needle",
            Limit = 0,
        };
        JObject zeroJson = JObject.Parse(JsonConvert.SerializeObject(zero));
        zeroJson["limit"]!.Value<int>().ShouldBe(0);

        var negative = new ContextIndexSearchRequest
        {
            RequestSchemaVersion = "v2",
            QueryFamily = "semantic_reference_pending",
            QueryText = "needle",
            Limit = -1,
        };
        JObject negativeJson = JObject.Parse(JsonConvert.SerializeObject(negative));
        negativeJson["limit"]!.Value<int>().ShouldBe(-1);

        var explicitLimit = new ContextIndexSearchRequest
        {
            RequestSchemaVersion = "v2",
            QueryFamily = "semantic_reference_pending",
            QueryText = "needle",
            Limit = 25,
        };
        JObject explicitJson = JObject.Parse(JsonConvert.SerializeObject(explicitLimit));
        explicitJson["limit"]!.Value<int>().ShouldBe(25);

        ContextIndexSearchRequest deserializedOmitted = JsonConvert.DeserializeObject<ContextIndexSearchRequest>(
            """{"requestSchemaVersion":"v2","queryFamily":"semantic_reference_pending","queryText":"needle"}""")
            .ShouldNotBeNull();
        deserializedOmitted.Limit.ShouldBeNull();

        ContextIndexSearchRequest deserializedZero = JsonConvert.DeserializeObject<ContextIndexSearchRequest>(
            """{"requestSchemaVersion":"v2","queryFamily":"semantic_reference_pending","queryText":"needle","limit":0}""")
            .ShouldNotBeNull();
        deserializedZero.Limit.ShouldBe(0);

        ContextIndexSearchRequest deserializedExplicit = JsonConvert.DeserializeObject<ContextIndexSearchRequest>(
            """{"requestSchemaVersion":"v2","queryFamily":"semantic_reference_pending","queryText":"needle","limit":25}""")
            .ShouldNotBeNull();
        deserializedExplicit.Limit.ShouldBe(25);

        Should.Throw<JsonSerializationException>(() => JsonConvert.DeserializeObject<ContextIndexSearchRequest>(
            """{"requestSchemaVersion":"v2","queryFamily":"semantic_reference_pending","queryText":"needle","limit":null}"""));
    }

    [Fact]
    public async Task SearchFolderIndexedFilesClientOmitsNullLimitAndSendsExplicitZero()
    {
        const string validResponseJson = """
            {
              "items": [],
              "limits": {
                "queryFamily": "semantic_reference_pending",
                "configuredLimit": 500,
                "actualCount": 0,
                "actualBytes": 128,
                "elapsedMilliseconds": 1,
                "isTruncated": false,
                "truncatedReason": "not_truncated"
              },
              "freshness": {
                "readConsistency": "eventually_consistent",
                "observedAt": "2026-06-24T11:00:00Z"
              }
            }
            """;

        string? capturedOmittedBody;
        using (StaticResponseHandler handler = new(HttpStatusCode.OK, validResponseJson))
        using (HttpClient httpClient = new(handler) { BaseAddress = new Uri("https://folders.test/") })
        {
            var sdk = new Hexalith.Folders.Client.Generated.Client(httpClient);
            ContextIndexSearchResult result = await sdk.SearchFolderIndexedFilesAsync(
                "folder_01HZY7Z6N7J4Q2X8Y9V0FLD001",
                "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001",
                "correlation_01HZY7Z6N7J4Q2X8Y9V0COR001",
                "task_01HZY7Z6N7J4Q2X8Y9V0TSK001",
                ReadConsistencyClass.Eventually_consistent,
                new ContextIndexSearchRequest
                {
                    RequestSchemaVersion = "v2",
                    QueryFamily = "semantic_reference_pending",
                    QueryText = "needle",
                },
                TestContext.Current.CancellationToken);
            result.Limits.ConfiguredLimit.ShouldBe(500);
            capturedOmittedBody = handler.RequestBody;
        }

        JObject omittedWire = JObject.Parse(capturedOmittedBody.ShouldNotBeNull());
        omittedWire.ContainsKey("limit").ShouldBeFalse();

        string? capturedZeroBody;
        using (StaticResponseHandler handler = new(HttpStatusCode.OK, validResponseJson))
        using (HttpClient httpClient = new(handler) { BaseAddress = new Uri("https://folders.test/") })
        {
            var sdk = new Hexalith.Folders.Client.Generated.Client(httpClient);
            _ = await sdk.SearchFolderIndexedFilesAsync(
                "folder_01HZY7Z6N7J4Q2X8Y9V0FLD001",
                "workspace_01HZY7Z6N7J4Q2X8Y9V0WKS001",
                "correlation_01HZY7Z6N7J4Q2X8Y9V0COR002",
                "task_01HZY7Z6N7J4Q2X8Y9V0TSK001",
                ReadConsistencyClass.Eventually_consistent,
                new ContextIndexSearchRequest
                {
                    RequestSchemaVersion = "v2",
                    QueryFamily = "semantic_reference_pending",
                    QueryText = "needle",
                    Limit = 0,
                },
                TestContext.Current.CancellationToken);
            capturedZeroBody = handler.RequestBody;
        }

        JObject zeroWire = JObject.Parse(capturedZeroBody.ShouldNotBeNull());
        zeroWire["limit"]!.Value<int>().ShouldBe(0);
    }

    [Fact]
    public void CanonicalHasherFailsClosedForMalformedMetadata()
    {
        Should.Throw<InvalidOperationException>(() => HexalithIdempotencyHasher.Compute("Test", [
            new IdempotencyField("z_field", true, "last"),
            new IdempotencyField("a_field", true, "first"),
        ], TestContext.Current.CancellationToken));

        Should.Throw<InvalidOperationException>(() => HexalithIdempotencyHasher.Compute("Test", [
            new IdempotencyField("a_field", true, "first"),
            new IdempotencyField("a_field", true, "duplicate"),
        ], TestContext.Current.CancellationToken));

        Should.Throw<Newtonsoft.Json.JsonReaderException>(() => HexalithIdempotencyHasher.NormalizeJsonText("{\"operation_id\":\"a\",\"operation_id\":\"b\"}"));
    }

    [Fact]
    public void IdempotencyEncodingCorpusIsConsumedForParserPolicyCases()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot, "tests", "fixtures", "idempotency-encoding-corpus.json")));
        JsonElement[] cases = document.RootElement.GetProperty("cases").EnumerateArray().ToArray();

        cases.Select(c => c.GetProperty("category").GetString()).ShouldContain("NFC");
        cases.Select(c => c.GetProperty("category").GetString()).ShouldContain("NFD");
        cases.Select(c => c.GetProperty("category").GetString()).ShouldContain("ULID casing");
        cases.Select(c => c.GetProperty("category").GetString()).ShouldContain("percent-encoding");
        cases.Select(c => c.GetProperty("category").GetString()).ShouldContain("duplicate-json-key");
        cases.All(c => c.GetProperty("synthetic_data_only").GetBoolean()).ShouldBeTrue();
        cases.Any(c => c.GetProperty("contains_payload_material").GetBoolean()).ShouldBeFalse();

        foreach (JsonElement corpusCase in cases)
        {
            AssertCorpusComparison(corpusCase);
        }
    }

    [Theory]
    [InlineData("null", "null")]
    [InlineData("\"null\"", "s:null")]
    [InlineData("true", "b:true")]
    [InlineData("\"true\"", "s:true")]
    [InlineData("false", "b:false")]
    [InlineData("42", "n:42")]
    [InlineData("\"42\"", "s:42")]
    [InlineData("18446744073709551615", "n:18446744073709551615")]
    [InlineData("-9223372036854775808", "n:-9223372036854775808")]
    [InlineData("-9223372036854775809", "j:-9223372036854775809")]
    [InlineData("18446744073709551616", "j:18446744073709551616")]
    [InlineData("1.5", "n:double:3ff8000000000000")]
    [InlineData("[{\"z\":1,\"a\":true},null]", "j:[{\"a\":true,\"z\":1},null]")]
    [InlineData("[null,{\"a\":true,\"z\":1}]", "j:[null,{\"a\":true,\"z\":1}]")]
    [InlineData("{\"when\":\"2000-01-01T01:00:00+01:00\"}", "j:{\"when\":\"2000-01-01T01:00:00+01:00\"}")]
    public void CorpusValuesReachTheHasherWithTheirJsonTypes(string json, string canonicalValue)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        ComputeCorpusHash(document.RootElement).ShouldBe(ExpectedHash(
            "operation=Corpus", "field=synthetic_field;present=true;value=" + canonicalValue));
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("[1e400]")]
    [InlineData("{\"samples\":[-1e400]}")]
    public void CorpusRejectsNumbersThatOverflowBinary64(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        Should.Throw<InvalidOperationException>(() => ComputeCorpusHash(document.RootElement))
            .Message.ShouldContain("finite", Case.Insensitive);
    }

    [Theory]
    [InlineData("equivalent-only-for-a-future-rule")]
    [InlineData("non-equivalent-under-a-future-rule")]
    public void CorpusComparisonsRejectUnrecognizedRules(string classification)
    {
        var corpusCase = System.Text.Json.JsonSerializer.SerializeToElement(new
        {
            id = "unclassified-sample",
            category = "casing",
            equivalence_classification = classification,
            input = "alpha",
            comparison_input = "ALPHA",
        });

        var error = Should.Throw<InvalidOperationException>(() => AssertCorpusComparison(corpusCase));
        error.Message.ShouldContain(classification);
        error.Message.ShouldContain("unclassified-sample");
    }

    [Fact]
    public void ApiExceptionExposesTypedProblemDetails()
    {
        var problem = new ProblemDetails
        {
            Type = "about:blank",
            Title = "Validation failure",
            Category = CanonicalErrorCategory.Validation_error,
            ClientAction = ProblemDetailsClientAction.Revise_request,
            Code = CanonicalErrorCode.Validation_error,
            CorrelationId = "correlation_01HZY7Z6N7J4Q2X8Y9V0COR001",
            Message = "Synthetic validation failure.",
            Retryable = false,
            Status = 400,
            Details = new Details { Visibility = DetailsVisibility.Metadata_only },
        };

        string canonical = JsonConvert.SerializeObject(problem);
        HexalithFoldersOperationContext.Set(
            "POST",
            "api/v2/folders/folder_000000001/workspaces/workspace_000000001/files/add");
        var typed = new HexalithFoldersApiException<ProblemDetails>("message", 400, canonical, new Dictionary<string, IEnumerable<string>>(), problem, null!);
        var reads = new ProblemDetails?[8];
        _ = Parallel.For(0, reads.Length, i => reads[i] = typed.ProblemDetails);
        ProblemDetails projected = reads[0].ShouldNotBeNull();
        projected.Category.ShouldBe(CanonicalErrorCategory.Validation_error);
        reads.ShouldAllBe(value => ReferenceEquals(value, projected));
        typed.ProblemDetailsParseDiagnostic.ShouldBeNull();

        var untyped = new HexalithFoldersApiException("message", 400, canonical, new Dictionary<string, IEnumerable<string>>(), null!);
        untyped.ProblemDetails.ShouldBeNull("raw or arbitrary exception bodies are not declared typed problem results");
        untyped.ProblemDetailsParseDiagnostic.ShouldBe("unsupported_problem_result_type");

        var malformed = new HexalithFoldersApiException("message", 400, "{not valid json", new Dictionary<string, IEnumerable<string>>(), null!);
        malformed.ProblemDetails.ShouldBeNull();
        malformed.ProblemDetailsParseDiagnostic.ShouldNotBeNull();
    }

    [Fact]
    public void GeneratedOq2TypesRejectWrongExactValuesAndMissingPolicyClass()
    {
        (Type type, int status, string category, string code, bool retryable, string action, string visibility, string title, string message)[] exactProblems =
        [
            (typeof(FileSafeResourceUnavailableProblem), 404, "tenant_access_denied", "resource_unavailable", false, "no_action", "redacted", "Access unavailable", "The requested resource is unavailable."),
            (typeof(FileRangeUnsatisfiableProblem), 416, "range_unsatisfiable", "range_unsatisfiable", false, "revise_request", "metadata_only", "Range unsatisfiable", "The requested byte range cannot be satisfied."),
            (typeof(FilePolicyUnavailableProblem), 503, "file_policy_unavailable", "file_policy_unavailable", true, "retry", "redacted", "File policy unavailable", "The file policy cannot be verified for this request."),
            (typeof(FileContentEvidenceInvalidProblem), 400, "validation_error", "content_evidence_invalid", false, "revise_request", "metadata_only", "Content evidence invalid", "The supplied content evidence is not valid."),
            (typeof(FileInlineTransportRequiredProblem), 413, "input_limit_exceeded", "d9_inline_limit_exceeded", true, "revise_request", "metadata_only", "Inline payload too large", "The inline payload exceeds the configured D-9 boundary."),
            (typeof(FileContentLimitExceededProblem), 422, "input_limit_exceeded", "file_content_limit_exceeded", false, "revise_request", "metadata_only", "File content limit exceeded", "The file content exceeds the permitted maximum."),
        ];
        foreach ((Type type, int status, string category, string code, bool retryable, string action, string visibility, string title, string message) in exactProblems)
        {
            string canonical = JsonConvert.SerializeObject(new
            {
                type = "about:blank",
                title,
                status,
                category,
                code,
                message,
                correlationId = "opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3",
                retryable,
                clientAction = action,
                details = new { visibility },
            });
            object exactResult = JsonConvert.DeserializeObject(canonical, type).ShouldNotBeNull(type.Name);
            var exactException = (HexalithFoldersApiException)Activator.CreateInstance(
                typeof(HexalithFoldersApiException<>).MakeGenericType(type),
                [
                    "Exact problem",
                    status,
                    canonical,
                    new Dictionary<string, IEnumerable<string>>(),
                    exactResult,
                    new InvalidOperationException(),
                ])!;
            ProblemDetails projected = exactException.ProblemDetails.ShouldNotBeNull(type.Name + " projection");
            projected.Title.ShouldBe(title);
            projected.Message.ShouldBe(message);
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"status\":{status}", $"\"status\":{status + 1}", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"retryable\":{retryable.ToString().ToLowerInvariant()}", $"\"retryable\":{(!retryable).ToString().ToLowerInvariant()}", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"category\":\"{category}\"", "\"category\":\"internal_error\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"code\":\"{code}\"", "\"code\":\"wrong_exact_code\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"clientAction\":\"{action}\"", "\"clientAction\":\"wrong_action\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"title\":\"{title}\"", "\"title\":\"Disclosure-bearing replacement\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"status\":{status}", $"\"status\":\"{status}\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"retryable\":{retryable.ToString().ToLowerInvariant()}", $"\"retryable\":\"{retryable.ToString().ToLowerInvariant()}\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"category\":\"{category}\"", "\"category\":0", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical[..^1] + ",\"unexpected\":true}",
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace("\"correlationId\":\"opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3\"", "\"correlationId\":\"short\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"message\":\"{message}\"", "\"message\":\"Disclosure-bearing replacement\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace($"\"visibility\":\"{visibility}\"", "\"visibility\":\"wrong_visibility\"", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                canonical.Replace("\"type\":\"about:blank\"", "\"type\":\"not a uri reference%\"", StringComparison.Ordinal),
                type));

            foreach (string requiredMember in new[] { "type", "title", "status", "category", "code", "message", "correlationId", "retryable", "clientAction", "details" })
            {
                JObject missingEnvelope = JObject.Parse(canonical);
                _ = missingEnvelope.Remove(requiredMember);
                AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(missingEnvelope.ToString(Formatting.None), type));
            }

            JObject extraDetail = JObject.Parse(canonical);
            ((JObject)extraDetail["details"]!)["unexpected"] = true;
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(extraDetail.ToString(Formatting.None), type));
        }

        Enum.GetNames<FileMetadataItemRedaction>().ShouldBe(["Not_redacted"]);
        Enum.GetNames<ContentAllowedPathMetadataPathPolicyClass>().ShouldBe(["Content_allowed"]);

        const string missingPolicyClass = "{\"normalizedPath\":\"docs/readme.md\",\"displayName\":\"readme.md\",\"unicodeNormalization\":\"NFC\"}";
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<PathMetadata>(missingPolicyClass));

        var missing = new PathMetadata
        {
            DisplayName = "readme.md",
            NormalizedPath = "docs/readme.md",
            UnicodeNormalization = PathMetadataUnicodeNormalization.NFC,
        };
        missing.PathPolicyClass = (PathMetadataPathPolicyClass)999;
        Should.Throw<TargetInvocationException>(() => JsonConvert.SerializeObject(missing))
            .InnerException.ShouldBeOfType<JsonSerializationException>();

        missing.PathPolicyClass = PathMetadataPathPolicyClass.Content_allowed;
        JsonConvert.SerializeObject(missing).ShouldContain("\"pathPolicyClass\":\"content_allowed\"", Case.Sensitive);

        var contentOnlyPath = new ContentAllowedPathMetadata
        {
            DisplayName = "readme.md",
            NormalizedPath = "docs/readme.md",
            PathPolicyClass = ContentAllowedPathMetadataPathPolicyClass.Content_allowed,
            UnicodeNormalization = PathMetadataUnicodeNormalization.NFC,
        };
        JsonConvert.SerializeObject(contentOnlyPath).ShouldContain("\"pathPolicyClass\":\"content_allowed\"", Case.Sensitive);
    }

    [Fact]
    public void GeneratedOq2ResponseUnionsAcceptExactAndLegacyBranchesButRejectMalformedExactSignals()
    {
        (Type Type, int Status, string ExactCategory, string ExactCode, bool ExactRetryable, string ExactAction, string LegacyCategory, string LegacyCode, bool LegacyRetryable, string LegacyAction, bool CategoryDiscriminates)[] unions =
        [
            (typeof(FileContentEvidenceInvalidOrValidationProblem), 400, "validation_error", "content_evidence_invalid", false, "revise_request", "validation_error", "validation_error", false, "revise_request", false),
            (typeof(FileContentLimitExceededOrWorkspaceTransitionProblem), 422, "input_limit_exceeded", "file_content_limit_exceeded", false, "revise_request", "state_transition_invalid", "state_transition_invalid", false, "revise_request", true),
            (typeof(FileMutationUnavailableProblem), 503, "file_policy_unavailable", "file_policy_unavailable", true, "retry", "reconciliation_required", "reconciliation_required", false, "wait_for_reconciliation", true),
            (typeof(FileContextUnavailableProblem), 503, "file_policy_unavailable", "file_policy_unavailable", true, "retry", "read_model_unavailable", "projection_unavailable", true, "retry", true),
        ];

        foreach ((Type type, int status, string exactCategory, string exactCode, bool exactRetryable, string exactAction, string legacyCategory, string legacyCode, bool legacyRetryable, string legacyAction, bool categoryDiscriminates) in unions)
        {
            string exact = ProblemJson(status, exactCategory, exactCode, exactRetryable, exactAction);
            string legacy = ProblemJson(status, legacyCategory, legacyCode, legacyRetryable, legacyAction);
            JsonConvert.DeserializeObject(exact, type).ShouldNotBeNull(type.Name + " exact branch");
            JsonConvert.DeserializeObject(legacy, type).ShouldNotBeNull(type.Name + " legacy branch");

            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                exact.Replace($"\"retryable\":{exactRetryable.ToString().ToLowerInvariant()}", $"\"retryable\":{(!exactRetryable).ToString().ToLowerInvariant()}", StringComparison.Ordinal),
                type));
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                exact.Replace($"\"category\":\"{exactCategory}\"", "\"category\":\"internal_error\"", StringComparison.Ordinal),
                type));

            if (categoryDiscriminates)
            {
                AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject(
                    exact.Replace($"\"code\":\"{exactCode}\"", "\"code\":\"malformed_exact_code\"", StringComparison.Ordinal),
                type));
            }
        }

        JObject extendedLegacy = JObject.Parse(ProblemJson(503, "read_model_unavailable", "projection_unavailable", true, "retry"));
        extendedLegacy["title"] = new string('t', 256);
        extendedLegacy["message"] = new string('m', 1024);
        extendedLegacy["detail"] = "Permitted legacy detail.";
        extendedLegacy["instance"] = "/problems/legacy/1";
        extendedLegacy["taskId"] = "task_01HZY7Z6N7J4Q2X8Y9V0TSK001";
        JsonConvert.DeserializeObject<FileContextUnavailableProblem>(extendedLegacy.ToString(Formatting.None)).ShouldNotBeNull();

        JObject invalidLegacy = (JObject)extendedLegacy.DeepClone();
        invalidLegacy["detail"] = 42;
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileContextUnavailableProblem>(invalidLegacy.ToString(Formatting.None)));
        invalidLegacy = (JObject)extendedLegacy.DeepClone();
        invalidLegacy["instance"] = "not a uri reference%";
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileContextUnavailableProblem>(invalidLegacy.ToString(Formatting.None)));

        string duplicateExact = ProblemJson(400, "validation_error", "content_evidence_invalid", false, "revise_request")
            .Replace("\"status\":400", "\"status\":400,\"status\":400", StringComparison.Ordinal);
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileContentEvidenceInvalidOrValidationProblem>(duplicateExact));
    }

    [Theory]
    [InlineData("code")]
    [InlineData("correlationId")]
    public void Oq2ProblemMetadataShouldRejectTrailingLf(string field)
    {
        JObject problem = JObject.Parse(ProblemJson(503, "read_model_unavailable", "projection_unavailable", true, "retry"));
        JsonConvert.DeserializeObject<FileContextUnavailableProblem>(problem.ToString()).ShouldNotBeNull();
        problem[field] = problem[field]!.Value<string>() + "\n";
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileContextUnavailableProblem>(problem.ToString()));
    }

    [Theory]
    [InlineData("2026-09-14T00:00:00Z")]
    [InlineData("2026-09-14T00:00:00+00:00")]
    [InlineData("2026-09-14T00:00:00-00:00")]
    public void Oq2FreshnessShouldAcceptCanonicalUtcAndRejectTrailingLf(string observedAt)
    {
        JObject result = JObject.Parse("{\"items\":[],\"page\":{\"limit\":500,\"isTruncated\":false},\"limits\":{\"queryFamily\":\"search\",\"configuredLimit\":500,\"actualCount\":0,\"actualBytes\":0,\"elapsedMilliseconds\":1,\"isTruncated\":false,\"truncatedReason\":\"not_truncated\"},\"freshness\":{\"readConsistency\":\"snapshot_per_task\",\"observedAt\":\"2026-09-14T00:00:00Z\"}}");
        JObject freshness = (JObject)result["freshness"]!;
        freshness["observedAt"] = observedAt;
        JsonConvert.DeserializeObject<FileSearchResult>(result.ToString()).ShouldNotBeNull();
        freshness["observedAt"] = observedAt + "\n";
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(result.ToString()));
    }

    [Fact]
    public void Oq2WireValidationRejectsCoercionAndCompleteShapeDrift()
    {
        const string path = "{\"normalizedPath\":\"docs/readme.md\",\"displayName\":\"readme.md\",\"pathPolicyClass\":\"content_allowed\",\"unicodeNormalization\":\"NFC\"}";
        const string inline = "{\"requestSchemaVersion\":\"v2\",\"expectedFileVersion\":0,\"expectedLockFence\":1,\"fileOperationKind\":\"add\",\"transportOperation\":\"PutFileInline\",\"operationId\":\"operation_01HZY7Z6N7J4Q2X8\",\"pathMetadata\":" + path + ",\"contentHashReference\":\"hashref_e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855\",\"byteLength\":0,\"inlineContent\":{\"mediaType\":\"text/plain\",\"contentBytes\":\"\"}}";

        AddFileRequest add = JsonConvert.DeserializeObject<AddFileRequest>(inline).ShouldNotBeNull();
        add.FileOperationKind.ShouldBe(AddFileRequestFileOperationKind.Add);
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"expectedLockFence\":1,", "", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"expectedFileVersion\":0,", "", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"expectedLockFence\":1", "\"expectedLockFence\":0", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"expectedLockFence\":1", "\"expectedLockFence\":null", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"expectedLockFence\":1", "\"expectedLockFence\":\"1\"", StringComparison.Ordinal)));

        ((FileMutationRequest)add).FileOperationKind.ShouldBe(FileMutationRequestFileOperationKind.Add);

        FileMutationRequest undefinedKind = JsonConvert.DeserializeObject<FileMutationRequest>(inline).ShouldNotBeNull();
        undefinedKind.FileOperationKind = (FileMutationRequestFileOperationKind)999;
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(undefinedKind));

        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"fileOperationKind\":\"add\"", "\"fileOperationKind\":0", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"byteLength\":0", "\"byteLength\":\"0\"", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"contentBytes\":\"\"", "\"contentBytes\":\"AA==\"", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("text/plain", "!text/plain", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"contentBytes\":\"\"", "\"contentBytes\":\"    \"", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<AddFileRequest>(inline.Replace("\"contentBytes\":\"\"", $"\"contentBytes\":\"{new string('A', 349532)}\"", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<PathMetadata>(path.Replace("\"content_allowed\"", "0", StringComparison.Ordinal)));
        foreach (string invalidPath in new[] { ".git/config", "docs/../secret", "docs/readme.", "CON/file.txt" })
        {
            AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<PathMetadata>(path.Replace("docs/readme.md", invalidPath, StringComparison.Ordinal)));

            AddFileRequest invalidOutboundPath = JsonConvert.DeserializeObject<AddFileRequest>(inline).ShouldNotBeNull();
            invalidOutboundPath.PathMetadata.NormalizedPath = invalidPath;
            AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(invalidOutboundPath));
        }

        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<PathMetadata>(path.Replace("readme.md\",\"pathPolicyClass", "bad/name\",\"pathPolicyClass", StringComparison.Ordinal)));
        AddFileRequest invalidOutboundName = JsonConvert.DeserializeObject<AddFileRequest>(inline).ShouldNotBeNull();
        invalidOutboundName.PathMetadata.DisplayName = "bad/name";
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(invalidOutboundName));

        ContentAllowedPathMetadata narrowed = JsonConvert.DeserializeObject<ContentAllowedPathMetadata>(path).ShouldNotBeNull();
        ((PathMetadata)narrowed).PathPolicyClass.ShouldBe(PathMetadataPathPolicyClass.Content_allowed);

        const string search = "{\"items\":[],\"page\":{\"limit\":500,\"isTruncated\":false},\"limits\":{\"queryFamily\":\"search\",\"configuredLimit\":500,\"actualCount\":0,\"actualBytes\":0,\"elapsedMilliseconds\":1,\"isTruncated\":false,\"truncatedReason\":\"not_truncated\"},\"freshness\":{\"readConsistency\":\"snapshot_per_task\",\"observedAt\":\"2026-09-14T00:00:00Z\"}}";
        JsonConvert.DeserializeObject<FileSearchResult>(search).ShouldNotBeNull();
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(search.Replace("\"limit\":500", "\"limit\":501", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(search.Replace("\"queryFamily\":\"search\"", "\"queryFamily\":\"tree\"", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(search.Replace(",\"freshness\":", ",\"unexpected\":true,\"freshness\":", StringComparison.Ordinal)));

        RemoveFileRequest remove = new()
        {
            RequestSchemaVersion = "v2",
            ExpectedFileVersion = 1,
            ExpectedLockFence = 1,
            FileOperationKind = RemoveFileRequestFileOperationKind.Remove,
            TransportOperation = FileMutationRequestTransportOperation.MetadataOnlyRemoval,
            OperationId = "operation_01HZY7Z6N7J4Q2X8",
            PathMetadata = JsonConvert.DeserializeObject<PathMetadata>(path).ShouldNotBeNull(),
        };
        string removeJson = JsonConvert.SerializeObject(remove);
        removeJson.ShouldContain("\"fileOperationKind\":\"remove\"");
        removeJson.ShouldNotContain("contentHashReference");
        removeJson.ShouldNotContain("byteLength");
        removeJson.ShouldNotContain("inlineContent");
        removeJson.ShouldNotContain("streamDescriptor");

        remove.TransportOperation = FileMutationRequestTransportOperation.PutFileInline;
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(remove));

        AddFileRequest incompleteAdd = new()
        {
            RequestSchemaVersion = "v2",
            FileOperationKind = AddFileRequestFileOperationKind.Add,
            TransportOperation = FileMutationRequestTransportOperation.PutFileInline,
            OperationId = "operation_01HZY7Z6N7J4Q2X8",
            PathMetadata = JsonConvert.DeserializeObject<PathMetadata>(path).ShouldNotBeNull(),
            ContentHashReference = "hashref_e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            ByteLength = 0,
        };
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(incompleteAdd));
    }

    [Fact]
    public void HandBuiltStreamMutationsRejectEveryEvidenceMismatch()
    {
        const int length = 262145;
        const string hash = "hashref_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        AddFileRequest request = new()
        {
            ExpectedFileVersion = 0,
            ExpectedLockFence = 1,
            RequestSchemaVersion = "v2",
            FileOperationKind = AddFileRequestFileOperationKind.Add,
            TransportOperation = FileMutationRequestTransportOperation.PutFileStream,
            OperationId = "operation_01HZY7Z6N7J4Q2X8",
            PathMetadata = new PathMetadata
            {
                NormalizedPath = "docs/readme.md",
                DisplayName = "readme.md",
                PathPolicyClass = PathMetadataPathPolicyClass.Metadata_only,
                UnicodeNormalization = PathMetadataUnicodeNormalization.NFC,
            },
            ContentHashReference = hash,
            ByteLength = length,
            StreamDescriptor = new PutFileStream
            {
                MediaType = "application/octet-stream",
                DeclaredLength = length,
                ObservedLength = length,
                StagingReference = "staging_01HZY7Z6N7J4Q2X8Y9V0STG001",
                ObservedContentHashReference = hash,
                UploadMode = PutFileStreamUploadMode.Request_body_stream,
            },
        };

        JsonConvert.SerializeObject(request).ShouldContain("\"transportOperation\":\"PutFileStream\"");

        request.StreamDescriptor.DeclaredLength--;
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(request));
        request.StreamDescriptor.DeclaredLength = length;
        request.StreamDescriptor.ObservedLength--;
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(request));
        request.StreamDescriptor.ObservedLength = length;
        request.StreamDescriptor.ObservedContentHashReference = "hashref_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(request));
        request.StreamDescriptor.ObservedContentHashReference = hash;
        request.ByteLength++;
        AssertJsonSerializationRejected(() => JsonConvert.SerializeObject(request));
    }

    [Fact]
    public void ApiExceptionProjectionRejectsArbitraryTypedResultsAndHttpStatusMismatch()
    {
        var successfulResult = new AcceptedCommand();
        var arbitrary = new HexalithFoldersApiException<AcceptedCommand>("unexpected", 500, "{}", new Dictionary<string, IEnumerable<string>>(), successfulResult, null!);
        arbitrary.ProblemDetails.ShouldBeNull();
        arbitrary.ProblemDetailsParseDiagnostic.ShouldBe("unsupported_problem_result_type");

        const string mismatchBody = """{"type":"about:blank","title":"Read model unavailable","status":503,"category":"read_model_unavailable","code":"projection_unavailable","message":"Projection data is temporarily unavailable.","correlationId":"correlation_01HZY7Z6N7J4Q2X8Y9V0COR001","retryable":true,"clientAction":"retry","details":{"visibility":"metadata_only"}}""";
        ProblemDetails problem = JsonConvert.DeserializeObject<ProblemDetails>(mismatchBody).ShouldNotBeNull();
        HexalithFoldersOperationContext.Set("GET", "api/v2/folders/folder_000000001/lifecycle-status");
        var mismatch = new HexalithFoldersApiException<ProblemDetails>("mismatch", 400, mismatchBody, new Dictionary<string, IEnumerable<string>>(), problem, null!);
        mismatch.ProblemDetails.ShouldBeNull();
        mismatch.ProblemDetailsParseDiagnostic.ShouldBe("http_status_mismatch");

        var incomplete = new HexalithFoldersApiException<ProblemDetails>("incomplete", 500, "{\"status\":500}", new Dictionary<string, IEnumerable<string>>(), new ProblemDetails { Status = 500 }, null!);
        incomplete.ProblemDetails.ShouldBeNull();
        incomplete.ProblemDetailsParseDiagnostic.ShouldBe("problem_shape_mismatch");
    }

    [Fact]
    public void GenericProblemProjectionRejectsUnknownDetailsKey()
    {
        JObject valid = GenericProblemWithOptionalFields();
        ProblemDetails typedResult = valid.ToObject<ProblemDetails>().ShouldNotBeNull();
        JObject unknownDetail = (JObject)valid.DeepClone();
        unknownDetail["details"]!["unknownMetadata"] = "must not pass through";

        var exception = new HexalithFoldersApiException<ProblemDetails>(
            "unknown generic detail",
            400,
            unknownDetail.ToString(Formatting.None),
            new Dictionary<string, IEnumerable<string>>(),
            typedResult,
            null!);

        exception.ProblemDetails.ShouldBeNull();
        exception.ProblemDetailsParseDiagnostic.ShouldBe("problem_shape_mismatch");
    }

    [Fact]
    public void GenericProblemTupleIsAcceptedOnlyForItsOriginatingOperation()
    {
        JObject wire = GenericProblemWithOptionalFields();
        wire["code"] = "acl_entry_id_mismatch";
        ProblemDetails typedResult = wire.ToObject<ProblemDetails>().ShouldNotBeNull();

        HexalithFoldersOperationContext.Set("POST", "api/v2/folders");
        var wrongOperation = new HexalithFoldersApiException<ProblemDetails>(
            "wrong operation",
            400,
            wire.ToString(Formatting.None),
            new Dictionary<string, IEnumerable<string>>(),
            typedResult,
            null!);
        wrongOperation.ProblemDetails.ShouldBeNull();
        wrongOperation.ProblemDetailsParseDiagnostic.ShouldBe("problem_shape_mismatch");

        HexalithFoldersOperationContext.Set(
            "PUT",
            "api/v2/folders/folder_000000001/acl/acl_entry_000001");
        var originatingOperation = new HexalithFoldersApiException<ProblemDetails>(
            "originating operation",
            400,
            wire.ToString(Formatting.None),
            new Dictionary<string, IEnumerable<string>>(),
            typedResult,
            null!);
        originatingOperation.ProblemDetails.ShouldNotBeNull(originatingOperation.ProblemDetailsParseDiagnostic);

        HexalithFoldersOperationContext.Set("GET", "api/v2/not-an-operation");
        var unbound = new HexalithFoldersApiException<ProblemDetails>(
            "unbound operation",
            400,
            wire.ToString(Formatting.None),
            new Dictionary<string, IEnumerable<string>>(),
            typedResult,
            null!);
        unbound.ProblemDetails.ShouldBeNull();
        unbound.ProblemDetailsParseDiagnostic.ShouldBe("problem_shape_mismatch");
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "validation_error", "revise_request", true, null)]
    [InlineData(HttpStatusCode.Conflict, "idempotency_conflict", "revise_request", true, null)]
    [InlineData(HttpStatusCode.Conflict, "duplicate_binding", "revise_request", true, "problem_shape_mismatch")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "unsupported_provider_capability", "contact_operator", false, "unsupported_problem_result_type")]
    public async Task ConfigureProviderBindingProjectsOnlyItsDeclaredProblemTuplesAsync(
        HttpStatusCode status,
        string code,
        string clientAction,
        bool typed,
        string? diagnostic)
    {
        const string CorrelationId = "opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3";
        string json = JsonConvert.SerializeObject(new
        {
            type = "about:blank",
            title = "Candidate request or downstream outcome",
            status = (int)status,
            category = code,
            code,
            message = "The request could not be completed.",
            correlationId = CorrelationId,
            retryable = false,
            clientAction,
            details = new { visibility = "metadata_only" },
        });
        var handler = new StaticResponseHandler(status, json, "application/problem+json");
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://folders.test/") };
        var client = new Hexalith.Folders.Client.Generated.Client(httpClient);
        var request = new ConfigureProviderBindingRequest
        {
            RequestSchemaVersion = ConfigureProviderBindingRequestRequestSchemaVersion.V2,
            ProviderFamilyRef = "provider_family_0001",
            CapabilityProfileRef = "capability_profile_0001",
            NonSecretCredentialReference = "credential_reference_0001",
        };

        HexalithFoldersApiException exception = await Should.ThrowAsync<HexalithFoldersApiException>(() =>
            client.ConfigureProviderBindingAsync(
                "provider_binding_0001", "idem_0001", "correlation_0001", "task_0001", request,
                TestContext.Current.CancellationToken));

        HttpRequestMessage sent = handler.Request.ShouldNotBeNull();
        sent.Method.ShouldBe(HttpMethod.Put);
        sent.RequestUri.ShouldNotBeNull().AbsolutePath.ShouldBe("/api/v2/provider-bindings/provider_binding_0001");
        exception.StatusCode.ShouldBe((int)status);
        (exception is HexalithFoldersApiException<ProblemDetails>).ShouldBe(typed);
        exception.ProblemDetailsParseDiagnostic.ShouldBe(diagnostic);
        if (diagnostic is null)
        {
            ProblemDetails problem = exception.ProblemDetails.ShouldNotBeNull();
            CanonicalErrorCodeProjection.WireValue(problem.Code).ShouldBe(code);
            problem.CorrelationId.ShouldBe(CorrelationId);
        }
        else
        {
            exception.ProblemDetails.ShouldBeNull();
        }
    }

    [Theory]
    [InlineData("api/v2/folders/folder_000000001/repository-bindings")]
    [InlineData("api/v2/folders/repository-backed")]
    public void RepositoryReconciliationConflictWithFinalStateIsAcceptedForItsOperation(string path)
    {
        JObject wire = JObject.FromObject(new
        {
            type = "about:blank",
            title = "Candidate request or downstream outcome",
            status = 409,
            category = "reconciliation_required",
            code = "reconciliation_required",
            message = "The request could not be completed.",
            correlationId = "opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3",
            retryable = false,
            clientAction = "wait_for_reconciliation",
            details = new
            {
                visibility = "metadata_only",
                finalState = "reconciliation_required",
            },
        });
        ProblemDetails typedResult = wire.ToObject<ProblemDetails>().ShouldNotBeNull();

        HexalithFoldersOperationContext.Set("POST", path);
        var exception = new HexalithFoldersApiException<ProblemDetails>(
            "reconciliation conflict",
            409,
            wire.ToString(Formatting.None),
            new Dictionary<string, IEnumerable<string>>(),
            typedResult,
            null!);

        exception.ProblemDetails.ShouldNotBeNull(exception.ProblemDetailsParseDiagnostic);
    }

    [Fact]
    public void GenericProblemProjectionValidatesDeclaredOptionalFieldsAndClosedScalars()
    {
        JObject valid = GenericProblemWithOptionalFields();
        ProblemDetails typedResult = valid.ToObject<ProblemDetails>().ShouldNotBeNull();
        HexalithFoldersOperationContext.Set(
            "POST",
            "api/v2/folders/folder_000000001/workspaces/workspace_000000001/files/add");
        var validException = new HexalithFoldersApiException<ProblemDetails>(
            "valid generic problem",
            400,
            valid.ToString(Formatting.None),
            new Dictionary<string, IEnumerable<string>>(),
            typedResult,
            null!);

        ProblemDetails projected = validException.ProblemDetails.ShouldNotBeNull(validException.ProblemDetailsParseDiagnostic);
        projected.Detail.ShouldBe("The request did not satisfy the declared constraints.");
        projected.Instance.ShouldBe("/problems/validation/opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3");

        (string Name, Action<JObject> Mutate)[] malformed =
        [
            ("detail type", root => root["detail"] = 42),
            ("instance format", root => root["instance"] = "not a uri reference%"),
            ("undeclared retryAfterSeconds", root => root["retryAfterSeconds"] = 30),
            ("undeclared top-level taskId", root => root["taskId"] = "opaque_01HZY7Z6N7J4Q2X8Y9V0TSK001"),
            ("status range", root => root["status"] = 99),
            ("declared success category on HTTP problem", root => root["category"] = "success"),
            ("category enum", root => root["category"] = "not_declared"),
            ("code enum", root => root["code"] = "not_declared"),
            ("clientAction enum", root => root["clientAction"] = "not_declared"),
            ("correlation identifier", root => root["correlationId"] = "short"),
            ("details optional scalar", root => root["details"]!["taskId"] = false),
            ("visibility enum", root => root["details"]!["visibility"] = "not_declared"),
        ];

        foreach ((string name, Action<JObject> mutate) in malformed)
        {
            JObject body = (JObject)valid.DeepClone();
            mutate(body);
            var exception = new HexalithFoldersApiException<ProblemDetails>(
                name,
                400,
                body.ToString(Formatting.None),
                new Dictionary<string, IEnumerable<string>>(),
                typedResult,
                null!);

            exception.ProblemDetails.ShouldBeNull(name);
            exception.ProblemDetailsParseDiagnostic.ShouldBe("problem_shape_mismatch", name);
        }
    }

    [Fact]
    public void ExactAuthorizationAndOperationUnavailableProjectionRejectsWrongWireTuple()
    {
        const string correlationId = "opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3";
        string validAuthority = JsonConvert.SerializeObject(new
        {
            type = "about:blank",
            title = "Authorization evidence unavailable",
            status = 503,
            category = "read_model_unavailable",
            code = "projection_unavailable",
            message = "Authorization evidence is temporarily unavailable.",
            correlationId,
            retryable = true,
            clientAction = "retry",
            details = new { visibility = "redacted" },
        });
        AuthorityUnavailableProblem authorityResult = JsonConvert
            .DeserializeObject<AuthorityUnavailableProblem>(validAuthority).ShouldNotBeNull();
        var wrongAuthority = new HexalithFoldersApiException<AuthorityUnavailableProblem>(
            "wrong authority tuple",
            503,
            validAuthority.Replace("Authorization evidence unavailable", "Authority unavailable", StringComparison.Ordinal),
            new Dictionary<string, IEnumerable<string>>(),
            authorityResult,
            null!);
        wrongAuthority.ProblemDetails.ShouldBeNull();
        wrongAuthority.ProblemDetailsParseDiagnostic.ShouldBe("exact_problem_tuple_mismatch");

        string validTaskUnavailable = JsonConvert.SerializeObject(new
        {
            type = "about:blank",
            title = "Read model unavailable",
            status = 503,
            category = "read_model_unavailable",
            code = "projection_unavailable",
            message = "Projection data is temporarily unavailable.",
            correlationId,
            retryable = true,
            clientAction = "retry",
            details = new { visibility = "metadata_only" },
        });
        GetTaskStatusUnavailableProblem taskResult = JsonConvert
            .DeserializeObject<GetTaskStatusUnavailableProblem>(validTaskUnavailable).ShouldNotBeNull();
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<GetTaskStatusUnavailableProblem>(
            validTaskUnavailable.Replace("Read model unavailable", "Authorization evidence unavailable", StringComparison.Ordinal)));
        var wrongTaskUnavailable = new HexalithFoldersApiException<GetTaskStatusUnavailableProblem>(
            "wrong task unavailable tuple",
            503,
            validTaskUnavailable.Replace("Read model unavailable", "Provider unavailable", StringComparison.Ordinal),
            new Dictionary<string, IEnumerable<string>>(),
            taskResult,
            null!);
        wrongTaskUnavailable.ProblemDetails.ShouldBeNull();
        wrongTaskUnavailable.ProblemDetailsParseDiagnostic.ShouldBe("exact_problem_tuple_mismatch");

        Newtonsoft.Json.Linq.JObject extendedTaskBody = Newtonsoft.Json.Linq.JObject.Parse(validTaskUnavailable);
        extendedTaskBody["detail"] = "must not be accepted";
        var extendedTaskUnavailable = new HexalithFoldersApiException<GetTaskStatusUnavailableProblem>(
            "extended task unavailable shape",
            503,
            extendedTaskBody.ToString(Newtonsoft.Json.Formatting.None),
            new Dictionary<string, IEnumerable<string>>(),
            taskResult,
            null!);
        extendedTaskUnavailable.ProblemDetails.ShouldBeNull();
        extendedTaskUnavailable.ProblemDetailsParseDiagnostic.ShouldBe("exact_problem_shape_mismatch");

        var malformedScalar = new HexalithFoldersApiException<AuthorityUnavailableProblem>(
            "malformed authority scalar",
            503,
            validAuthority.Replace("\"status\":503", "\"status\":\"not-a-number\"", StringComparison.Ordinal),
            new Dictionary<string, IEnumerable<string>>(),
            authorityResult,
            null!);
        malformedScalar.ProblemDetails.ShouldBeNull();
        malformedScalar.ProblemDetailsParseDiagnostic.ShouldBe("exact_problem_tuple_mismatch");

        Newtonsoft.Json.Linq.JObject arbitraryDetailBody = Newtonsoft.Json.Linq.JObject.Parse(validAuthority);
        arbitraryDetailBody["details"]!["arbitrary"] = "must not be accepted";
        Newtonsoft.Json.Linq.JObject finalStateDetailBody = Newtonsoft.Json.Linq.JObject.Parse(validAuthority);
        finalStateDetailBody["details"]!["finalState"] = "reconciliation_required";

        foreach ((string name, string malformedBody, string expectedDiagnostic) in new[]
        {
            ("extra arbitrary details key", arbitraryDetailBody.ToString(Newtonsoft.Json.Formatting.None), "exact_problem_tuple_mismatch"),
            ("extra finalState details key", finalStateDetailBody.ToString(Newtonsoft.Json.Formatting.None), "exact_problem_tuple_mismatch"),
            ("numeric status string", validAuthority.Replace("\"status\":503", "\"status\":\"503\"", StringComparison.Ordinal), "exact_problem_tuple_mismatch"),
            ("boolean retryable string", validAuthority.Replace("\"retryable\":true", "\"retryable\":\"true\"", StringComparison.Ordinal), "exact_problem_tuple_mismatch"),
            ("numeric correlation identifier", validAuthority.Replace(
                $"\"correlationId\":\"{correlationId}\"",
                "\"correlationId\":1234567890123456",
                StringComparison.Ordinal), "exact_problem_correlation_mismatch"),
        })
        {
            var wrongScalarKind = new HexalithFoldersApiException<AuthorityUnavailableProblem>(
                name,
                503,
                malformedBody,
                new Dictionary<string, IEnumerable<string>>(),
                authorityResult,
                null!);
            wrongScalarKind.ProblemDetails.ShouldBeNull(name);
            wrongScalarKind.ProblemDetailsParseDiagnostic.ShouldBe(expectedDiagnostic, name);
        }
    }

    [Fact]
    public void EveryGeneratedOperationUnavailableWrapperHasAnExactTupleMap()
    {
        MethodInfo map = typeof(Oq2ProblemProjection).GetMethod(
            "AllowedUnavailableTuples",
            BindingFlags.NonPublic | BindingFlags.Static).ShouldNotBeNull();
        YamlMappingNode contract = LoadYaml(Path.Combine(
            RepositoryRoot,
            "src",
            "Hexalith.Folders.Contracts",
            "openapi",
            "hexalith.folders.v2.yaml"));
        YamlMappingNode schemas = RequiredMapping(RequiredMapping(contract, "components"), "schemas");
        string[] directlyProjectedTypes =
        [
            nameof(FileSafeResourceUnavailableProblem),
            nameof(FilePolicyUnavailableProblem),
            nameof(FileMutationUnavailableProblem),
            nameof(FileContextUnavailableProblem),
            nameof(AuthorityUnavailableProblem),
        ];
        Type[] operationUnavailableTypes = typeof(Hexalith.Folders.Client.Generated.Client).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(Hexalith.Folders.Client.Generated.Client).Namespace
                && type.Name.EndsWith("UnavailableProblem", StringComparison.Ordinal)
                && !directlyProjectedTypes.Contains(type.Name, StringComparer.Ordinal))
            .ToArray();

        operationUnavailableTypes.Length.ShouldBe(ParityScenarios.ExpectedOperationCount);
        foreach (Type type in operationUnavailableTypes)
        {
            object mapped = map.Invoke(null, [type.Name]).ShouldNotBeNull(type.Name);
            HashSet<string> actualTuples = ((System.Collections.IEnumerable)mapped)
                .Cast<object>()
                .Select(ExactTupleKey)
                .ToHashSet(StringComparer.Ordinal);
            YamlMappingNode wrapper = RequiredMapping(schemas, type.Name);
            HashSet<string> contractTuples = wrapper.Children[new YamlScalarNode("oneOf")]
                .ShouldBeSequence($"{type.Name}.oneOf")
                .Children
                .Select(branch => ExactTupleKey(ResolveExactProperties(schemas, branch.ShouldBeMapping($"{type.Name}.oneOf branch"))))
                .ToHashSet(StringComparer.Ordinal);
            actualTuples.ShouldBe(contractTuples, $"{type.Name} projection tuples must exactly match its Contract Spine oneOf branches");
            type.GetProperties().ShouldAllBe(
                property => property.PropertyType != typeof(object),
                $"{type.Name} must expose typed scalar/enum fields rather than object-valued const placeholders");
            type.GetProperties().ShouldAllBe(
                property => property.GetCustomAttribute<JsonExtensionDataAttribute>() == null,
                $"{type.Name} must not expose an extension-data escape hatch");
        }

        foreach (Type type in new[] { typeof(AuthenticationFailureProblem), typeof(SafeDenialProblem), typeof(AuthorityUnavailableProblem) })
        {
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .ShouldAllBe(property => property.PropertyType != typeof(object), type.Name);
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .ShouldAllBe(property => property.GetCustomAttribute<JsonExtensionDataAttribute>() == null, type.Name);
        }

        string[] requiredProblemProperties =
        [
            "Type", "Title", "Status", "Category", "Code", "Message", "CorrelationId",
            "Retryable", "ClientAction", "Details",
        ];
        foreach (Type type in operationUnavailableTypes.Append(typeof(ProblemDetails)))
        {
            foreach (string propertyName in requiredProblemProperties)
            {
                PropertyInfo property = type.GetProperty(propertyName).ShouldNotBeNull($"{type.Name}.{propertyName}");
                property.GetCustomAttribute<JsonPropertyAttribute>().ShouldNotBeNull().Required
                    .ShouldBe(Required.Always, $"{type.Name}.{propertyName}");
            }
        }
    }

    [Theory]
    [InlineData("CreateRepositoryBackedFolderUnavailableProblem")]
    [InlineData("BindRepositoryUnavailableProblem")]
    public void RepositoryUnknownOutcomeRequiresExactFinalStateInGeneratedProblem(string resultTypeName)
    {
        JObject valid = JObject.Parse("""
            {"type":"https://hexalith.dev/errors/folders/unknown_provider_outcome","title":"Read model unavailable.","status":503,
             "category":"unknown_provider_outcome","code":"unknown_provider_outcome",
             "message":"Provider outcome is unknown and requires safe reconciliation.","correlationId":"correlation_repo_0001",
             "retryable":false,"clientAction":"wait_for_reconciliation",
             "details":{"visibility":"metadata_only","finalState":"unknown_provider_outcome"}}
            """);

        Should.NotThrow(() => Oq2ProblemProjection.ValidateGeneratedUnavailableProblem(resultTypeName, valid));

        JObject missing = (JObject)valid.DeepClone();
        ((JObject)missing["details"]!).Remove("finalState");
        Should.Throw<JsonSerializationException>(() => Oq2ProblemProjection.ValidateGeneratedUnavailableProblem(resultTypeName, missing));

        JObject contradictory = (JObject)valid.DeepClone();
        contradictory["details"]!["finalState"] = "reconciliation_required";
        Should.Throw<JsonSerializationException>(() => Oq2ProblemProjection.ValidateGeneratedUnavailableProblem(resultTypeName, contradictory));
    }

    private static YamlMappingNode ResolveExactProperties(YamlMappingNode schemas, YamlMappingNode branch)
    {
        if (branch.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? referenceNode))
        {
            string reference = referenceNode.ShouldBeScalar("$ref").Value.ShouldNotBeNull();
            const string prefix = "#/components/schemas/";
            reference.ShouldStartWith(prefix);
            return RequiredMapping(RequiredMapping(schemas, reference[prefix.Length..]), "x-hexalith-exact-envelope");
        }

        return RequiredMapping(branch, "properties");
    }

    private static string ExactTupleKey(YamlMappingNode properties)
    {
        YamlMappingNode detailProperties = RequiredMapping(RequiredMapping(properties, "details"), "properties");
        string[] values =
        [
            ExactEnumValue(properties, "status"),
            ExactEnumValue(properties, "category"),
            ExactEnumValue(properties, "code"),
            ExactEnumValue(properties, "title"),
            ExactEnumValue(properties, "message"),
            ExactEnumValue(properties, "retryable"),
            ExactEnumValue(properties, "clientAction"),
            ExactEnumValue(detailProperties, "visibility"),
            detailProperties.Children.ContainsKey(new YamlScalarNode("finalState"))
                ? ExactEnumValue(detailProperties, "finalState")
                : string.Empty,
        ];
        return string.Join('\u001f', values);
    }

    private static string ExactTupleKey(object tuple)
    {
        string[] propertyNames =
        [
            "Status", "Category", "Code", "Title", "Message", "Retryable", "ClientAction", "Visibility",
        ];
        return string.Join(
            '\u001f',
            propertyNames.Select(name =>
            {
                object value = tuple.GetType().GetProperty(name).ShouldNotBeNull().GetValue(tuple).ShouldNotBeNull();
                return value is bool boolean
                    ? (boolean ? "true" : "false")
                    : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture).ShouldNotBeNull();
            }).Append((string?)tuple.GetType().GetProperty("FinalState").ShouldNotBeNull().GetValue(tuple) ?? string.Empty));
    }

    private static string ExactEnumValue(YamlMappingNode properties, string propertyName)
    {
        YamlMappingNode property = RequiredMapping(properties, propertyName);
        YamlSequenceNode values = property.Children[new YamlScalarNode("enum")].ShouldBeSequence($"{propertyName}.enum");
        values.Children.Count.ShouldBe(1, $"{propertyName} must be an exact singleton enum");
        return values.Children[0].ShouldBeScalar(propertyName).Value.ShouldNotBeNull();
    }

    [Fact]
    public async Task RangeWireTreats206AsSuccessAndProjectsExact416And503()
    {
        const string path = "{\"normalizedPath\":\"docs/readme.md\",\"displayName\":\"readme.md\",\"pathPolicyClass\":\"content_allowed\",\"unicodeNormalization\":\"NFC\"}";
        const string limits = "{\"queryFamily\":\"range\",\"configuredLimit\":262144,\"actualCount\":1,\"actualBytes\":1,\"elapsedMilliseconds\":1,\"isTruncated\":false,\"truncatedReason\":\"not_truncated\"}";
        const string freshness = "{\"readConsistency\":\"read_your_writes\",\"observedAt\":\"2026-09-14T00:00:00Z\",\"projectionWatermark\":\"watermark_01HZY7Z6N7J4Q2X8\",\"stale\":false}";
        string partialJson = $"{{\"path\":{path},\"range\":{{\"startOffset\":0,\"endOffset\":2,\"actualBytes\":1,\"partial\":true}},\"contentBytes\":\"AA==\",\"limits\":{limits},\"freshness\":{freshness}}}";
        var partialClient = new Hexalith.Folders.Client.Generated.Client(new HttpClient(new StaticResponseHandler(HttpStatusCode.PartialContent, partialJson)) { BaseAddress = new Uri("https://folders.test/") });
        FileRangeReadRequest request = new()
        {
            RequestSchemaVersion = "v2",
            Path = new ContentAllowedPathMetadata
            {
                NormalizedPath = "docs/readme.md",
                DisplayName = "readme.md",
                PathPolicyClass = ContentAllowedPathMetadataPathPolicyClass.Content_allowed,
                UnicodeNormalization = PathMetadataUnicodeNormalization.NFC,
            },
            StartOffset = 0,
            EndOffset = 1,
        };

        FileRangeReadResult result = await partialClient.ReadFileRangeAsync(
            "folder", "workspace", "correlation", "task", null, request, TestContext.Current.CancellationToken);
        result.ShouldBeOfType<FileRangeReadPartialResult>();
        result.Range.StartOffset.ShouldBe(0);
        result.Range.EndOffset.ShouldBe(2);
        result.Range.ActualBytes.ShouldBe(1);
        result.Range.Partial.ShouldBeTrue("the common SDK result abstraction must expose the populated 206 range");
        ((FileRangeReadPartialResult)result).Range.Partial.ShouldBeTrue();

        string completeJson = partialJson
            .Replace("\"endOffset\":2", "\"endOffset\":1", StringComparison.Ordinal)
            .Replace("\"partial\":true", "\"partial\":false", StringComparison.Ordinal);
        FileRangeReadCompleteResult complete = JsonConvert.DeserializeObject<FileRangeReadCompleteResult>(completeJson).ShouldNotBeNull();
        ((FileRangeReadResult)complete).Range.EndOffset.ShouldBe(complete.Range.EndOffset);
        ((FileRangeReadDescriptor)complete.Range).Partial.ShouldBeFalse();

        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileRangeReadPartialResult>(partialJson.Replace("\"endOffset\":2", "\"endOffset\":262145", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileRangeReadPartialResult>(partialJson.Replace("\"contentBytes\":\"AA==\"", "\"contentBytes\":\"AAA=\"", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileRangeReadPartialResult>(partialJson.Replace("\"actualBytes\":1,\"elapsedMilliseconds\"", "\"actualBytes\":2,\"elapsedMilliseconds\"", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileRangeReadPartialResult>(partialJson.Replace("2026-09-14T00:00:00Z", "2026-09-14T02:00:00+02:00", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileRangeReadPartialResult>(MutateJson(partialJson, root => root["range"]!["partial"] = false)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileRangeReadPartialResult>(MutateJson(partialJson, root => root["range"]!["startOffset"] = 3)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileRangeReadPartialResult>(MutateJson(partialJson, root => root["range"]!["endOffset"] = 1)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileRangeReadCompleteResult>(MutateJson(completeJson, root => root["range"]!["actualBytes"] = 0)));

        const string searchItem = "{\"path\":{" + "\"normalizedPath\":\"docs/readme.md\",\"displayName\":\"readme.md\",\"pathPolicyClass\":\"content_allowed\",\"unicodeNormalization\":\"NFC\"},\"kind\":\"file\",\"byteLength\":1,\"sensitivity\":\"public_metadata\",\"redaction\":\"not_redacted\"}";
        string searchJson = $"{{\"items\":[{searchItem}],\"page\":{{\"limit\":1,\"isTruncated\":false}},\"limits\":{{\"queryFamily\":\"search\",\"configuredLimit\":1,\"actualCount\":1,\"actualBytes\":1,\"elapsedMilliseconds\":1,\"isTruncated\":false,\"truncatedReason\":\"not_truncated\"}},\"freshness\":{freshness}}}";
        FileSearchResult searchResult = JsonConvert.DeserializeObject<FileSearchResult>(searchJson).ShouldNotBeNull();
        string legacyRoundtrip = JsonConvert.SerializeObject(searchResult);
        JObject.Parse(legacyRoundtrip)["items"]![0]!["version"].ShouldBeNull();
        JsonConvert.DeserializeObject<FileSearchResult>(legacyRoundtrip).ShouldNotBeNull();
        string identifiedSearch = MutateJson(searchJson, root => { root["items"]![0]!["fileId"] = "file_0123456789abcdef"; root["items"]![0]!["version"] = 7; });
        var identified = JsonConvert.DeserializeObject<FileSearchResult>(identifiedSearch).ShouldNotBeNull();
        JObject.Parse(JsonConvert.SerializeObject(identified))["items"]![0]!["version"]!.Value<long>().ShouldBe(7);
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(MutateJson(identifiedSearch, root => root["items"]![0]!["version"] = 0)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(MutateJson(identifiedSearch, root => root["items"]![0]!["version"] = -1)));
        searchResult.Page.TruncatedReason.ShouldBeNull();
        ContentAllowedFileMetadataItem searchResultItem = searchResult.Items.Single();
        ((FileMetadataItem)searchResultItem).Path.NormalizedPath.ShouldBe(searchResultItem.Path.NormalizedPath);
        ((FileMetadataItem)searchResultItem).Kind.ShouldBe(FileMetadataItemKind.File);
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(MutateJson(
            searchJson,
            root => _ = ((JObject)root["items"]![0]!).Remove("byteLength"))));

        string overPageLimit = searchJson
            .Replace($"\"items\":[{searchItem}]", $"\"items\":[{searchItem},{searchItem}]", StringComparison.Ordinal)
            .Replace("\"actualCount\":1", "\"actualCount\":2", StringComparison.Ordinal);
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(overPageLimit));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(searchJson.Replace("\"isTruncated\":false}", "\"isTruncated\":false,\"truncatedReason\":\"not_truncated\"}", StringComparison.Ordinal)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(MutateJson(searchJson, root => root["limits"]!["configuredLimit"] = 2)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(MutateJson(searchJson, root => root["limits"]!["actualCount"] = 0)));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(MutateJson(searchJson, root => root["limits"]!["isTruncated"] = true)));
        string truncatedSearch = MutateJson(searchJson, root =>
        {
            root["page"]!["isTruncated"] = true;
            root["page"]!["truncatedReason"] = "result_count_limit";
            root["limits"]!["isTruncated"] = true;
            root["limits"]!["truncatedReason"] = "result_count_limit";
        });
        JsonConvert.DeserializeObject<FileSearchResult>(truncatedSearch).ShouldNotBeNull();
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(MutateJson(truncatedSearch, root => root["page"]!["truncatedReason"] = "query_timeout")));
        AssertJsonSerializationRejected(() => JsonConvert.DeserializeObject<FileSearchResult>(MutateJson(truncatedSearch, root => _ = ((JObject)root["page"]!).Remove("truncatedReason"))));

        foreach ((HttpStatusCode httpStatus, int status, string category, string code, bool retryable, string action, string visibility) in new[]
        {
            (HttpStatusCode.RequestedRangeNotSatisfiable, 416, "range_unsatisfiable", "range_unsatisfiable", false, "revise_request", "metadata_only"),
            (HttpStatusCode.ServiceUnavailable, 503, "file_policy_unavailable", "file_policy_unavailable", true, "retry", "redacted"),
        })
        {
            string problemJson = ProblemJson(status, category, code, retryable, action);
            var errorClient = new Hexalith.Folders.Client.Generated.Client(new HttpClient(new StaticResponseHandler(httpStatus, problemJson)) { BaseAddress = new Uri("https://folders.test/") });
            HexalithFoldersApiException exception = await Should.ThrowAsync<HexalithFoldersApiException>(() => errorClient.ReadFileRangeAsync(
                "folder", "workspace", "correlation", "task", null, request, TestContext.Current.CancellationToken));
            CanonicalErrorCodeProjection.WireValue(exception.ProblemDetails.ShouldNotBeNull(exception.ProblemDetailsParseDiagnostic).Code).ShouldBe(code);
        }
    }

    [Fact]
    public async Task GeneratedClientUsesFolderScopedTaskAndDiagnosticRoutes()
    {
        StaticResponseHandler handler = new((HttpStatusCode)418, "{}");
        var client = new Hexalith.Folders.Client.Generated.Client(new HttpClient(handler) { BaseAddress = new Uri("https://folders.test/") });

        _ = await Should.ThrowAsync<HexalithFoldersApiException>(() => client.GetTaskStatusAsync(
            "folder-a", "task-b", "correlation-a", null, TestContext.Current.CancellationToken));
        handler.Request.ShouldNotBeNull().RequestUri.ShouldNotBeNull().AbsolutePath
            .ShouldBe("/api/v2/folders/folder-a/tasks/task-b/status");

        _ = await Should.ThrowAsync<HexalithFoldersApiException>(() => client.GetReadinessDiagnosticsAsync(
            "folder-a", "correlation-a", null, TestContext.Current.CancellationToken));
        handler.Request.ShouldNotBeNull().RequestUri.ShouldNotBeNull().AbsolutePath
            .ShouldBe("/api/v2/folders/folder-a/ops-console/readiness-diagnostics");

        _ = await Should.ThrowAsync<HexalithFoldersApiException>(() => client.GetProjectionFreshnessAsync(
            "folder-a", "correlation-a", null, TestContext.Current.CancellationToken));
        handler.Request.ShouldNotBeNull().RequestUri.ShouldNotBeNull().AbsolutePath
            .ShouldBe("/api/v2/folders/folder-a/ops-console/projection-freshness");
    }

    [Fact]
    public void HelperGeneratorProjectIsBuildTimeInput()
    {
        string project = Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Hexalith.Folders.Client.csproj");
        XDocument document = XDocument.Load(project);

        const string generatorInputsProperty = "HexalithFoldersHelperGeneratorInputs";
        string generatorInputs = document.Descendants(generatorInputsProperty).Single().Value.Replace('\\', '/');
        generatorInputs.ShouldContain("$(HexalithFoldersHelperGeneratorProject)");
        generatorInputs.ShouldContain("Generation/Program.cs");
        generatorInputs.ShouldContain("Generation/GeneratedClientPostProcessor.cs");
        generatorInputs.ShouldContain("Generation/Shared/YamlContractLoader.cs");
        generatorInputs.ShouldContain("Generation/Shared/YamlNodeExtensions.cs");

        XElement target = document.Descendants("Target").Single(e => e.Attribute("Name")?.Value == "GenerateHexalithFoldersIdempotencyHelpers");
        target.Attribute("BeforeTargets").ShouldBeNull("ordinary builds must never repair checked-in generated output before freshness verification");
        string inputs = target.Attribute("Inputs")?.Value ?? string.Empty;
        inputs.ShouldContain($"$({generatorInputsProperty})");
        inputs.ShouldContain("$(HexalithFoldersGeneratedClient)");
        target.Attribute("DependsOnTargets")?.Value.ShouldBe("GenerateHexalithFoldersClient");
        target.Attribute("Outputs")?.Value.ShouldBe("$(HexalithFoldersGeneratedHelpers)");
        string command = target.Descendants("Exec").Single().Attribute("Command")?.Value ?? string.Empty;
        command.ShouldContain("$(HexalithFoldersHelperGeneratorProject)");
        command.ShouldContain("--client");

        XElement rawClientTarget = document.Descendants("Target").Single(e => e.Attribute("Name")?.Value == "GenerateHexalithFoldersClient");
        rawClientTarget.Attribute("BeforeTargets").ShouldBeNull("ordinary builds must not invoke NSwag in place");
        rawClientTarget.Attribute("Inputs")?.Value.ShouldContain($"$({generatorInputsProperty})");
        document.Descendants("Target").Single(e => e.Attribute("Name")?.Value == "VerifyHexalithFoldersGeneratedArtifacts")
            .Attribute("BeforeTargets").ShouldBeNull("freshness is verified by the pre-build CI gate against checked-in files");

        string program = File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generation", "Program.cs"));
        program.IndexOf("GeneratedClientPostProcessor.Process(clientPath, contractPath);", StringComparison.Ordinal)
            .ShouldBeLessThan(program.IndexOf("WriteAtomically(outputPath, output);", StringComparison.Ordinal));
        File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Client", "Generation", "GeneratedClientPostProcessor.cs"))
            .ShouldContain("AssertPartialRangeIsSuccessful(source);");
    }

    [Fact]
    public void CanonicalHasherPinsPrimitiveEdgeFormatting()
    {
        HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, int.MinValue)], TestContext.Current.CancellationToken).ShouldBe(ExpectedHash("operation=Primitive", "field=value;present=true;value=n:-2147483648"));
        HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, ulong.MaxValue)], TestContext.Current.CancellationToken).ShouldBe(ExpectedHash("operation=Primitive", "field=value;present=true;value=n:18446744073709551615"));
        HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, 0)], TestContext.Current.CancellationToken).ShouldBe(ExpectedHash("operation=Primitive", "field=value;present=true;value=n:0"));
        HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, -1)], TestContext.Current.CancellationToken).ShouldBe(ExpectedHash("operation=Primitive", "field=value;present=true;value=n:-1"));
        HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, 1.0m)], TestContext.Current.CancellationToken)
            .ShouldNotBe(HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, 1.00m)], TestContext.Current.CancellationToken));
        Should.Throw<InvalidOperationException>(() => HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, DateTime.SpecifyKind(DateTime.UnixEpoch, DateTimeKind.Unspecified))], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void CanonicalHasherPinsTypedZeros()
    {
        (object Value, string Canonical)[] vectors =
        [
            (0, "n:0"),
            (0UL, "n:0"),
            (+0f, "n:float:00000000"),
            (-0f, "n:float:00000000"),
            (+0d, "n:double:0000000000000000"),
            (-0d, "n:double:0000000000000000"),
            (0m, "n:decimal:+:0:00000000:00000000:00000000"),
            (0.00m, "n:decimal:+:2:00000000:00000000:00000000"),
            (new decimal(0, 0, 0, true, 2), "n:decimal:+:2:00000000:00000000:00000000"),
        ];

        foreach ((object value, string canonical) in vectors)
        {
            HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, value)], TestContext.Current.CancellationToken)
                .ShouldBe(ExpectedHash("operation=Primitive", "field=value;present=true;value=" + canonical));
        }
    }

    [Theory]
    [InlineData(0x0000000000000001UL, "0000000000000001")]
    [InlineData(0x0000000000000002UL, "0000000000000002")]
    [InlineData(0x000fffffffffffffUL, "000fffffffffffff")]
    [InlineData(0x8000000000000001UL, "8000000000000001")]
    public void CanonicalHasherPreservesBinary64SubnormalBits(ulong bits, string canonicalBits)
    {
        double value = BitConverter.UInt64BitsToDouble(bits);
        HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, value)], TestContext.Current.CancellationToken)
            .ShouldBe(ExpectedHash("operation=Primitive", "field=value;present=true;value=n:double:" + canonicalBits));
    }

    [Fact]
    public void CanonicalHasherPreservesFusedAndSeparatelyRoundedSubnormalResults()
    {
        // In units of the smallest subnormal, the exact product is offset + 3.
        // At the magnitude of the product, ties-to-even rounds that to offset + 4.
        double operand = BitConverter.UInt64BitsToDouble(0x0010000000000001UL);
        double offset = BitConverter.UInt64BitsToDouble(0x0028000000000000UL);
        double roundedProduct = 3d * operand;
        double separate = roundedProduct - offset;
        double fused = Math.FusedMultiplyAdd(3d, operand, -offset);

        HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, separate)], TestContext.Current.CancellationToken)
            .ShouldBe(ExpectedHash("operation=Primitive", "field=value;present=true;value=n:double:0000000000000004"));
        HexalithIdempotencyHasher.Compute("Primitive", [new IdempotencyField("value", true, fused)], TestContext.Current.CancellationToken)
            .ShouldBe(ExpectedHash("operation=Primitive", "field=value;present=true;value=n:double:0000000000000003"));
    }

    private static FileMutationRequest CreateFileMutation(FileMutationRequestFileOperationKind kind, FileMutationRequestTransportOperation transportOperation) =>
        new()
        {
            ExpectedFileVersion = 0,
            ExpectedLockFence = 1,
            FileOperationKind = kind,
            TransportOperation = transportOperation,
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            PathMetadata = new PathMetadata
            {
                NormalizedPath = "docs/readme.md",
                DisplayName = "readme.md",
                PathPolicyClass = PathMetadataPathPolicyClass.Metadata_only,
                UnicodeNormalization = PathMetadataUnicodeNormalization.NFC,
            },
            ContentHashReference = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            RequestSchemaVersion = "v2",
        };

    private static void AssertJsonSerializationRejected(Func<object?> action)
    {
        Exception exception = Should.Throw<Exception>(action);
        (exception is Newtonsoft.Json.JsonException || exception.InnerException is Newtonsoft.Json.JsonException)
            .ShouldBeTrue($"Expected a Json.NET validation exception for noncanonical exact response, got {exception.GetType().Name}.");
    }

    private static string MutateJson(string json, Action<JObject> mutation)
    {
        JObject value = JObject.Parse(json);
        mutation(value);
        return value.ToString(Formatting.None);
    }

    private static string ProblemJson(int status, string category, string code, bool retryable, string clientAction) =>
        JsonConvert.SerializeObject(new
        {
            type = "about:blank",
            title = ExactTitle(code) ?? "Legacy failure",
            status,
            category,
            code,
            message = ExactMessage(code) ?? "Synthetic legacy failure.",
            correlationId = "opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3",
            retryable,
            clientAction,
            details = new { visibility = status is 404 or 503 ? "redacted" : "metadata_only" },
        });

    private static JObject GenericProblemWithOptionalFields() => JObject.FromObject(new
    {
        type = "about:blank",
        title = "Validation failure",
        status = 400,
        detail = "The request did not satisfy the declared constraints.",
        instance = "/problems/validation/opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3",
        category = "validation_error",
        code = "validation_error",
        message = "Synthetic validation failure.",
        correlationId = "opaque_01HZY7Z6N7J4Q2X8Y9V0A1B2C3",
        retryable = false,
        clientAction = "revise_request",
        details = new
        {
            visibility = "metadata_only",
        },
    });

    private static string? ExactTitle(string code) => code switch
    {
        "resource_unavailable" => "Access unavailable",
        "range_unsatisfiable" => "Range unsatisfiable",
        "file_policy_unavailable" => "File policy unavailable",
        "content_evidence_invalid" => "Content evidence invalid",
        "d9_inline_limit_exceeded" => "Inline payload too large",
        "file_content_limit_exceeded" => "File content limit exceeded",
        _ => null,
    };

    private static string? ExactMessage(string code) => code switch
    {
        "resource_unavailable" => "The requested resource is unavailable.",
        "range_unsatisfiable" => "The requested byte range cannot be satisfied.",
        "file_policy_unavailable" => "The file policy cannot be verified for this request.",
        "content_evidence_invalid" => "The supplied content evidence is not valid.",
        "d9_inline_limit_exceeded" => "The inline payload exceeds the configured D-9 boundary.",
        "file_content_limit_exceeded" => "The file content exceeds the permitted maximum.",
        _ => null,
    };

    private static string ExpectedHash(params string[] lines)
    {
        string canonical = string.Join('\n', lines);
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return "sha256:" + Convert.ToHexString(digest).ToLowerInvariant();
    }

    private static string NormalizeLineEndings(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);

    private static string RedactDiagnosticOutput(string raw, string tempRoot)
    {
        // AC11: CI diagnostics must not include local absolute paths. Replace temp and repo roots
        // with bounded placeholders before embedding captured process output in failure messages.
        string redacted = raw.Replace(tempRoot, "<TEMP_ROOT>", StringComparison.OrdinalIgnoreCase);
        redacted = redacted.Replace(RepositoryRoot, "<REPOSITORY_ROOT>", StringComparison.OrdinalIgnoreCase);
        return redacted;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup. Locked files (Windows MSBuild residue) or long paths must not
            // mask the test's original outcome.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string RestoreIsolatedGenerationProject(string tempRoot)
    {
        string[] files =
        [
            "Directory.Build.props",
            "Directory.Packages.props",
            "global.json",
            "nuget.config",
            "references/Hexalith.Builds/Props/Directory.Packages.props",
            "src/Hexalith.Folders.Contracts/Hexalith.Folders.Contracts.csproj",
            "src/Hexalith.Folders.Contracts/openapi/hexalith.folders.v2.yaml",
            "src/Hexalith.Folders.Client/Hexalith.Folders.Client.csproj",
            "src/Hexalith.Folders.Client/nswag.json",
            "src/Hexalith.Folders.Client/Generation/Hexalith.Folders.Client.Generation.csproj",
            "src/Hexalith.Folders.Client/Generation/Program.cs",
            "src/Hexalith.Folders.Client/Generation/GeneratedClientPostProcessor.cs",
            "src/Hexalith.Folders.Client/Generation/Shared/Hexalith.Folders.Client.Generation.Shared.csproj",
            "src/Hexalith.Folders.Client/Generation/Shared/YamlContractLoader.cs",
            "src/Hexalith.Folders.Client/Generation/Shared/YamlNodeExtensions.cs",
        ];
        foreach (string file in files)
        {
            CopyRepositoryFile(file, tempRoot);
        }

        string project = Path.Combine(tempRoot, "src", "Hexalith.Folders.Client", "Hexalith.Folders.Client.csproj");
        string configFile = Path.Combine(tempRoot, "nuget.config");
        File.ReadAllBytes(configFile).ShouldBe(File.ReadAllBytes(Path.Combine(RepositoryRoot, "nuget.config")));
        ProcessResult restore = RunProcess("dotnet", $"restore \"{project}\" --configfile \"{configFile}\" -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low", tempRoot, 180_000);
        restore.ExitCode.ShouldBe(0, RedactDiagnosticOutput(restore.Output, tempRoot));
        return project;
    }

    private static ProcessResult RunIsolatedGeneration(string project, string tempRoot, string configuration, int timeoutMilliseconds)
    {
        string configFile = Path.Combine(tempRoot, "nuget.config");
        return RunProcess("dotnet", $"msbuild \"{project}\" -t:GenerateHexalithFoldersIdempotencyHelpers -p:Configuration={configuration} -p:RestoreConfigFile=\"{configFile}\"", tempRoot, timeoutMilliseconds);
    }

    private static void CopyRepositoryFile(string relativePath, string destinationRoot)
    {
        string source = Path.Combine(RepositoryRoot, relativePath);
        const string buildsPrefix = "references/Hexalith.Builds/";
        if (!File.Exists(source) && relativePath.StartsWith(buildsPrefix, StringComparison.Ordinal))
        {
            string siblingBuildsRoot = Path.GetFullPath(Path.Combine(RepositoryRoot, "..", "Hexalith.Builds"));
            source = Path.Combine(siblingBuildsRoot, relativePath[buildsPrefix.Length..]);
        }

        string destination = Path.Combine(destinationRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? destinationRoot);
        File.Copy(source, destination);
    }

    private static ProcessResult RunProcess(string fileName, string arguments, string workingDirectory, int timeoutMilliseconds)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Failed to start {fileName}.");
        StringBuilder output = new();
        object outputLock = new();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { lock (outputLock) { output.AppendLine(e.Data); } } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (outputLock) { output.AppendLine(e.Data); } } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(timeoutMilliseconds))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            process.WaitForExit();
            throw new TimeoutException($"{fileName} {arguments} did not exit within {timeoutMilliseconds}ms.");
        }

        process.WaitForExit();
        return new(process.ExitCode, output.ToString());
    }

    private static void AssertCorpusComparison(JsonElement corpusCase)
    {
        string classification = corpusCase.GetProperty("equivalence_classification").GetString() ?? string.Empty;
        string caseId = corpusCase.GetProperty("id").GetString() ?? "<unidentified>";
        string? category = corpusCase.GetProperty("category").GetString();
        JsonElement input = corpusCase.GetProperty("input");
        JsonElement comparison = corpusCase.GetProperty("comparison_input");

        if (category == "duplicate-json-key")
        {
            classification.ShouldBe("parser-rejected", caseId);
            var error = Should.Throw<JsonReaderException>(() => HexalithIdempotencyHasher.NormalizeJsonText(input.GetString()!));
            error.Message.ShouldContain($"Property with the name '{corpusCase.GetProperty("field_path").GetString()}' already exists", Case.Sensitive, caseId);
            _ = HexalithIdempotencyHasher.NormalizeJsonText(comparison.GetString()!);
            return;
        }

        // This compares raw SDK fields. Field-specific normalization belongs to the generated helper.
        bool expectEqual = classification switch
        {
            "equivalent-after-lexicographic-field-ordering" => true,
            "equivalent-after-generated-normalization-for-declared-normalization-insensitive-field" or
                "equivalent-only-when-field-declares-compatibility-normalization" or
                "equivalent-only-for-fields-declared-ulid-typed" or
                "equivalent-only-after-single-safe-decode-and-path-policy-validation" or
                "non-equivalent-by-default-for-casing-sensitive-string-field" or
                "non-equivalent-unless-generated-helper-declares-invisible-character-normalization" or
                "non-equivalent-unless-schema-declares-trimmed-field" or
                "non-equivalent-unless-schema-declares-default-equivalence" => false,
            // HTTP validates the key before hashing. Here the control character is escaped as field data.
            "parser-rejected" when category == "malformed-idempotency-key" => false,
            _ => throw new InvalidOperationException($"Unhandled classification '{classification}' for corpus case '{caseId}' ({category})."),
        };

        string left = ComputeCorpusHash(input);
        string right = ComputeCorpusHash(comparison);
        if (expectEqual)
        {
            left.ShouldBe(right, caseId);
        }
        else
        {
            left.ShouldNotBe(right, caseId);
        }
    }

    private static string ComputeCorpusHash(JsonElement value)
    {
        // The fixture has JSON types, but no declared CLR type. Use binary64 for fractional
        // numbers. Integers outside Int64 and UInt64 use the SDK's exact BigInteger JSON form.
        using JsonTextReader reader = new(new StringReader(value.GetRawText()))
        {
            DateParseHandling = DateParseHandling.None,
            FloatParseHandling = FloatParseHandling.Double,
        };
        JToken token = JToken.ReadFrom(reader, new JsonLoadSettings
        {
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
        });
        // The SDK rejects a non-finite scalar. Guard nested values too, before Json.NET
        // serializes infinity inside a container as a string.
        if (token is JContainer container && container.Descendants().OfType<JValue>()
            .Any(item => item.Value is double number && !double.IsFinite(number)))
        {
            throw new InvalidOperationException("Corpus JSON contains a non-finite number.");
        }

        object? material = token switch
        {
            JValue { Value: System.Numerics.BigInteger } when value.TryGetUInt64(out ulong number) => number,
            JValue scalar => scalar.Value,
            _ => token,
        };

        return HexalithIdempotencyHasher.Compute("Corpus", [new IdempotencyField("synthetic_field", true, material)], TestContext.Current.CancellationToken);
    }

    private static IReadOnlyList<OpenApiOperation> LoadOperations()
    {
        YamlMappingNode root = YamlContractLoader.LoadYaml(Path.Combine(RepositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml"));
        List<OpenApiOperation> operations = [];

        foreach (KeyValuePair<YamlNode, YamlNode> pathEntry in RequiredMapping(root, "paths").Children)
        {
            YamlMappingNode path = pathEntry.Value.ShouldBeMapping("path item");
            IReadOnlyList<OpenApiParameter> pathParameters = EnumerateParameters(path).ToArray();
            foreach (KeyValuePair<YamlNode, YamlNode> methodEntry in path.Children)
            {
                string method = methodEntry.Key.ShouldBeScalar("method").Value ?? string.Empty;
                if (method is not ("get" or "post" or "put" or "patch" or "delete"))
                {
                    continue;
                }

                YamlMappingNode operation = methodEntry.Value.ShouldBeMapping("operation");
                string operationId = RequiredScalar(operation, "operationId");
                string? requestSchema = TryReadRequestSchema(operation);
                IReadOnlyList<string> fields = ReadStringSequence(operation, "x-hexalith-idempotency-equivalence");
                IReadOnlyList<OpenApiParameter> parameters = [.. pathParameters, .. EnumerateParameters(operation)];
                operations.Add(new OpenApiOperation(operationId, requestSchema, fields, parameters));
            }
        }

        return operations;
    }

    private static IEnumerable<OpenApiParameter> EnumerateParameters(YamlMappingNode mapping)
    {
        if (!mapping.Children.TryGetValue(new YamlScalarNode("parameters"), out YamlNode? parametersNode))
        {
            yield break;
        }

        foreach (YamlNode parameterNode in parametersNode.ShouldBeSequence("parameters"))
        {
            YamlMappingNode parameter = parameterNode.ShouldBeMapping("parameter");
            string name = parameter.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? referenceNode)
                ? (referenceNode.ShouldBeScalar("$ref").Value ?? string.Empty).Split('/').Last()
                : RequiredScalar(parameter, "name");
            yield return new OpenApiParameter(NormalizeName(name), name);
        }
    }

    private static string LocateRepositoryRoot() => LocateRepositoryRoot(typeof(ClientGenerationTests).Assembly.Location, AppContext.BaseDirectory);

    private static string LocateRepositoryRoot(string assemblyLocation, string applicationBaseDirectory, Func<string>? getWorkingDirectory = null)
    {
        // Single-file publish can leave Assembly.Location empty.
        string? startDirectoryPath = Path.GetDirectoryName(assemblyLocation);
        if (string.IsNullOrEmpty(startDirectoryPath))
        {
            startDirectoryPath = string.IsNullOrEmpty(applicationBaseDirectory)
                ? (getWorkingDirectory ?? Directory.GetCurrentDirectory)()
                : applicationBaseDirectory;
        }

        return RepositoryTestPaths.FindRoot(startDirectoryPath)
            ?? throw new InvalidOperationException("Could not locate Hexalith.Folders.slnx from the SDK test directory.");
    }

    // ToCamelCase and NormalizeName now live in YamlContractLoader (Hexalith.Folders.Client.Generation.Shared)
    // so the generator and tests share one canonical implementation. Round 4 review (P8).
    private static string ToCamelCase(string snakeOrKebab) => YamlContractLoader.ToParameterName(snakeOrKebab);

    private static HashSet<string> CollectRequestSchemaNamesForTest(
        YamlMappingNode root,
        YamlMappingNode components,
        YamlMappingNode schemas)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (YamlNode pathItemNode in RequiredMapping(root, "paths").Children.Values)
        {
            foreach ((YamlNode methodNode, YamlNode operationNode) in pathItemNode.ShouldBeMapping("path item").Children)
            {
                string method = methodNode.ShouldBeScalar("method").Value ?? string.Empty;
                if (method is not ("get" or "post" or "put" or "patch" or "delete")
                    || operationNode is not YamlMappingNode operation
                    || !operation.Children.TryGetValue(new YamlScalarNode("requestBody"), out YamlNode? requestBodyNode))
                {
                    continue;
                }

                YamlMappingNode requestBody = requestBodyNode.ShouldBeMapping("requestBody");
                if (requestBody.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? requestBodyReference))
                {
                    string reference = requestBodyReference.ShouldBeScalar("requestBody $ref").Value ?? string.Empty;
                    const string prefix = "#/components/requestBodies/";
                    reference.ShouldStartWith(prefix);
                    requestBody = RequiredMapping(components, "requestBodies")
                        .Children[new YamlScalarNode(reference[prefix.Length..])]
                        .ShouldBeMapping("referenced requestBody");
                }

                CollectSchemaReferencesForTest(requestBody, schemas, names);
            }
        }

        return names;
    }

    private static void CollectSchemaReferencesForTest(
        YamlNode node,
        YamlMappingNode schemas,
        HashSet<string> names)
    {
        if (node is YamlMappingNode mapping)
        {
            if (mapping.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? referenceNode))
            {
                string reference = referenceNode.ShouldBeScalar("schema $ref").Value ?? string.Empty;
                const string prefix = "#/components/schemas/";
                if (reference.StartsWith(prefix, StringComparison.Ordinal))
                {
                    string name = reference[prefix.Length..];
                    if (names.Add(name)
                        && schemas.Children.TryGetValue(new YamlScalarNode(name), out YamlNode? schema))
                    {
                        CollectSchemaReferencesForTest(schema, schemas, names);
                    }
                }
            }

            foreach (YamlNode child in mapping.Children.Values)
            {
                CollectSchemaReferencesForTest(child, schemas, names);
            }
        }
        else if (node is YamlSequenceNode sequence)
        {
            foreach (YamlNode child in sequence.Children)
            {
                CollectSchemaReferencesForTest(child, schemas, names);
            }
        }
    }

    private static bool ContainsEnumForTest(
        YamlMappingNode schema,
        YamlMappingNode schemas,
        HashSet<YamlMappingNode> visiting)
    {
        if (!visiting.Add(schema))
        {
            return false;
        }

        try
        {
            if (schema.Children.ContainsKey(new YamlScalarNode("enum")))
            {
                return true;
            }

            if (TryResolveLocalSchemaRefForTest(schema, schemas, out YamlMappingNode? target)
                && ContainsEnumForTest(target!, schemas, visiting))
            {
                return true;
            }

            foreach (string keyword in new[] { "allOf", "oneOf", "anyOf" })
            {
                if (schema.Children.TryGetValue(new YamlScalarNode(keyword), out YamlNode? sequenceNode)
                    && sequenceNode is YamlSequenceNode sequence
                    && sequence.Children.OfType<YamlMappingNode>().Any(branch => ContainsEnumForTest(branch, schemas, visiting)))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            visiting.Remove(schema);
        }
    }

    private static bool IsNullSchemaForTest(
        YamlMappingNode schema,
        YamlMappingNode schemas,
        HashSet<YamlMappingNode> visiting)
    {
        if (!visiting.Add(schema))
        {
            return false;
        }

        try
        {
            if (schema.Children.ContainsKey(new YamlScalarNode("enum")))
            {
                return false;
            }

            if (TryResolveLocalSchemaRefForTest(schema, schemas, out YamlMappingNode? target))
            {
                return IsNullSchemaForTest(target!, schemas, visiting);
            }

            if (schema.Children.TryGetValue(new YamlScalarNode("type"), out YamlNode? typeNode))
            {
                if (typeNode is YamlScalarNode scalar)
                {
                    return string.Equals(scalar.Value, "null", StringComparison.Ordinal);
                }

                if (typeNode is YamlSequenceNode sequence)
                {
                    return sequence.Children.Count > 0
                        && sequence.Children.All(static item => item is YamlScalarNode s && string.Equals(s.Value, "null", StringComparison.Ordinal));
                }
            }

            return false;
        }
        finally
        {
            visiting.Remove(schema);
        }
    }

    private static bool TryResolveLocalSchemaRefForTest(
        YamlMappingNode schema,
        YamlMappingNode schemas,
        out YamlMappingNode? targetMapping)
    {
        targetMapping = null;
        if (!schema.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? referenceNode))
        {
            return false;
        }

        string reference = referenceNode.ShouldBeScalar("$ref").Value ?? string.Empty;
        const string prefix = "#/components/schemas/";
        if (!reference.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string targetName = reference[prefix.Length..];
        if (schemas.Children.TryGetValue(new YamlScalarNode(targetName), out YamlNode? targetNode)
            && targetNode is YamlMappingNode mapping)
        {
            targetMapping = mapping;
            return true;
        }

        return false;
    }

    private static bool IsNonEnumNumericSchemaForTest(
        YamlMappingNode propertySchema,
        YamlMappingNode schemas,
        HashSet<YamlMappingNode> visiting)
    {
        if (!visiting.Add(propertySchema))
        {
            return false;
        }

        try
        {
            if (ContainsEnumForTest(propertySchema, schemas, new HashSet<YamlMappingNode>(ReferenceEqualityComparer.Instance)))
            {
                return false;
            }

            if (TryResolveLocalSchemaRefForTest(propertySchema, schemas, out YamlMappingNode? target)
                && IsNonEnumNumericSchemaForTest(target!, schemas, visiting))
            {
                return true;
            }

            if (propertySchema.Children.TryGetValue(new YamlScalarNode("type"), out YamlNode? typeNode))
            {
                if (typeNode is YamlScalarNode scalar)
                {
                    return scalar.Value is "integer" or "number";
                }

                if (typeNode is YamlSequenceNode sequence)
                {
                    return sequence.Children.Any(static item => item is YamlScalarNode s && s.Value is "integer" or "number")
                        && sequence.Children.All(static item => item is YamlScalarNode s && s.Value is "integer" or "number" or "null");
                }
            }

            if (propertySchema.Children.TryGetValue(new YamlScalarNode("allOf"), out YamlNode? allOfNode)
                && allOfNode is YamlSequenceNode allOfSequence)
            {
                YamlMappingNode[] branches = allOfSequence.Children.OfType<YamlMappingNode>().ToArray();
                if (branches.Any(branch => ContainsEnumForTest(branch, schemas, new HashSet<YamlMappingNode>(ReferenceEqualityComparer.Instance))))
                {
                    return false;
                }

                return branches.Any(branch => IsNonEnumNumericSchemaForTest(branch, schemas, visiting));
            }

            foreach (string unionKeyword in new[] { "oneOf", "anyOf" })
            {
                if (propertySchema.Children.TryGetValue(new YamlScalarNode(unionKeyword), out YamlNode? unionNode)
                    && unionNode is YamlSequenceNode unionSequence)
                {
                    YamlMappingNode[] branches = unionSequence.Children.OfType<YamlMappingNode>().ToArray();
                    if (branches.Length == 0 || branches.Length != unionSequence.Children.Count)
                    {
                        continue;
                    }

                    bool hasNumeric = false;
                    bool allNullOrNumeric = true;
                    foreach (YamlMappingNode branch in branches)
                    {
                        if (ContainsEnumForTest(branch, schemas, new HashSet<YamlMappingNode>(ReferenceEqualityComparer.Instance)))
                        {
                            allNullOrNumeric = false;
                            break;
                        }

                        if (IsNonEnumNumericSchemaForTest(branch, schemas, visiting))
                        {
                            hasNumeric = true;
                        }
                        else if (!IsNullSchemaForTest(branch, schemas, new HashSet<YamlMappingNode>(ReferenceEqualityComparer.Instance)))
                        {
                            allNullOrNumeric = false;
                            break;
                        }
                    }

                    if (allNullOrNumeric && hasNumeric)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
        finally
        {
            visiting.Remove(propertySchema);
        }
    }

    private sealed record OpenApiOperation(string OperationId, string? RequestSchema, IReadOnlyList<string> IdempotencyFields, IReadOnlyList<OpenApiParameter> Parameters);

    private sealed record OpenApiParameter(string Field, string Name);

    private sealed record ProcessResult(int ExitCode, string Output);

    private sealed class StaticResponseHandler(HttpStatusCode statusCode, string json, string mediaType = "application/json") : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            RequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(json, Encoding.UTF8, mediaType),
                RequestMessage = request,
            };
        }
    }
}

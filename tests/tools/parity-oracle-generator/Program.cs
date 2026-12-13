using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using static GeneratorConstants;

GeneratorOptions options = GeneratorOptions.Parse(args);

if (options.InitializeBaseline)
{
    string historicalV1Path = Path.GetFullPath(Path.Combine(
        options.RepositoryRoot,
        "src",
        "Hexalith.Folders.Contracts",
        "openapi",
        "hexalith.folders.v1.yaml"));
    if (string.Equals(options.ContractPath, historicalV1Path, StringComparison.OrdinalIgnoreCase)
        || string.Equals(options.ContractPath, options.PreviousSpinePath, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            "prerequisite-drift: --initialize-baseline requires the v2 candidate contract and a distinct previous-spine output.");
    }

    byte[] baselineContractBytes = ReadRequiredBytes(options.ContractPath);
    YamlMappingNode rootForBaseline = ParseYaml(options.ContractPath, baselineContractBytes);
    if (!rootForBaseline.Children.ContainsKey(new YamlScalarNode("x-hexalith-pd10-candidate")))
    {
        throw new InvalidOperationException(
            "prerequisite-drift: --initialize-baseline contract is not marked as the PD10 v2 candidate.");
    }
    List<Diagnostic> baselineDiagnostics = [];
    IReadOnlyList<OperationModel> baselineOps = EnumerateOperations(rootForBaseline, baselineDiagnostics)
        .OrderBy(o => o.OperationId, StringComparer.Ordinal)
        .ToArray();
    ValidateOperationInventory(baselineOps, baselineDiagnostics);
    if (File.Exists(options.PreviousSpinePath) && !options.ForceBaselineOverwrite)
    {
        throw new InvalidOperationException(
            "prerequisite-drift: baseline already exists; pass --force-baseline-overwrite to replace it intentionally.");
    }
    string baselineRoot = Path.GetPathRoot(options.PreviousSpinePath)!;
    ValidateNoSymbolicLinks(baselineRoot, Path.GetRelativePath(baselineRoot, options.PreviousSpinePath),
        "prerequisite-drift: baseline output must not traverse symbolic links or reparse points.");
    string baselineYaml = RenderBaseline(baselineOps, options.ContractPath, baselineContractBytes);
    Directory.CreateDirectory(Path.GetDirectoryName(options.PreviousSpinePath) ?? ".");
    using (FileStream baselineStream = new(options.PreviousSpinePath,
        options.ForceBaselineOverwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None))
    using (StreamWriter writer = new(baselineStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
    {
        writer.Write(baselineYaml);
    }
    Console.WriteLine($"Wrote baseline with {baselineOps.Count} operations to {options.PreviousSpinePath}");
    return 0;
}

List<Diagnostic> diagnostics = [];
byte[] contractBytes = ReadRequiredBytes(options.ContractPath);
byte[] schemaBytes = ReadRequiredBytes(options.SchemaPath);
YamlMappingNode root = ParseYaml(options.ContractPath, contractBytes);
IReadOnlyList<OperationModel> operations = EnumerateOperations(root, diagnostics)
    .OrderBy(o => o.OperationId, StringComparer.Ordinal)
    .ToArray();
ValidateOperationInventory(operations, diagnostics);
ValidatePreviousSpine(options.PreviousSpinePath, operations, diagnostics, options.AllowEmptyBaseline, options.RepositoryRoot);

string output = RenderOracle(operations, diagnostics, contractBytes, schemaBytes);
ValidateOracleAgainstSchema(output, schemaBytes);
Directory.CreateDirectory(Path.GetDirectoryName(options.OutputPath) ?? ".");
File.WriteAllText(options.OutputPath, output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
return 0;

static void ValidateOracleAgainstSchema(string oracle, byte[] schemaBytes)
{
    using StreamReader schemaReader = new(new MemoryStream(schemaBytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
    using JsonDocument schema = JsonDocument.Parse(schemaReader.ReadToEnd());
    using StringReader reader = new(oracle);
    YamlStream yaml = new();
    yaml.Load(reader);
    if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlSequenceNode rows)
    {
        throw new InvalidOperationException("parity-schema-drift: generated parity oracle must be one YAML sequence.");
    }

    for (int index = 0; index < rows.Children.Count; index++)
    {
        ValidateSchemaNode(rows.Children[index], schema.RootElement, schema.RootElement, $"$[{index}]");
    }
}

static void ValidateSchemaNode(YamlNode value, JsonElement schema, JsonElement schemaRoot, string path)
{
    if (schema.TryGetProperty("$ref", out JsonElement reference))
    {
        schema = ResolveSchemaReference(schemaRoot, reference.GetString()
            ?? throw new InvalidOperationException($"parity-schema-drift: null $ref at {path}."));
    }

    if (schema.TryGetProperty("type", out JsonElement type))
    {
        ValidateSchemaType(value, type.GetString(), path);
    }

    if (schema.TryGetProperty("enum", out JsonElement enumValues)
        && !enumValues.EnumerateArray().Any(candidate => ScalarEqualsJson(value, candidate)))
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} is outside the declared enum.");
    }

    if (schema.TryGetProperty("const", out JsonElement constant) && !ScalarEqualsJson(value, constant))
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} does not equal the declared const.");
    }

    if (value is YamlMappingNode mapping)
    {
        ValidateSchemaObject(mapping, schema, schemaRoot, path);
    }
    else if (value is YamlSequenceNode sequence)
    {
        ValidateSchemaArray(sequence, schema, schemaRoot, path);
    }
    else if (value is YamlScalarNode scalar)
    {
        ValidateSchemaScalar(scalar, schema, path);
    }
}

static void ValidateSchemaObject(
    YamlMappingNode value,
    JsonElement schema,
    JsonElement schemaRoot,
    string path)
{
    Dictionary<string, YamlNode> properties = [];
    foreach ((YamlNode keyNode, YamlNode child) in value.Children)
    {
        if (keyNode is not YamlScalarNode { Value: { } key })
        {
            throw new InvalidOperationException($"parity-schema-drift: {path} contains a non-scalar key.");
        }

        properties.Add(key, child);
    }

    if (schema.TryGetProperty("required", out JsonElement required))
    {
        foreach (JsonElement requiredName in required.EnumerateArray())
        {
            string name = requiredName.GetString()!;
            if (!properties.ContainsKey(name))
            {
                throw new InvalidOperationException($"parity-schema-drift: {path} is missing required property '{name}'.");
            }
        }
    }

    Dictionary<string, JsonElement> declared = schema.TryGetProperty("properties", out JsonElement declaredProperties)
        ? declaredProperties.EnumerateObject().ToDictionary(static property => property.Name, static property => property.Value, StringComparer.Ordinal)
        : [];
    bool closed = schema.TryGetProperty("additionalProperties", out JsonElement additional)
        && additional.ValueKind == JsonValueKind.False;
    foreach ((string name, YamlNode child) in properties)
    {
        if (declared.TryGetValue(name, out JsonElement childSchema))
        {
            ValidateSchemaNode(child, childSchema, schemaRoot, $"{path}.{name}");
        }
        else if (closed)
        {
            throw new InvalidOperationException($"parity-schema-drift: {path} contains undeclared property '{name}'.");
        }
    }
}

static void ValidateSchemaArray(
    YamlSequenceNode value,
    JsonElement schema,
    JsonElement schemaRoot,
    string path)
{
    if (schema.TryGetProperty("minItems", out JsonElement minimum)
        && value.Children.Count < minimum.GetInt32())
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} has fewer than minItems entries.");
    }

    if (schema.TryGetProperty("maxItems", out JsonElement maximum)
        && value.Children.Count > maximum.GetInt32())
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} has more than maxItems entries.");
    }

    if (schema.TryGetProperty("uniqueItems", out JsonElement unique)
        && unique.ValueKind == JsonValueKind.True
        && value.Children.Select(CanonicalYaml).Distinct(StringComparer.Ordinal).Count() != value.Children.Count)
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} contains duplicate entries.");
    }

    if (schema.TryGetProperty("items", out JsonElement itemSchema))
    {
        for (int index = 0; index < value.Children.Count; index++)
        {
            ValidateSchemaNode(value.Children[index], itemSchema, schemaRoot, $"{path}[{index}]");
        }
    }
}

static void ValidateSchemaScalar(YamlScalarNode value, JsonElement schema, string path)
{
    string text = value.Value ?? string.Empty;
    if (schema.TryGetProperty("minLength", out JsonElement minimum) && text.Length < minimum.GetInt32())
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} is shorter than minLength.");
    }

    if (schema.TryGetProperty("maxLength", out JsonElement maximum) && text.Length > maximum.GetInt32())
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} is longer than maxLength.");
    }

    if (schema.TryGetProperty("pattern", out JsonElement pattern)
        && !Regex.IsMatch(text, pattern.GetString()!, RegexOptions.CultureInvariant))
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} does not match its declared pattern.");
    }
}

static void ValidateSchemaType(YamlNode value, string? type, string path)
{
    bool valid = type switch
    {
        "object" => value is YamlMappingNode,
        "array" => value is YamlSequenceNode,
        "string" => value is YamlScalarNode,
        "integer" => value is YamlScalarNode { Style: ScalarStyle.Plain } scalar
            && long.TryParse(scalar.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
        "boolean" => value is YamlScalarNode { Style: ScalarStyle.Plain } scalar
            && bool.TryParse(scalar.Value, out _),
        null => true,
        _ => throw new InvalidOperationException($"parity-schema-drift: unsupported JSON Schema type '{type}' at {path}."),
    };
    if (!valid)
    {
        throw new InvalidOperationException($"parity-schema-drift: {path} is not of declared type '{type}'.");
    }
}

static JsonElement ResolveSchemaReference(JsonElement root, string reference)
{
    if (!reference.StartsWith("#/", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"parity-schema-drift: external schema reference '{reference}' is unsupported.");
    }

    JsonElement current = root;
    foreach (string rawSegment in reference[2..].Split('/'))
    {
        string segment = rawSegment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
        if (!current.TryGetProperty(segment, out current))
        {
            throw new InvalidOperationException($"parity-schema-drift: unresolved schema reference '{reference}'.");
        }
    }

    return current;
}

static bool ScalarEqualsJson(YamlNode value, JsonElement expected)
{
    if (value is not YamlScalarNode scalar)
    {
        return false;
    }

    return expected.ValueKind switch
    {
        JsonValueKind.String => string.Equals(scalar.Value, expected.GetString(), StringComparison.Ordinal),
        JsonValueKind.Number => long.TryParse(scalar.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long actual)
            && expected.TryGetInt64(out long expectedInteger)
            && actual == expectedInteger,
        JsonValueKind.True => string.Equals(scalar.Value, "true", StringComparison.OrdinalIgnoreCase),
        JsonValueKind.False => string.Equals(scalar.Value, "false", StringComparison.OrdinalIgnoreCase),
        JsonValueKind.Null => scalar.Value is null,
        _ => false,
    };
}

static string CanonicalYaml(YamlNode value)
{
    StringBuilder builder = new();
    using StringWriter writer = new(builder, CultureInfo.InvariantCulture);
    YamlStream stream = new(new YamlDocument(value));
    stream.Save(writer, assignAnchors: false);
    return builder.ToString();
}

static IReadOnlyList<OperationModel> EnumerateOperations(YamlMappingNode root, List<Diagnostic> diagnostics)
{
    HashSet<string> pathItemReservedKeys = new(StringComparer.Ordinal)
    {
        "parameters", "summary", "description", "servers", "$ref",
    };
    HashSet<string> recognizedMethods = new(StringComparer.Ordinal)
    {
        "get", "post", "put", "patch", "delete",
    };
    HashSet<string> nonInventoryMethods = new(StringComparer.Ordinal)
    {
        "head", "options", "trace",
    };

    List<OperationModel> operations = [];
    Dictionary<string, OperationModel> routeIdentities = new(StringComparer.Ordinal);

    foreach (KeyValuePair<YamlNode, YamlNode> pathEntry in RequiredMapping(root, "paths").Children)
    {
        if (pathEntry.Key is not YamlScalarNode pathKeyScalar)
        {
            throw new InvalidOperationException("prerequisite-drift: non-scalar key under OpenAPI paths.");
        }

        string? rawPath = pathKeyScalar.Value;
        if (rawPath is null || string.IsNullOrWhiteSpace(rawPath) || rawPath == "~")
        {
            throw new InvalidOperationException("prerequisite-drift: empty or null path key in OpenAPI paths.");
        }

        string path = rawPath;
        YamlMappingNode pathItem = pathEntry.Value.AsMapping($"path item '{path}'");
        IReadOnlyList<ParameterModel>? pathParameters = null;

        foreach (KeyValuePair<YamlNode, YamlNode> methodEntry in pathItem.Children)
        {
            string methodKey = methodEntry.Key.AsScalar("method").Value ?? string.Empty;
            string method = methodKey.ToLowerInvariant();

            // OpenAPI 3.x permits arbitrary vendor extensions (`x-*`) at the path-item level. Skip
            // them as metadata-only inputs rather than treating them as malformed HTTP methods.
            if (method.StartsWith("x-", StringComparison.Ordinal))
            {
                continue;
            }

            if (pathItemReservedKeys.Contains(method))
            {
                if (method == "$ref")
                {
                    throw new InvalidOperationException($"prerequisite-drift: path '{path}' uses path-item $ref which is not supported by this generator.");
                }
                continue;
            }

            if (nonInventoryMethods.Contains(method))
            {
                diagnostics.Add(new Diagnostic(
                    Level: "warning",
                    Category: "non_inventory_method",
                    OperationId: null,
                    SourcePointer: "paths",
                    Message: $"HTTP method '{method}' is not part of the parity inventory and was skipped."));
                continue;
            }

            if (!recognizedMethods.Contains(method))
            {
                throw new InvalidOperationException($"prerequisite-drift: unsupported HTTP method '{methodKey}' at path '{path}'.");
            }

            YamlMappingNode operation = methodEntry.Value.AsMapping($"operation {method} {path}");
            string operationId = RequiredScalar(operation, "operationId");
            ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
            ValidateOperationIdShape(operationId);

            pathParameters ??= EnumerateParameters(pathItem, root, $"paths.{path}.parameters").ToArray();
            IReadOnlyList<ParameterModel> parameters = [.. pathParameters, .. EnumerateParameters(operation, root, $"operation {operationId} parameters")];
            OperationSchemaReferences.Validate(root, pathItem, operation, operationId);
            string[] tags = ReadStringSequence(operation, "tags").ToArray();
            string[] idempotencyFields = ReadStringSequence(operation, "x-hexalith-idempotency-equivalence").ToArray();
            string[] errorCategories = ReadStringSequence(operation, "x-hexalith-canonical-error-categories")
                .Select(NormalizeErrorCategory)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            string[] auditKeys = ReadAuditMetadataKeys(operation)
                .Order(StringComparer.Ordinal)
                .ToArray();
            string[] statusCodes = ReadResponseStatusCodes(operation, operationId);
            string? readConsistency = ReadConsistencyClass(operation);
            // An operation-level parameter overrides a path-level parameter of the same name and location.
            ParameterModel? idempotencyHeader = parameters.LastOrDefault(static p => p.IsIdempotencyHeader);
            bool declaresIdempotencyKey = operation.Children.ContainsKey(new YamlScalarNode("x-hexalith-idempotency-key"));
            bool requiresIdempotencyKey = idempotencyHeader is { IsRequired: true }
                && ReadNestedScalar(operation, "x-hexalith-idempotency-key", "required") == "true";
            string? idempotencyTier = ReadOptionalScalar(operation, "x-hexalith-idempotency-ttl-tier");
            IReadOnlyDictionary<string, string> idempotencyBehavior = ReadIdempotencyBehavior(operation);
            string? readKeyRejection = ReadOptionalScalar(operation, "x-hexalith-read-idempotency-key");
            string correlationHeader = ReadNestedScalar(operation, "x-hexalith-correlation", "correlationHeader") ?? "X-Correlation-Id";
            AuthorizationMetadata? authorization = ReadAuthorization(operation);
            // Treat `x-hexalith-parity-dimensions: null` (or an explicit empty mapping) as undeclared so
            // the reference_pending diagnostic still fires; only a populated extension counts.
            bool hasParityDimensions = HasNonEmptyExtension(operation, "x-hexalith-parity-dimensions");

            OperationModel model = new(
                Method: method,
                Path: NormalizePath(path),
                OperationId: operationId,
                Tags: tags,
                Parameters: parameters,
                HasIdempotencyKey: requiresIdempotencyKey,
                DeclaresIdempotencyKey: declaresIdempotencyKey || idempotencyHeader is not null,
                IdempotencyFields: idempotencyFields,
                IdempotencyTier: idempotencyTier,
                IdempotencyBehavior: idempotencyBehavior,
                ReadKeyRejection: readKeyRejection,
                ReadConsistencyClass: readConsistency,
                StatusCodes: statusCodes,
                ErrorCategories: errorCategories,
                AuditMetadataKeys: auditKeys,
                CorrelationHeader: correlationHeader,
                Authorization: authorization,
                HasParityDimensions: hasParityDimensions);

            string routeKey = method + " " + NormalizePath(path);
            if (routeIdentities.TryGetValue(routeKey, out OperationModel? existing))
            {
                throw new InvalidOperationException(
                    $"prerequisite-drift: route '{routeKey}' bound to both operationId '{existing.OperationId}' and '{operationId}'.");
            }
            routeIdentities[routeKey] = model;
            operations.Add(model);
        }
    }

    return operations;
}

static string[] ReadResponseStatusCodes(YamlMappingNode operation, string operationId)
{
    List<string> statuses = [];
    foreach (YamlNode responseKey in RequiredMapping(operation, "responses").Children.Keys)
    {
        if (responseKey is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
        {
            throw new InvalidOperationException(
                $"prerequisite-drift: operation {operationId} has a non-scalar or empty OpenAPI response key.");
        }

        string value = scalar.Value;
        if (!Regex.IsMatch(value, "^(?:[1-5](?:[0-9]{2}|[xX]{2})|default)$", RegexOptions.CultureInvariant))
        {
            throw new InvalidOperationException(
                $"prerequisite-drift: operation {operationId} has malformed OpenAPI response key '{value}'.");
        }

        statuses.Add(value.Equals("default", StringComparison.Ordinal) ? value : value.ToUpperInvariant());
    }

    return statuses.Order(StringComparer.Ordinal).ToArray();
}

static void ValidateOperationInventory(IReadOnlyList<OperationModel> operations, List<Diagnostic> diagnostics)
{
    foreach (IGrouping<string, OperationModel> duplicate in operations.GroupBy(o => o.OperationId, StringComparer.Ordinal).Where(g => g.Count() > 1))
    {
        throw new InvalidOperationException($"prerequisite-drift: duplicate operationId '{duplicate.Key}'.");
    }

    foreach (OperationModel operation in operations)
    {
        if (operation.ErrorCategories.Count == 0)
        {
            throw new InvalidOperationException($"prerequisite-drift: operation {operation.OperationId} lacks x-hexalith-canonical-error-categories.");
        }

        if (operation.AuditMetadataKeys.Count == 0)
        {
            throw new InvalidOperationException($"prerequisite-drift: operation {operation.OperationId} lacks x-hexalith-audit-metadata-keys.");
        }

        foreach (string auditKey in operation.AuditMetadataKeys)
        {
            if (!AuditKeyPattern.IsMatch(auditKey))
            {
                throw new InvalidOperationException(
                    $"prerequisite-drift: operation {operation.OperationId} audit metadata key '{auditKey}' violates pattern ^[a-z][a-z0-9_]*$.");
            }
        }

        if (!operation.HasParityDimensions)
        {
            diagnostics.Add(new Diagnostic(
                Level: "reference_pending",
                Category: "missing_parity_dimensions",
                OperationId: operation.OperationId,
                SourcePointer: $"paths.{operation.Path}.{operation.Method}",
                Message: "x-hexalith-parity-dimensions not declared on operation; reference-pending until canonical metadata is supplied."));
        }

        if (operation.Authorization is null)
        {
            diagnostics.Add(new Diagnostic(
                Level: "reference_pending",
                Category: "missing_authorization_metadata",
                OperationId: operation.OperationId,
                SourcePointer: $"paths.{operation.Path}.{operation.Method}",
                Message: "x-hexalith-authorization not declared on operation; auth_outcome_class falls back to error-category inference."));
        }

        if (operation.IsMutatingCommand)
        {
            if (!operation.HasIdempotencyKey || operation.IdempotencyFields.Count == 0)
            {
                throw new InvalidOperationException($"prerequisite-drift: mutating operation {operation.OperationId} lacks required idempotency metadata.");
            }

            if (operation.IdempotencyFields.Distinct(StringComparer.Ordinal).Count() != operation.IdempotencyFields.Count)
            {
                throw new InvalidOperationException($"prerequisite-drift: operation {operation.OperationId} declares duplicate idempotency fields.");
            }

            if (!operation.IdempotencyFields.SequenceEqual(operation.IdempotencyFields.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"prerequisite-drift: operation {operation.OperationId} idempotency fields are not ordinal-sorted.");
            }

            if (operation.IdempotencyTier is not ("mutation" or "commit"))
            {
                throw new InvalidOperationException($"prerequisite-drift: mutating operation {operation.OperationId} lacks a fixed idempotency retention tier.");
            }

            Dictionary<string, string> expectedBehavior = new(StringComparer.Ordinal)
            {
                ["newKey"] = "execute_once",
                ["liveEquivalent"] = "replay_same_logical_result",
                ["liveDifferent"] = "idempotency_conflict",
                ["expiredEquivalent"] = "idempotency_key_expired",
                ["expiredDifferent"] = "idempotency_key_expired",
            };
            if (operation.IdempotencyBehavior.Count != expectedBehavior.Count
                || expectedBehavior.Any(cell => !operation.IdempotencyBehavior.TryGetValue(cell.Key, out string? actual)
                    || !string.Equals(actual, cell.Value, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"prerequisite-drift: mutating operation {operation.OperationId} lacks the complete five-cell idempotency behavior matrix.");
            }

            if (!operation.ErrorCategories.Contains("idempotency_conflict", StringComparer.Ordinal)
                || !operation.ErrorCategories.Contains("idempotency_key_expired", StringComparer.Ordinal)
                || !operation.StatusCodes.Contains("409", StringComparer.Ordinal)
                || operation.ReadKeyRejection is not null)
            {
                throw new InvalidOperationException($"prerequisite-drift: mutating operation {operation.OperationId} lacks canonical conflict/expiry errors or accepts read-key metadata.");
            }
        }
        else
        {
            if (operation.DeclaresIdempotencyKey || operation.IdempotencyFields.Count > 0)
            {
                throw new InvalidOperationException($"prerequisite-drift: non-mutating operation {operation.OperationId} accepts idempotency metadata.");
            }

            if (string.IsNullOrWhiteSpace(operation.ReadConsistencyClass))
            {
                throw new InvalidOperationException($"prerequisite-drift: non-mutating operation {operation.OperationId} lacks x-hexalith-read-consistency.");
            }

            if (operation.IdempotencyTier is not null
                || operation.IdempotencyBehavior.Count > 0
                || operation.ReadKeyRejection != "idempotency_key_not_allowed"
                || !operation.ErrorCategories.Contains("validation_error", StringComparer.Ordinal)
                || !operation.StatusCodes.Contains("400", StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"prerequisite-drift: non-mutating operation {operation.OperationId} lacks canonical read-key rejection.");
            }
        }

        foreach (string category in operation.ErrorCategories)
        {
            if (!OutcomeMappings.TryGetValue(category, out _))
            {
                throw new InvalidOperationException(
                    $"prerequisite-drift: operation {operation.OperationId} declares canonical category '{category}' with no behavioral parity mapping. Update Adapter Outcome Parity rule table before emission.");
            }
        }
    }
}

static void ValidatePreviousSpine(string previousSpinePath, IReadOnlyList<OperationModel> currentOperations, List<Diagnostic> diagnostics, bool allowEmptyBaseline, string repositoryRoot)
{
    if (!File.Exists(previousSpinePath))
    {
        throw new InvalidOperationException("prerequisite-drift: previous-spine.yaml is missing.");
    }

    YamlMappingNode previous;
    try
    {
        previous = LoadYaml(previousSpinePath);
    }
    catch (Exception ex)
    {
        throw new InvalidOperationException($"prerequisite-drift: previous-spine.yaml is unparseable: {ex.Message}");
    }

    if (!previous.Children.TryGetValue(new YamlScalarNode("operations"), out YamlNode? operationsNode))
    {
        throw new InvalidOperationException("prerequisite-drift: previous-spine.yaml lacks operations.");
    }

    if (operationsNode is YamlScalarNode { Value: null or "" })
    {
        throw new InvalidOperationException("prerequisite-drift: previous-spine.yaml operations is null.");
    }

    YamlSequenceNode operationsSeq = operationsNode as YamlSequenceNode
        ?? throw new InvalidOperationException("prerequisite-drift: previous-spine.yaml operations must be a sequence.");

    if (operationsSeq.Children.Count == 0)
    {
        if (!allowEmptyBaseline)
        {
            throw new InvalidOperationException(
                "prerequisite-drift: previous-spine.yaml has empty operations and --allow-empty-baseline was not passed. Run with --initialize-baseline to capture the current spine.");
        }

        diagnostics.Add(new Diagnostic(
            Level: "warning",
            Category: "empty_previous_spine_baseline",
            OperationId: null,
            SourcePointer: "tests/fixtures/previous-spine.yaml",
            Message: "Previous spine baseline is empty; symmetric drift detection is disabled until a captured baseline is committed."));
        return;
    }

    HashSet<string> previousOperationIds = new(StringComparer.Ordinal);
    foreach (YamlNode previousNode in operationsSeq)
    {
        if (previousNode is YamlMappingNode previousMapping
            && previousMapping.Children.TryGetValue(new YamlScalarNode("operation_id"), out YamlNode? idNode)
            && idNode is YamlScalarNode idScalar
            && !string.IsNullOrEmpty(idScalar.Value))
        {
            previousOperationIds.Add(idScalar.Value!);
        }
    }

    HashSet<string> currentIdentities = currentOperations.Select(o => o.Identity).ToHashSet(StringComparer.Ordinal);
    Dictionary<string, OperationModel> currentByRoute = currentOperations.ToDictionary(o => o.Method + " " + o.Path, o => o, StringComparer.Ordinal);
    Dictionary<string, OperationModel> currentByOperationId = currentOperations.ToDictionary(o => o.OperationId, o => o, StringComparer.Ordinal);
    string historicalV1Path = HistoricalV1Path(Path.Combine(repositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi"));
    Dictionary<string, OperationModel> historicalV1ByOperationId = EnumerateOperations(LoadYaml(historicalV1Path), [])
        .ToDictionary(o => o.OperationId, StringComparer.Ordinal);

    foreach (YamlNode node in operationsSeq)
    {
        if (node is not YamlMappingNode operation)
        {
            throw new InvalidOperationException("prerequisite-drift: previous-spine.yaml operation entry must be a mapping.");
        }

        string operationId = ReadFlexibleScalar(operation, "operation_id", "operationId");
        string method = ReadFlexibleScalar(operation, "method", "http_method").ToLowerInvariant();
        string path = NormalizePath(ReadFlexibleScalar(operation, "path", "normalized_path"));
        string identity = method + " " + path + " " + operationId;

        if (historicalV1ByOperationId.TryGetValue(operationId, out OperationModel? historical))
        {
            string[] requiredHistoricalFields =
            [
                "historical_v1_status_codes",
                "historical_v1_canonical_error_categories",
                "historical_v1_status_code_fingerprint_sha256",
                "historical_v1_error_vocabulary_fingerprint_sha256",
            ];
            string? missingHistoricalField = requiredHistoricalFields.FirstOrDefault(
                field => !operation.Children.ContainsKey(new YamlScalarNode(field)));
            if (missingHistoricalField is not null)
            {
                throw new InvalidOperationException(
                    $"previous-spine-drift: operation '{operationId}' is missing required historical field '{missingHistoricalField}'.");
            }

            string[] historicalStatuses = ReadStringSequence(operation, "historical_v1_status_codes").Order(StringComparer.Ordinal).ToArray();
            string[] historicalCategories = ReadStringSequence(operation, "historical_v1_canonical_error_categories").Order(StringComparer.Ordinal).ToArray();
            if (!historicalStatuses.SequenceEqual(historical.StatusCodes, StringComparer.Ordinal)
                || ReadFlexibleScalar(operation, "historical_v1_status_code_fingerprint_sha256") != Fingerprint(historical.StatusCodes))
            {
                throw new InvalidOperationException($"previous-spine-drift: historical v1 status-code fingerprint changed for '{operationId}'.");
            }
            if (!historicalCategories.SequenceEqual(historical.ErrorCategories, StringComparer.Ordinal)
                || ReadFlexibleScalar(operation, "historical_v1_error_vocabulary_fingerprint_sha256") != Fingerprint(historical.ErrorCategories))
            {
                throw new InvalidOperationException($"previous-spine-drift: historical v1 error vocabulary fingerprint changed for '{operationId}'.");
            }
        }
        else if (currentByOperationId.ContainsKey(operationId))
        {
            throw new InvalidOperationException(
                $"previous-spine-drift: operation '{operationId}' is absent from the immutable historical v1 spine.");
        }

        if (currentByOperationId.TryGetValue(operationId, out OperationModel? current))
        {
            string[] previousStatusCodes = ReadStringSequence(operation, "status_codes").Order(StringComparer.Ordinal).ToArray();
            string[] previousCategories = ReadStringSequence(operation, "canonical_error_categories").Order(StringComparer.Ordinal).ToArray();
            string statusFingerprint = ReadFlexibleScalar(operation, "status_code_fingerprint_sha256");
            string errorFingerprint = ReadFlexibleScalar(operation, "error_vocabulary_fingerprint_sha256");
            if (!previousStatusCodes.SequenceEqual(current.StatusCodes, StringComparer.Ordinal)
                || statusFingerprint != Fingerprint(current.StatusCodes))
            {
                throw new InvalidOperationException($"previous-spine-drift: status-code surface changed for '{operationId}'.");
            }
            if (!previousCategories.SequenceEqual(current.ErrorCategories, StringComparer.Ordinal)
                || errorFingerprint != Fingerprint(current.ErrorCategories))
            {
                throw new InvalidOperationException($"previous-spine-drift: error vocabulary changed for '{operationId}'.");
            }

            if (ReadOptionalScalar(operation, "idempotency_contract_fingerprint_sha256") != IdempotencyContractFingerprint(current))
            {
                throw new InvalidOperationException($"previous-spine-drift: idempotency contract fingerprint is missing or changed for '{operationId}'.");
            }
        }

        if (currentIdentities.Contains(identity))
        {
            continue;
        }

        if (HasApprovedDeprecation(operation, repositoryRoot))
        {
            continue;
        }

        bool routeMatches = currentByRoute.TryGetValue(method + " " + path, out OperationModel? renamed);
        bool operationIdMatches = currentByOperationId.TryGetValue(operationId, out OperationModel? moved);

        if (routeMatches && operationIdMatches)
        {
            throw new InvalidOperationException(
                $"prerequisite-drift: previous operation '{operationId}' both renamed (route '{method} {path}' now binds '{renamed!.OperationId}') and moved (id '{operationId}' now at '{moved!.Method} {moved.Path}') without approved deprecation.");
        }

        if (routeMatches)
        {
            throw new InvalidOperationException(
                $"prerequisite-drift: previous operationId '{operationId}' renamed to '{renamed!.OperationId}' at route '{method} {path}' without approved deprecation.");
        }

        if (operationIdMatches)
        {
            throw new InvalidOperationException(
                $"prerequisite-drift: previous operation '{operationId}' moved from '{method} {path}' to '{moved!.Method} {moved.Path}' without approved deprecation.");
        }

        throw new InvalidOperationException(
            $"prerequisite-drift: previous operation removed without approved deprecation '{identity}'.");
    }

    // Additive-drift check. Only enforced when the baseline explicitly declares an
    // `approved_additions:` key — its presence is the opt-in marker that the baseline is treated as
    // a complete inventory. Synthetic test baselines that omit the key are not subject to this gate
    // (they typically list a single fixture operation rather than the full Contract Spine).
    if (!previous.Children.ContainsKey(new YamlScalarNode("approved_additions")))
    {
        return;
    }

    HashSet<string> approvedAdditions = ReadApprovedAdditions(previous);
    foreach (OperationModel current in currentOperations)
    {
        if (previousOperationIds.Contains(current.OperationId) || approvedAdditions.Contains(current.OperationId))
        {
            continue;
        }

        throw new InvalidOperationException(
            $"prerequisite-drift: current operationId '{current.OperationId}' is not in the previous-spine baseline and is not listed under approved_additions. "
            + "Either add the operationId to `approved_additions:` in tests/fixtures/previous-spine.yaml or rerun with --initialize-baseline after an intentional sweep.");
    }
}

static HashSet<string> ReadApprovedAdditions(YamlMappingNode previous)
{
    HashSet<string> approved = new(StringComparer.Ordinal);
    if (!previous.Children.TryGetValue(new YamlScalarNode("approved_additions"), out YamlNode? node))
    {
        return approved;
    }

    if (node is YamlScalarNode { Value: null or "" })
    {
        return approved;
    }

    if (node is not YamlSequenceNode sequence)
    {
        throw new InvalidOperationException("prerequisite-drift: previous-spine.yaml approved_additions must be a sequence of operationIds.");
    }

    foreach (YamlNode entry in sequence)
    {
        if (entry is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
        {
            throw new InvalidOperationException("prerequisite-drift: previous-spine.yaml approved_additions entries must be non-empty scalar operationIds.");
        }

        approved.Add(scalar.Value!);
    }

    return approved;
}

static string RenderOracle(
    IReadOnlyList<OperationModel> operations,
    IReadOnlyList<Diagnostic> diagnostics,
    byte[] contractBytes,
    byte[] schemaBytes)
{
    StringBuilder builder = new();
    builder.Append("# generated_by: tests/tools/parity-oracle-generator\n");
    builder.Append("# contract_spine_sha256: ").Append(NormalizedSha256(contractBytes)).Append('\n');
    builder.Append("# parity_schema_sha256: ").Append(NormalizedSha256(schemaBytes)).Append('\n');
    builder.Append("# contract_spine_raw_sha256: ").Append(Convert.ToHexStringLower(SHA256.HashData(contractBytes))).Append('\n');
    builder.Append("# parity_schema_raw_sha256: ").Append(Convert.ToHexStringLower(SHA256.HashData(schemaBytes))).Append('\n');
    builder.Append("# source_authority: openapi-operation-metadata + idempotency-and-parity-rules + architecture-adapter-parity-contract\n");
    builder.Append("# diagnostics_count: ").Append(diagnostics.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');

    // Sort diagnostics deterministically. The final tiebreakers on SourcePointer + Message guarantee
    // byte-stable ordering even when two diagnostics share the (Level, Category, OperationId) triplet
    // — for example, two reference_pending entries with OperationId=null produced by enumeration of
    // a YAML mapping whose key order is not guaranteed.
    foreach (Diagnostic diagnostic in diagnostics
                 .OrderBy(d => d.Level, StringComparer.Ordinal)
                 .ThenBy(d => d.Category, StringComparer.Ordinal)
                 .ThenBy(d => d.OperationId ?? string.Empty, StringComparer.Ordinal)
                 .ThenBy(d => d.SourcePointer ?? string.Empty, StringComparer.Ordinal)
                 .ThenBy(d => d.Message, StringComparer.Ordinal))
    {
        builder.Append("# diagnostic: level=").Append(diagnostic.Level)
               .Append(" category=").Append(diagnostic.Category)
               .Append(" operation=").Append(diagnostic.OperationId ?? "-")
               .Append(" source=").Append(diagnostic.SourcePointer ?? "-")
               .Append(" message=").Append(SafeCommentText(diagnostic.Message))
               .Append('\n');
    }

    foreach (OperationModel operation in operations)
    {
        RenderRow(builder, operation);
    }

    return builder.ToString();
}

static void RenderRow(StringBuilder builder, OperationModel operation)
{
    string family = operation.OperationFamily;
    builder.Append("- operation_id: ").Append(Quote(operation.OperationId)).Append('\n');
    builder.Append("  operation_family: ").Append(Quote(family)).Append('\n');
    builder.Append("  read_consistency_class: ").Append(Quote(operation.IsMutatingCommand ? "not_applicable" : operation.ReadConsistencyClass!)).Append('\n');
    builder.Append("  idempotency_contract:\n");
    builder.Append("    retention_tier: ").Append(Quote(operation.IdempotencyTier ?? "not_applicable")).Append('\n');
    foreach (string cell in new[] { "newKey", "liveEquivalent", "liveDifferent", "expiredEquivalent", "expiredDifferent" })
    {
        builder.Append("    ").Append(cell).Append(": ")
            .Append(Quote(operation.IsMutatingCommand ? operation.IdempotencyBehavior[cell] : "not_applicable"))
            .Append('\n');
    }

    builder.Append("    read_key: ").Append(Quote(operation.ReadKeyRejection ?? "not_applicable")).Append('\n');
    builder.Append("  transport_parity:\n");
    builder.Append("    auth_outcome_class: ").Append(Quote(AuthOutcomeClass(operation))).Append('\n');
    builder.Append("    error_code_set:\n");
    foreach (string category in operation.ErrorCategories)
    {
        builder.Append("      - ").Append(Quote(category)).Append('\n');
    }

    builder.Append("    idempotency_key_rule: ").Append(Quote(IdempotencyRule(operation))).Append('\n');
    builder.Append("    audit_metadata_keys:\n");
    foreach (string key in operation.AuditMetadataKeys)
    {
        builder.Append("      - ").Append(Quote(key)).Append('\n');
    }

    builder.Append("    correlation_field_path: ").Append(Quote("headers." + operation.CorrelationHeader)).Append('\n');
    builder.Append("    terminal_states:\n");
    foreach (string state in TerminalStates(operation).OrderBy(s => s, StringComparer.Ordinal))
    {
        builder.Append("      - ").Append(Quote(state)).Append('\n');
    }

    OutcomeMapping successOutcome = OutcomeMappings["success"];
    builder.Append("  behavioral_parity:\n");
    builder.Append("    pre_sdk_error_class: ").Append(Quote(successOutcome.PreSdkErrorClass)).Append('\n');
    builder.Append("    idempotency_key_sourcing: ").Append(Quote(IdempotencyKeySourcing(operation))).Append('\n');
    builder.Append("    correlation_id_sourcing: ").Append(Quote("caller_provided")).Append('\n');
    builder.Append("    task_id_sourcing: ").Append(Quote(TaskIdSourcing(operation))).Append('\n');
    builder.Append("    credential_sourcing: ").Append(Quote("sdk_configuration")).Append('\n');
    builder.Append("    cli_exit_code: ").Append(successOutcome.CliExitCode.ToString(CultureInfo.InvariantCulture)).Append('\n');
    builder.Append("    mcp_failure_kind: ").Append(Quote(successOutcome.McpFailureKind)).Append('\n');

    builder.Append("  outcome_mapping:\n");
    foreach (string category in operation.ErrorCategories)
    {
        OutcomeMapping mapping = OutcomeMappings[category];
        builder.Append("    - canonical_error_category: ").Append(Quote(category)).Append('\n');
        builder.Append("      cli_exit_code: ").Append(mapping.CliExitCode.ToString(CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("      mcp_failure_kind: ").Append(Quote(mapping.McpFailureKind)).Append('\n');
        builder.Append("      pre_sdk_error_class: ").Append(Quote(mapping.PreSdkErrorClass)).Append('\n');
    }

    builder.Append("  adapter_expectations:\n");
    foreach (string adapter in AdapterExpectations(operation).OrderBy(a => a, StringComparer.Ordinal))
    {
        builder.Append("    - ").Append(Quote(adapter)).Append('\n');
    }

    builder.Append("  ownership:\n");
    builder.Append("    owner_workstream: ").Append(Quote("C13 parity oracle generation")).Append('\n');
    builder.Append("    future_test_use: ").Append(Quote("SDK, REST, CLI, and MCP parity tests consume this generated row.")).Append('\n');
    builder.Append("    known_omissions:\n");
    builder.Append("      - ").Append(Quote("Runtime adapter behavior is implemented by later Epic 5 stories.")).Append('\n');
    builder.Append("    mutation_rules:\n");
    builder.Append("      - ").Append(Quote("Regenerate from the Contract Spine; do not hand-edit operation rows.")).Append('\n');
    builder.Append("    non_policy_placeholder: true\n");
    builder.Append("    synthetic_data_only: true\n");
}

static string HistoricalV1Path(string directory)
{
    string retained = Path.Combine(directory, "baselines", "hexalith.folders.v1.pd10.yaml");
    return File.Exists(retained) ? retained : Path.Combine(directory, "hexalith.folders.v1.yaml");
}

static string RenderBaseline(IReadOnlyList<OperationModel> operations, string contractPath, byte[] contractBytes)
{
    StringBuilder builder = new();
    builder.Append("version: pd10-v2-candidate-baseline\n");
    builder.Append("source_marker: generated-from-pd10-v2-openapi\n");
    builder.Append("contract_sha256: ").Append(NormalizedSha256(contractBytes)).Append('\n');
    string historicalV1Path = HistoricalV1Path(Path.GetDirectoryName(contractPath)!);
    Dictionary<string, OperationModel> historicalByOperationId = [];
    if (File.Exists(historicalV1Path))
    {
        byte[] historicalBytes = ReadRequiredBytes(historicalV1Path);
        builder.Append("historical_v1_sha256: ").Append(NormalizedSha256(historicalBytes)).Append('\n');
        historicalByOperationId = EnumerateOperations(ParseYaml(historicalV1Path, historicalBytes), [])
            .ToDictionary(o => o.OperationId, StringComparer.Ordinal);
    }
    builder.Append("intent: PD10 v2 baseline with route, status-code, canonical-error, and idempotency fingerprints for symmetric drift detection.\n");
    builder.Append("ownership:\n");
    builder.Append("  owner_workstream: Phase 1 Contract Spine and drift-detection stories\n");
    builder.Append("  future_test_use: Symmetric drift detection input for parity-oracle generation.\n");
    builder.Append("  known_omissions:\n");
    builder.Append("    - Request and success-payload schema fingerprints remain outside this operation-surface baseline.\n");
    builder.Append("  mutation_rules:\n");
    builder.Append("    - Replace via the generator's --initialize-baseline command after intentional contract changes.\n");
    builder.Append("    - Add explicit deprecation entries for intentionally removed or renamed operations.\n");
    builder.Append("    - Add new operationIds to `approved_additions:` to acknowledge a sanctioned addition.\n");
    builder.Append("  non_policy_placeholder: true\n");
    builder.Append("  synthetic_data_only: true\n");
    builder.Append("approved_additions: []\n");
    builder.Append("operations:\n");
    foreach (OperationModel operation in operations.OrderBy(o => o.OperationId, StringComparer.Ordinal))
    {
        builder.Append("  - operation_id: ").Append(Quote(operation.OperationId)).Append('\n');
        builder.Append("    method: ").Append(Quote(operation.Method)).Append('\n');
        builder.Append("    path: ").Append(Quote(operation.Path)).Append('\n');
        builder.Append("    status_codes:\n");
        foreach (string statusCode in operation.StatusCodes)
        {
            builder.Append("      - ").Append(Quote(statusCode)).Append('\n');
        }
        builder.Append("    canonical_error_categories:\n");
        foreach (string category in operation.ErrorCategories)
        {
            builder.Append("      - ").Append(Quote(category)).Append('\n');
        }
        builder.Append("    status_code_fingerprint_sha256: ").Append(Fingerprint(operation.StatusCodes)).Append('\n');
        builder.Append("    error_vocabulary_fingerprint_sha256: ").Append(Fingerprint(operation.ErrorCategories)).Append('\n');
        builder.Append("    idempotency_contract_fingerprint_sha256: ").Append(IdempotencyContractFingerprint(operation)).Append('\n');
        OperationModel historical = historicalByOperationId[operation.OperationId];
        builder.Append("    historical_v1_status_codes:\n");
        foreach (string statusCode in historical.StatusCodes)
        {
            builder.Append("      - ").Append(Quote(statusCode)).Append('\n');
        }
        builder.Append("    historical_v1_canonical_error_categories:\n");
        foreach (string category in historical.ErrorCategories)
        {
            builder.Append("      - ").Append(Quote(category)).Append('\n');
        }
        builder.Append("    historical_v1_status_code_fingerprint_sha256: ").Append(Fingerprint(historical.StatusCodes)).Append('\n');
        builder.Append("    historical_v1_error_vocabulary_fingerprint_sha256: ").Append(Fingerprint(historical.ErrorCategories)).Append('\n');
    }

    return builder.ToString();
}

static string AuthOutcomeClass(OperationModel operation)
{
    // Audit-access-denied is its own bucket distinct from generic ACL denial.
    if (operation.ErrorCategories.Contains("audit_access_denied", StringComparer.Ordinal))
    {
        return "audit_access_denied";
    }

    // Folder ACL and tenant access denials are the canonical "authorized but denied" outcomes for
    // operations that reach the tenant + folder authorization layers. They MUST be checked before
    // credential-missing so an operation declaring both does not collapse to the wrong bucket.
    if (operation.ErrorCategories.Contains("folder_acl_denied", StringComparer.Ordinal))
    {
        return "folder_acl_denied";
    }

    if (operation.ErrorCategories.Contains("tenant_access_denied", StringComparer.Ordinal) ||
        operation.ErrorCategories.Contains("cross_tenant_access_denied", StringComparer.Ordinal))
    {
        return "tenant_access_denied";
    }

    // Credential-missing only when no authorization-layer denial category is declared. Note that
    // 'authentication_failure' (which most operations declare) is intentionally NOT routed here:
    // it represents a credential validity issue at the authentication layer, not the absence of a
    // credential reference, so collapsing it would mask folder/tenant authorization signal.
    if (operation.ErrorCategories.Contains("credential_missing", StringComparer.Ordinal) ||
        operation.ErrorCategories.Contains("credential_reference_invalid", StringComparer.Ordinal))
    {
        return "credential_missing";
    }

    return operation.ErrorCategories.Contains("not_found", StringComparer.Ordinal)
        ? "safe_not_found"
        : "tenant_authorized";
}

static string IdempotencyRule(OperationModel operation)
{
    if (!operation.IsMutatingCommand)
    {
        return "not_accepted_for_non_mutating_operation";
    }

    return operation.IdempotencyFields.Contains("operation_id", StringComparer.Ordinal)
        ? "required_with_operation_id"
        : "required_for_mutating_command";
}

static string IdempotencyKeySourcing(OperationModel operation) =>
    operation.IsMutatingCommand ? "caller_provided" : "not_accepted";

static string TaskIdSourcing(OperationModel operation)
{
    bool taskScoped =
        operation.Parameters.Any(p => p.Field == "task_id") ||
        operation.IdempotencyFields.Contains("task_id", StringComparer.Ordinal);
    return taskScoped ? "caller_provided" : "not_task_scoped";
}

static string[] TerminalStates(OperationModel operation)
{
    if (operation.IsMutatingCommand)
    {
        return ["accepted"];
    }

    return operation.OperationFamily switch
    {
        "context_query" => ["context_returned"],
        "audit" => ["audit_returned"],
        "operations_console_projection" => ["projection_returned"],
        _ => ["projected"],
    };
}

static string[] AdapterExpectations(OperationModel operation)
{
    List<string> adapters = ["rest", "sdk", "cli", "mcp"];
    if (operation.OperationFamily == "operations_console_projection")
    {
        adapters.Add("ui");
    }

    return adapters.ToArray();
}

static IEnumerable<ParameterModel> EnumerateParameters(YamlMappingNode mapping, YamlMappingNode root, string source)
{
    if (!mapping.Children.TryGetValue(new YamlScalarNode("parameters"), out YamlNode? parametersNode))
    {
        yield break;
    }

    foreach (YamlNode node in parametersNode.AsSequence("parameters"))
    {
        YamlMappingNode parameter = node.AsMapping("parameter");
        string name;
        string wireName;
        if (parameter.Children.TryGetValue(new YamlScalarNode("$ref"), out YamlNode? referenceNode))
        {
            string referencePath = referenceNode.AsScalar("$ref").Value ?? string.Empty;
            const string prefix = "#/components/parameters/";
            if (!referencePath.StartsWith(prefix, StringComparison.Ordinal)
                || referencePath[prefix.Length..].Contains('/'))
            {
                throw new InvalidOperationException($"prerequisite-drift: {source} requires a local component parameter reference.");
            }

            string componentName = referencePath[prefix.Length..]
                .Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (!RequiredMapping(root, "components").Children.TryGetValue(new YamlScalarNode("parameters"), out YamlNode? componentsNode)
                || componentsNode is not YamlMappingNode components
                || !components.Children.TryGetValue(new YamlScalarNode(componentName), out YamlNode? componentNode)
                || componentNode is not YamlMappingNode component
                || !component.Children.TryGetValue(new YamlScalarNode("name"), out YamlNode? nameNode)
                || nameNode is not YamlScalarNode { Value: { } componentParameterName })
            {
                throw new InvalidOperationException($"prerequisite-drift: {source} has an unresolved component parameter name.");
            }
            _ = NormalizeName(componentParameterName, $"{source} at {referencePath}");
            string referenceFragment = referencePath.Split('/').Last();
            name = StripParameterReferenceSuffix(referenceFragment);
            wireName = componentParameterName;
            parameter = component;
        }
        else
        {
            name = RequiredScalar(parameter, "name");
            wireName = name;
        }

        yield return new ParameterModel(
            NormalizeName(name, source),
            IsIdempotencyHeader: ReadOptionalScalar(parameter, "in") == "header"
                && string.Equals(wireName, "Idempotency-Key", StringComparison.OrdinalIgnoreCase),
            IsRequired: ReadOptionalScalar(parameter, "required") == "true");
    }
}

static string StripParameterReferenceSuffix(string referenceFragment)
{
    // Strip only suffixes that match the canonical component-name convention
    // <Field><PascalCaseSuffix> where the prefix begins with an uppercase letter and the suffix
    // is a recognized parameter-location word. This protects legitimate parameter names that
    // happen to end in 'Header', 'Path', etc. (e.g. AuthorizationHeader → would be wrongly
    // stripped to Authorization).
    string[] suffixes = ["Header", "Parameter", "Query", "Path"];
    foreach (string suffix in suffixes)
    {
        if (!referenceFragment.EndsWith(suffix, StringComparison.Ordinal))
        {
            continue;
        }

        int prefixLength = referenceFragment.Length - suffix.Length;
        if (prefixLength <= 0)
        {
            continue;
        }

        // Only strip when the prefix is multi-character AND ends with a lowercase letter or digit
        // followed by the suffix's leading uppercase letter — i.e. the canonical
        // 'idempotencyKeyHeader' / 'TaskIdHeader' shape. A reference fragment that is itself just
        // 'AuthorizationHeader' (single concept) has only uppercase letters separated by the suffix
        // boundary and is left intact.
        char prevChar = referenceFragment[prefixLength - 1];
        if (char.IsLower(prevChar) || char.IsDigit(prevChar))
        {
            return referenceFragment[..prefixLength];
        }
    }

    return referenceFragment;
}

static string? ReadOptionalScalar(YamlMappingNode mapping, string key)
    => mapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? node)
        ? node.AsScalar(key).Value
        : null;

static IReadOnlyDictionary<string, string> ReadIdempotencyBehavior(YamlMappingNode operation)
{
    if (!operation.Children.TryGetValue(new YamlScalarNode("x-hexalith-idempotency-behavior"), out YamlNode? node))
    {
        return new Dictionary<string, string>(StringComparer.Ordinal);
    }

    return node.AsMapping("x-hexalith-idempotency-behavior").Children.ToDictionary(
        static pair => pair.Key.AsScalar("idempotency behavior cell").Value ?? string.Empty,
        static pair => pair.Value.AsScalar("idempotency behavior outcome").Value ?? string.Empty,
        StringComparer.Ordinal);
}

static bool HasNonEmptyExtension(YamlMappingNode operation, string key)
{
    if (!operation.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? node))
    {
        return false;
    }

    return node switch
    {
        YamlScalarNode scalar => !string.IsNullOrEmpty(scalar.Value) && scalar.Value != "~",
        YamlMappingNode mapping => mapping.Children.Count > 0,
        YamlSequenceNode sequence => sequence.Children.Count > 0,
        _ => true,
    };
}

static string? ReadConsistencyClass(YamlMappingNode operation)
{
    const string extension = "x-hexalith-read-consistency";
    if (!operation.Children.TryGetValue(new YamlScalarNode(extension), out YamlNode? node))
    {
        return null;
    }
    string operationId = RequiredScalar(operation, "operationId");

    if (node is not YamlMappingNode mapping
        || mapping.Children.Count != 2
        || !mapping.Children.TryGetValue(new YamlScalarNode("class"), out YamlNode? classNode)
        || classNode is not YamlScalarNode { Value: { } raw }
        || string.IsNullOrWhiteSpace(raw)
        || !mapping.Children.TryGetValue(new YamlScalarNode("freshnessBehavior"), out YamlNode? freshnessNode)
        || freshnessNode is not YamlScalarNode { Value: { } freshness }
        || string.IsNullOrWhiteSpace(freshness)
        || IsYamlNull(freshnessNode))
    {
        throw new InvalidOperationException(
            $"prerequisite-drift: operation {operationId} x-hexalith-read-consistency must contain only non-empty scalar class and freshnessBehavior fields.");
    }

    string normalized = raw.Replace("_", "-", StringComparison.Ordinal);
    if (normalized is not ("snapshot-per-task" or "read-your-writes" or "eventually-consistent"))
    {
        throw new InvalidOperationException(
            $"prerequisite-drift: operation {operationId} x-hexalith-read-consistency class is outside the declared read-consistency vocabulary.");
    }
    return normalized;
}

static bool IsYamlNull(YamlNode node) => node is YamlScalarNode scalar
    && (string.Equals(scalar.Tag.ToString(), "tag:yaml.org,2002:null", StringComparison.Ordinal)
        || ((scalar.Style is ScalarStyle.Plain or ScalarStyle.Any)
            && (scalar.Value is null or "" or "~" || string.Equals(scalar.Value, "null", StringComparison.OrdinalIgnoreCase))));

static AuthorizationMetadata? ReadAuthorization(YamlMappingNode operation)
{
    if (!operation.Children.TryGetValue(new YamlScalarNode("x-hexalith-authorization"), out YamlNode? node))
    {
        return null;
    }

    YamlMappingNode mapping = node.AsMapping("x-hexalith-authorization");
    string requirement = mapping.Children.TryGetValue(new YamlScalarNode("requirement"), out YamlNode? req)
        ? req.AsScalar("requirement").Value ?? string.Empty
        : string.Empty;
    string tenantAuthority = mapping.Children.TryGetValue(new YamlScalarNode("tenantAuthority"), out YamlNode? auth)
        ? auth.AsScalar("tenantAuthority").Value ?? string.Empty
        : string.Empty;
    string safeDenial = mapping.Children.TryGetValue(new YamlScalarNode("safeDenial"), out YamlNode? denial)
        ? denial.AsScalar("safeDenial").Value ?? string.Empty
        : string.Empty;

    return new AuthorizationMetadata(requirement, tenantAuthority, safeDenial);
}

static IEnumerable<string> ReadAuditMetadataKeys(YamlMappingNode operation)
{
    if (!operation.Children.TryGetValue(new YamlScalarNode("x-hexalith-audit-metadata-keys"), out YamlNode? node))
    {
        yield break;
    }

    HashSet<string> seen = new(StringComparer.Ordinal);
    foreach (YamlNode item in node.AsSequence("x-hexalith-audit-metadata-keys"))
    {
        string name = RequiredScalar(item.AsMapping("audit metadata key"), "name");
        if (!seen.Add(name))
        {
            throw new InvalidOperationException($"prerequisite-drift: operation {RequiredScalar(operation, "operationId")} duplicate x-hexalith-audit-metadata-keys name.");
        }

        yield return name;
    }
}

static IReadOnlyList<string> ReadStringSequence(YamlMappingNode mapping, string key)
{
    if (!mapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? node))
    {
        return [];
    }

    return node.AsSequence(key).Children.Select(c => c.AsScalar(key).Value ?? string.Empty).ToArray();
}

static string? ReadNestedScalar(YamlMappingNode mapping, string parent, string key)
{
    if (!mapping.Children.TryGetValue(new YamlScalarNode(parent), out YamlNode? node))
    {
        return null;
    }

    YamlMappingNode parentMapping = node.AsMapping(parent);
    return parentMapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value)
        ? value.AsScalar(key).Value
        : null;
}

static string ReadFlexibleScalar(YamlMappingNode mapping, params string[] keys)
{
    foreach (string key in keys)
    {
        if (mapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value))
        {
            return value.AsScalar(key).Value ?? string.Empty;
        }
    }

    throw new InvalidOperationException($"prerequisite-drift: previous-spine entry missing required scalar '{string.Join("|", keys)}'.");
}

static bool HasApprovedDeprecation(YamlMappingNode operation, string repositoryRoot)
{
    if (!operation.Children.TryGetValue(new YamlScalarNode("deprecation"), out YamlNode? deprecationNode))
    {
        return false;
    }

    if (!deprecationNode.AsMapping("deprecation").Children.TryGetValue(new YamlScalarNode("approved"), out YamlNode? approvedNode))
    {
        return false;
    }

    string raw = approvedNode.AsScalar("approved").Value ?? string.Empty;
    if (!YamlBooleanTrueLiterals.Contains(raw))
    {
        return false;
    }

    YamlMappingNode deprecation = deprecationNode.AsMapping("deprecation");
    _ = ReadDeprecationEvidenceScalar(deprecation, "rationale");
    _ = ReadDeprecationEvidenceScalar(deprecation, "approval_reference");
    _ = ReadDeprecationEvidenceScalar(deprecation, "effective_date");
    string approvalSource = ReadDeprecationEvidenceScalar(deprecation, "approval_source");
    ValidateRepositoryRelativeApprovalSource(repositoryRoot, approvalSource);
    return true;
}

static string ReadDeprecationEvidenceScalar(YamlMappingNode deprecation, string key)
{
    if (!deprecation.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value))
    {
        throw new InvalidOperationException($"previous-spine-drift: approved deprecation is missing metadata field '{key}'.");
    }

    string scalar = value.AsScalar(key).Value ?? string.Empty;
    if (string.IsNullOrWhiteSpace(scalar))
    {
        throw new InvalidOperationException($"previous-spine-drift: approved deprecation metadata field '{key}' must be a non-empty scalar.");
    }

    if (scalar.Contains('\r') || scalar.Contains('\n'))
    {
        throw new InvalidOperationException($"previous-spine-drift: approved deprecation metadata field '{key}' must be a single-line scalar.");
    }

    return scalar;
}

static void ValidateRepositoryRelativeApprovalSource(string repositoryRoot, string approvalSource)
{
    if (Path.IsPathRooted(approvalSource) || approvalSource.Contains("://", StringComparison.Ordinal))
    {
        throw new InvalidOperationException("previous-spine-drift: approved deprecation approval_source must be a repository-relative path.");
    }

    string normalizedRoot = Path.GetFullPath(repositoryRoot);
    string fullSource = Path.GetFullPath(Path.Combine(normalizedRoot, approvalSource));
    string rootWithSeparator = normalizedRoot.EndsWith(Path.DirectorySeparatorChar)
        ? normalizedRoot
        : normalizedRoot + Path.DirectorySeparatorChar;
    StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    if (!fullSource.StartsWith(rootWithSeparator, pathComparison))
    {
        throw new InvalidOperationException("previous-spine-drift: approved deprecation approval_source escapes the repository root.");
    }

    if (!File.Exists(fullSource))
    {
        throw new InvalidOperationException($"previous-spine-drift: approved deprecation approval_source does not exist: {approvalSource}");
    }

    ValidateNoSymbolicLinks(normalizedRoot, approvalSource,
        "previous-spine-drift: approved deprecation approval_source must not traverse symbolic links or reparse points.");
}

static void ValidateNoSymbolicLinks(string root, string relativePath, string diagnostic)
{
    string current = root;
    foreach (string segment in relativePath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
    {
        current = Path.Combine(current, segment);
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(current);
        }
        catch (FileNotFoundException)
        {
            break;
        }
        catch (DirectoryNotFoundException)
        {
            break;
        }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException(diagnostic);
        }
    }
}

static string NormalizeErrorCategory(string category) => category switch
{
    // Removed silent rewrite for provider_outcome_unknown → unknown_provider_outcome (Story 1.13 P-26).
    // Generator now requires the OpenAPI Contract Spine to use the canonical 'unknown_provider_outcome' name.
    _ => category,
};

static string NormalizePath(string path)
{
    string trimmed = path.Trim();
    if (trimmed.Length > 1 && trimmed.EndsWith('/'))
    {
        trimmed = trimmed[..^1];
    }
    return trimmed;
}

static string NormalizeName(string value, string source)
{
    if (!Regex.IsMatch(value, "\\A[A-Za-z][A-Za-z0-9_-]*\\z", RegexOptions.CultureInvariant))
    {
        throw new InvalidOperationException(
            $"prerequisite-drift: {source} parameter name must start with an ASCII letter and contain only ASCII letters, digits, hyphens, or underscores.");
    }

    StringBuilder builder = new(value.Length);
    for (int i = 0; i < value.Length; i++)
    {
        char c = value[i];
        if (c is '-' or '_')
        {
            if (builder.Length > 0 && builder[^1] != '_')
            {
                builder.Append('_');
            }
        }
        else if (char.IsLetterOrDigit(c))
        {
            if (char.IsUpper(c) && i > 0 && builder.Length > 0 && builder[^1] != '_')
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }
    }

    return builder.ToString() switch
    {
        "x_hexalith_task_id" => "task_id",
        string normalized => normalized,
    };
}

static void ValidateOperationIdShape(string operationId)
{
    if (!OperationIdPattern.IsMatch(operationId))
    {
        throw new InvalidOperationException(
            $"prerequisite-drift: operationId '{operationId}' violates pattern ^[A-Z][A-Za-z0-9]*$.");
    }
}

static string Quote(string value)
{
    for (int i = 0; i < value.Length; i++)
    {
        char c = value[i];
        if (char.IsControl(c) && c != '\t')
        {
            throw new InvalidOperationException(
                $"prerequisite-drift: value contains control character (codepoint {(int)c:X4}); cannot emit safely.");
        }

        // U+2028 (LINE SEPARATOR) and U+2029 (PARAGRAPH SEPARATOR) are NOT classified as control
        // characters by char.IsControl but ARE line terminators in some JSON/YAML consumers. Reject
        // them up front so byte-stable output cannot smuggle line breaks into a single-line scalar.
        if (c == '\u2028' || c == '\u2029')
        {
            throw new InvalidOperationException(
                $"prerequisite-drift: value contains line/paragraph separator (codepoint {(int)c:X4}); cannot emit safely.");
        }

        if (char.IsHighSurrogate(c))
        {
            if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
            {
                throw new InvalidOperationException(
                    $"prerequisite-drift: value contains lone high surrogate (codepoint {(int)c:X4}); cannot emit safely.");
            }

            // Skip the well-formed low surrogate; the next loop iteration will land on the char
            // following the pair.
            i++;
            continue;
        }

        if (char.IsLowSurrogate(c))
        {
            throw new InvalidOperationException(
                $"prerequisite-drift: value contains lone low surrogate (codepoint {(int)c:X4}); cannot emit safely.");
        }
    }

    return "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}

static string SafeCommentText(string value) =>
    value
        .Replace('\r', ' ')
        .Replace('\n', ' ')
        .Replace('#', ' ');

static YamlMappingNode LoadYaml(string path) => ParseYaml(path, ReadRequiredBytes(path));

static byte[] ReadRequiredBytes(string path)
{
    if (!File.Exists(path))
    {
        throw new InvalidOperationException($"prerequisite-drift: required input file is missing: {path}");
    }

    return File.ReadAllBytes(path);
}

static string DecodeUtf8(byte[] bytes)
{
    ReadOnlySpan<byte> input = bytes;
    if (input.StartsWith(Encoding.UTF8.Preamble))
    {
        input = input[Encoding.UTF8.Preamble.Length..];
    }

    return Encoding.UTF8.GetString(input);
}

static YamlMappingNode ParseYaml(string path, byte[] bytes)
{
    string text = DecodeUtf8(bytes);

    YamlStream yaml = new();
    using (StringReader reader = new(text))
    {
        yaml.Load(reader);
    }

    if (yaml.Documents.Count == 0)
    {
        throw new InvalidOperationException($"prerequisite-drift: YAML input '{path}' contains no documents.");
    }

    if (yaml.Documents.Count > 1)
    {
        throw new InvalidOperationException(
            $"prerequisite-drift: YAML input '{path}' contains multiple documents; generator requires a single document per file.");
    }

    return yaml.Documents[0].RootNode.AsMapping("root");
}

static YamlMappingNode RequiredMapping(YamlMappingNode mapping, string key)
{
    if (!mapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? node))
    {
        throw new InvalidOperationException($"Missing mapping '{key}'.");
    }

    return node.AsMapping(key);
}

static string RequiredScalar(YamlMappingNode mapping, string key)
{
    if (!mapping.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? node))
    {
        throw new InvalidOperationException($"Missing scalar '{key}'.");
    }

    return node.AsScalar(key).Value ?? string.Empty;
}

static string Sha256(string value) =>
    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

static string Fingerprint(IEnumerable<string> values) => Sha256(string.Join("\n", values));

static string IdempotencyContractFingerprint(OperationModel operation)
    => Sha256(JsonSerializer.Serialize(new
    {
        operation.HasIdempotencyKey,
        operation.IdempotencyFields,
        operation.IdempotencyTier,
        Behavior = operation.IdempotencyBehavior.OrderBy(static cell => cell.Key, StringComparer.Ordinal),
        operation.ReadKeyRejection,
    }));

// Keep the normalized digest stable across UTF-8 BOM and newline differences.
static string NormalizedSha256(byte[] bytes) => Sha256(DecodeUtf8(bytes).NormalizeLineEndings());

#pragma warning disable SA1402 // multiple types in file (single-file tool)
internal sealed record GeneratorOptions(
    string RepositoryRoot,
    string ContractPath,
    string SchemaPath,
    string PreviousSpinePath,
    string OutputPath,
    bool InitializeBaseline,
    bool ForceBaselineOverwrite,
    bool AllowEmptyBaseline)
{
    public static GeneratorOptions Parse(string[] args)
    {
        Dictionary<string, string> parsed = new(StringComparer.Ordinal);
        HashSet<string> flags = new(StringComparer.Ordinal);

        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];
            if (token == "--")
            {
                if (i + 1 != args.Length)
                {
                    throw new ArgumentException("Positional arguments after '--' are not supported.");
                }

                break;
            }

            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unexpected positional argument '{token}' at position {i}; arguments must be --key value pairs or --flag.");
            }

            if (token is "--help" or "--initialize-baseline" or "--force-baseline-overwrite" or "--allow-empty-baseline")
            {
                if (!flags.Add(token))
                {
                    throw new ArgumentException($"Flag '{token}' supplied more than once.");
                }

                continue;
            }

            int equals = token.IndexOf('=');
            string name = equals < 0 ? token : token[..equals];
            if (name is not ("--repository-root" or "--contract" or "--schema" or "--previous-spine" or "--output"))
            {
                throw new ArgumentException($"Unknown argument '{name}'.");
            }

            string value;
            if (equals >= 0)
            {
                value = token[(equals + 1)..];
            }
            else
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException($"Missing value for argument '{token}'.");
                }

                value = args[++i];
                if (value.StartsWith("--", StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Missing value for argument '{token}'; got another flag '{value}'.");
                }
            }

            if (!parsed.TryAdd(name, value))
            {
                throw new ArgumentException($"Argument '{name}' supplied more than once.");
            }
        }

        if (flags.Contains("--help"))
        {
            Console.WriteLine("Usage: parity-oracle-generator [--repository-root <path>] [--contract <path>] [--schema <path>] [--previous-spine <path>] [--output <path>] [--initialize-baseline] [--force-baseline-overwrite] [--allow-empty-baseline] [--]");
            Console.WriteLine("Use --key=value for a path that starts with '--'.");
            Environment.Exit(0);
        }

        // Avoid eager LocateRepositoryRoot() evaluation when the caller supplied --repository-root.
        // Dictionary.GetValueOrDefault would evaluate the default expression even on hit.
        string repositoryRoot = Path.GetFullPath(parsed.TryGetValue("--repository-root", out string? rootArg) ? rootArg : LocateRepositoryRoot());
        if (flags.Contains("--initialize-baseline") && !parsed.ContainsKey("--contract"))
        {
            throw new ArgumentException("--initialize-baseline requires an explicit --contract path; no mutable baseline source is inferred.");
        }
        if (flags.Contains("--force-baseline-overwrite") && !flags.Contains("--initialize-baseline"))
        {
            throw new ArgumentException("--force-baseline-overwrite requires --initialize-baseline.");
        }
        return new GeneratorOptions(
            RepositoryRoot: repositoryRoot,
            ContractPath: Path.GetFullPath(parsed.GetValueOrDefault("--contract", Path.Combine(repositoryRoot, "src", "Hexalith.Folders.Contracts", "openapi", "hexalith.folders.v2.yaml"))),
            SchemaPath: Path.GetFullPath(parsed.GetValueOrDefault("--schema", Path.Combine(repositoryRoot, "tests", "fixtures", "parity-contract.schema.json"))),
            PreviousSpinePath: Path.GetFullPath(parsed.GetValueOrDefault("--previous-spine", Path.Combine(repositoryRoot, "tests", "fixtures", "previous-spine.yaml"))),
            OutputPath: Path.GetFullPath(parsed.GetValueOrDefault("--output", Path.Combine(repositoryRoot, "tests", "fixtures", "parity-contract.yaml"))),
            InitializeBaseline: flags.Contains("--initialize-baseline"),
            ForceBaselineOverwrite: flags.Contains("--force-baseline-overwrite"),
            AllowEmptyBaseline: flags.Contains("--allow-empty-baseline"));
    }

    private static string LocateRepositoryRoot()
    {
        string current = AppContext.BaseDirectory;
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (File.Exists(Path.Combine(current, "Hexalith.Folders.slnx")))
            {
                return current;
            }

            current = Directory.GetParent(current)?.FullName ?? string.Empty;
        }

        current = Directory.GetCurrentDirectory();
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (File.Exists(Path.Combine(current, "Hexalith.Folders.slnx")))
            {
                return current;
            }

            current = Directory.GetParent(current)?.FullName ?? string.Empty;
        }

        throw new InvalidOperationException(
            "prerequisite-drift: could not locate repository root (Hexalith.Folders.slnx not found). Pass --repository-root explicitly.");
    }
}

internal sealed record OperationModel(
    string Method,
    string Path,
    string OperationId,
    IReadOnlyList<string> Tags,
    IReadOnlyList<ParameterModel> Parameters,
    bool HasIdempotencyKey,
    bool DeclaresIdempotencyKey,
    IReadOnlyList<string> IdempotencyFields,
    string? IdempotencyTier,
    IReadOnlyDictionary<string, string> IdempotencyBehavior,
    string? ReadKeyRejection,
    string? ReadConsistencyClass,
    IReadOnlyList<string> StatusCodes,
    IReadOnlyList<string> ErrorCategories,
    IReadOnlyList<string> AuditMetadataKeys,
    string CorrelationHeader,
    AuthorizationMetadata? Authorization,
    bool HasParityDimensions)
{
    public string Identity => Method + " " + Path + " " + OperationId;

    public bool IsMutatingCommand => ReadConsistencyClass is null;

    public string OperationFamily
    {
        get
        {
            if (IsMutatingCommand)
            {
                return "mutating_command";
            }

            if (Tags.Contains("context-queries", StringComparer.Ordinal))
            {
                return "context_query";
            }

            if (Tags.Contains("audit", StringComparer.Ordinal))
            {
                return "audit";
            }

            if (Tags.Contains("ops-console", StringComparer.Ordinal))
            {
                return "operations_console_projection";
            }

            return "query_status";
        }
    }
}

internal sealed record ParameterModel(string Field, bool IsIdempotencyHeader, bool IsRequired);
internal sealed record AuthorizationMetadata(string Requirement, string TenantAuthority, string SafeDenial);
internal sealed record Diagnostic(string Level, string Category, string? OperationId, string? SourcePointer, string Message);
internal sealed record OutcomeMapping(int CliExitCode, string McpFailureKind, string PreSdkErrorClass);

internal static class TextExtensions
{
    public static string NormalizeLineEndings(this string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
}

internal static class YamlExtensions
{
    public static YamlMappingNode AsMapping(this YamlNode node, string name) =>
        node as YamlMappingNode ?? throw new InvalidOperationException($"{name} must be a mapping.");

    public static YamlSequenceNode AsSequence(this YamlNode node, string name) =>
        node as YamlSequenceNode ?? throw new InvalidOperationException($"{name} must be a sequence.");

    public static YamlScalarNode AsScalar(this YamlNode node, string name) =>
        node as YamlScalarNode ?? throw new InvalidOperationException($"{name} must be a scalar.");
}

internal static class GeneratorConstants
{
    public static readonly Regex OperationIdPattern = new("^[A-Z][A-Za-z0-9]*$", RegexOptions.Compiled);
    public static readonly Regex AuditKeyPattern = new("\\A[a-z][a-z0-9_]*\\z", RegexOptions.Compiled);

    // YAML 1.2 recognizes ONLY the literal scalars true/false (case-insensitive). The legacy YAML 1.1
    // aliases (yes/no/on/off/y/n/1/0) are explicitly excluded because previous-spine deprecation entries
    // are a fail-closed drift guard; a stray `approved: 1` (typically a misalignment with a numeric
    // workspace identifier) must NOT silently bless an operation removal. 'yes' is grandfathered for
    // backwards compatibility with already-committed baseline fixtures and the focused test that asserts
    // it; new authoring should use the YAML 1.2 'true' literal.
    public static readonly HashSet<string> YamlBooleanTrueLiterals = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "yes",
    };

    // Adapter Outcome Parity table from docs/contract/idempotency-and-parity-rules.md (Story 1.5).
    // Extended with bounded inference for canonical_error categories beyond the 15 representative
    // outcomes so generation does not fail closed on every operation. Updates require schema-bounded
    // enum changes and a focused-test addition.
    public static readonly IReadOnlyDictionary<string, OutcomeMapping> OutcomeMappings =
        new Dictionary<string, OutcomeMapping>(StringComparer.Ordinal)
        {
            ["success"] = new(0, "none", "none"),
            ["authentication_failure"] = new(65, "authentication_failure", "credential_missing"),
            ["client_configuration_error"] = new(64, "usage_error", "client_configuration_error"),
            ["credential_missing"] = new(65, "credential_missing", "credential_missing"),
            ["credential_reference_missing"] = new(65, "credential_missing", "credential_missing"),
            ["credential_reference_invalid"] = new(65, "credential_reference_invalid", "credential_missing"),
            ["tenant_access_denied"] = new(66, "tenant_access_denied", "none"),
            ["cross_tenant_access_denied"] = new(66, "cross_tenant_access_denied", "none"),
            ["folder_acl_denied"] = new(66, "folder_acl_denied", "none"),
            ["audit_access_denied"] = new(66, "audit_access_denied", "none"),
            ["validation_error"] = new(69, "validation_error", "none"),
            ["workspace_locked"] = new(67, "workspace_locked", "none"),
            ["lock_conflict"] = new(67, "lock_conflict", "none"),
            ["lock_expired"] = new(67, "lock_expired", "none"),
            ["lock_not_owned"] = new(67, "lock_not_owned", "none"),
            ["stale_workspace"] = new(67, "stale_workspace", "none"),
            ["authorization_revocation_detected"] = new(66, "authorization_revocation_detected", "none"),
            ["workspace_not_ready"] = new(72, "workspace_not_ready", "none"),
            ["workspace_preparation_failed"] = new(72, "workspace_preparation_failed", "none"),
            ["dirty_workspace"] = new(72, "dirty_workspace", "none"),
            ["commit_failed"] = new(70, "commit_failed", "none"),
            ["file_operation_failed"] = new(70, "file_operation_failed", "none"),
            ["path_validation_failed"] = new(69, "path_validation_failed", "none"),
            ["idempotency_conflict"] = new(68, "idempotency_conflict", "none"),
            ["idempotency_key_expired"] = new(76, "idempotency_key_expired", "none"),
            ["idempotency_admission_unavailable"] = new(73, "idempotency_admission_unavailable", "none"),
            ["input_limit_exceeded"] = new(69, "input_limit_exceeded", "none"),
            ["response_limit_exceeded"] = new(69, "response_limit_exceeded", "none"),
            ["query_timeout"] = new(1, "query_timeout", "none"),
            ["provider_readiness_failed"] = new(70, "provider_readiness_failed", "none"),
            ["provider_failure_known"] = new(70, "provider_failure_known", "none"),
            ["unknown_provider_outcome"] = new(71, "unknown_provider_outcome", "none"),
            ["provider_permission_insufficient"] = new(70, "provider_permission_insufficient", "none"),
            ["provider_unavailable"] = new(70, "provider_unavailable", "none"),
            ["provider_rate_limited"] = new(70, "provider_rate_limited", "none"),
            ["unsupported_provider_capability"] = new(70, "unsupported_provider_capability", "none"),
            ["repository_binding_unavailable"] = new(70, "repository_binding_unavailable", "none"),
            ["branch_ref_policy_invalid"] = new(69, "branch_ref_policy_invalid", "none"),
            ["repository_conflict"] = new(70, "repository_conflict", "none"),
            ["duplicate_binding"] = new(70, "duplicate_binding", "none"),
            ["reconciliation_required"] = new(72, "reconciliation_required", "none"),
            ["not_found"] = new(66, "not_found", "none"),
            ["state_transition_invalid"] = new(74, "state_transition_invalid", "none"),
            ["read_model_unavailable"] = new(73, "read_model_unavailable", "none"),
            ["projection_stale"] = new(73, "projection_stale", "none"),
            ["projection_unavailable"] = new(73, "projection_unavailable", "none"),
            ["concurrency_conflict"] = new(77, "concurrency_conflict", "none"),
            ["range_unsatisfiable"] = new(69, "range_unsatisfiable", "none"),
            ["file_policy_unavailable"] = new(72, "file_policy_unavailable", "none"),
            ["failed_operation"] = new(70, "failed_operation", "none"),
            ["redacted"] = new(75, "redacted", "none"),
            ["internal_error"] = new(1, "internal_error", "none"),
        };
}
#pragma warning restore SA1402

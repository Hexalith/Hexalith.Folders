using System;
using System.Collections.Generic;
using System.Linq;

using Xunit;

namespace Hexalith.Folders.Parity.Testing;

/// <summary>
/// xUnit <see cref="TheoryData{T}"/> providers derived from the parity oracle, shared (linked) by the CLI,
/// MCP, SDK, REST, and end-to-end conformance tests so every surface iterates the <b>same</b> oracle rows
/// from one loader. Each provider yields only serializable primitives; the adapter-specific assertion is
/// supplied by the consuming test. Story 5.4 introduced the behavioral providers (CLI/MCP). Story 5.5 adds
/// the transport providers (REST/SDK).
/// </summary>
internal static class ParityScenarios
{
    /// <summary>Gets the canonical operation count derived from the generated parity oracle.</summary>
    /// <exception cref="InvalidOperationException">The parity oracle carries zero operation rows.</exception>
    public static int ExpectedOperationCount
    {
        get
        {
            int count = ParityOracle.Rows.Count;
            if (count <= 0)
            {
                throw new InvalidOperationException("Parity oracle must declare at least one canonical operation.");
            }

            return count;
        }
    }

    /// <summary>Gets all canonical operation ids declared by the generated parity oracle in oracle order.</summary>
    public static IReadOnlyList<string> All
        => ParityOracle.Rows.Select(static row => row.OperationId).ToArray();

    /// <summary>The vocabulary of <c>auth_outcome_class</c> values permitted by the oracle schema.</summary>
    public static readonly IReadOnlySet<string> AuthOutcomeClassVocabulary = new HashSet<string>(StringComparer.Ordinal)
    {
        "tenant_authorized",
        "tenant_access_denied",
        "folder_acl_denied",
        "audit_access_denied",
        "credential_missing",
        "safe_not_found",
    };

    /// <summary>The vocabulary of <c>idempotency_key_rule</c> values permitted by the oracle schema.</summary>
    public static readonly IReadOnlySet<string> IdempotencyKeyRuleVocabulary = new HashSet<string>(StringComparer.Ordinal)
    {
        "required_for_mutating_command",
        "required_with_operation_id",
        "not_accepted_for_non_mutating_operation",
    };

    /// <summary>The vocabulary of transport-terminal state classes (one per operation family).</summary>
    public static readonly IReadOnlySet<string> TerminalStateVocabulary = new HashSet<string>(StringComparer.Ordinal)
    {
        "accepted",
        "projected",
        "context_returned",
        "audit_returned",
        "projection_returned",
    };

    /// <summary>The vocabulary of <c>operation_family</c> values permitted by the oracle schema.</summary>
    public static readonly IReadOnlySet<string> OperationFamilyVocabulary = new HashSet<string>(StringComparer.Ordinal)
    {
        "mutating_command",
        "query_status",
        "context_query",
        "audit",
        "operations_console_projection",
    };

    /// <summary>
    /// Maps each <c>operation_family</c> to its (single) <c>transport_parity.terminal_states</c> class. The
    /// oracle is consistent: every row in a family carries exactly one terminal state, and every family has
    /// a distinct class. See <see cref="FamilyTerminalStateConsistencyHolds"/>.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> FamilyToTerminalState = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["mutating_command"] = "accepted",
        ["query_status"] = "projected",
        ["context_query"] = "context_returned",
        ["audit"] = "audit_returned",
        ["operations_console_projection"] = "projection_returned",
    };

    /// <summary>
    /// Every <c>outcome_mapping</c> entry flattened across all rows as
    /// <c>(operation_id, canonical_error_category, cli_exit_code)</c> for the CLI exit-code conformance theory.
    /// </summary>
    /// <returns>The flattened CLI outcome tuples.</returns>
    public static TheoryData<string, string, int> CliOutcomeTuples()
    {
        TheoryData<string, string, int> data = [];
        foreach (ParityRow row in ParityOracle.Rows)
        {
            foreach (OutcomeMapping mapping in row.OutcomeMappings)
            {
                data.Add(row.OperationId, mapping.CanonicalErrorCategory, mapping.CliExitCode);
            }
        }

        return data;
    }

    /// <summary>
    /// Every <c>outcome_mapping</c> entry flattened across all rows as
    /// <c>(operation_id, canonical_error_category, mcp_failure_kind)</c> for the MCP failure-kind conformance theory.
    /// </summary>
    /// <returns>The flattened MCP outcome tuples.</returns>
    public static TheoryData<string, string, string> McpOutcomeTuples()
    {
        TheoryData<string, string, string> data = [];
        foreach (ParityRow row in ParityOracle.Rows)
        {
            foreach (OutcomeMapping mapping in row.OutcomeMappings)
            {
                data.Add(row.OperationId, mapping.CanonicalErrorCategory, mapping.McpFailureKind);
            }
        }

        return data;
    }

    /// <summary>The per-operation rows, keyed by operation id (look the row up via <see cref="Row"/>).</summary>
    /// <returns>The operation ids.</returns>
    public static TheoryData<string> OperationIds()
    {
        TheoryData<string> data = [];
        foreach (ParityRow row in ParityOracle.Rows)
        {
            data.Add(row.OperationId);
        }

        return data;
    }

    /// <summary>
    /// One row per <c>sdk</c>-expected oracle operation as <c>(operation_id, operation_family)</c> — the SDK
    /// surface coverage iterates this set (Story 5.5).
    /// </summary>
    /// <returns>The (id, family) tuples for SDK-expected rows.</returns>
    public static TheoryData<string, string> SdkOperations()
    {
        TheoryData<string, string> data = [];
        foreach (ParityRow row in ParityOracle.Rows)
        {
            if (row.AdapterExpectations.Contains("sdk", StringComparer.Ordinal))
            {
                data.Add(row.OperationId, row.OperationFamily);
            }
        }

        return data;
    }

    /// <summary>
    /// One row per <c>rest</c>-expected oracle operation as <c>(operation_id, operation_family)</c> — the REST
    /// surface coverage iterates this set (Story 5.5).
    /// </summary>
    /// <returns>The (id, family) tuples for REST-expected rows.</returns>
    public static TheoryData<string, string> RestOperations()
    {
        TheoryData<string, string> data = [];
        foreach (ParityRow row in ParityOracle.Rows)
        {
            if (row.AdapterExpectations.Contains("rest", StringComparer.Ordinal))
            {
                data.Add(row.OperationId, row.OperationFamily);
            }
        }

        return data;
    }

    /// <summary>
    /// Deduplicated <c>(operation_family, idempotency_key_rule)</c> partition tuples — the consistency theory
    /// asserts the partition holds (mutating ⟺ required_*; non-mutating ⟺ not_accepted_*).
    /// </summary>
    /// <returns>The deduplicated (family, rule) pairs observed in the oracle.</returns>
    public static TheoryData<string, string> FamilyIdempotencyPartitions()
    {
        TheoryData<string, string> data = [];
        foreach (var pair in ParityOracle.Rows
            .Select(row => (row.OperationFamily, row.Transport.IdempotencyKeyRule))
            .Distinct())
        {
            data.Add(pair.OperationFamily, pair.IdempotencyKeyRule);
        }

        return data;
    }

    /// <summary>
    /// Deduplicated <c>(operation_family, terminal_state_class)</c> tuples — the family→terminal-state
    /// consistency theory asserts every family carries exactly one transport-terminal class.
    /// </summary>
    /// <returns>The deduplicated (family, terminal-state) pairs observed in the oracle.</returns>
    public static TheoryData<string, string> FamilyTerminalStatePartitions()
    {
        TheoryData<string, string> data = [];
        foreach (var pair in ParityOracle.Rows
            .SelectMany(row => row.Transport.TerminalStates.Select(state => (row.OperationFamily, TerminalState: state)))
            .Distinct())
        {
            data.Add(pair.OperationFamily, pair.TerminalState);
        }

        return data;
    }

    /// <summary>Looks up the oracle row for an operation id.</summary>
    /// <param name="operationId">The PascalCase operation id.</param>
    /// <returns>The matching row.</returns>
    /// <exception cref="InvalidOperationException">No row matches the operation id.</exception>
    public static ParityRow Row(string operationId)
        => ParityOracle.Rows.SingleOrDefault(row => string.Equals(row.OperationId, operationId, StringComparison.Ordinal))
           ?? throw new InvalidOperationException($"Oracle has no row for operation '{operationId}'.");

    /// <summary>
    /// Returns <c>true</c> when every <c>operation_family</c> in the oracle carries exactly one
    /// <c>terminal_states</c> class across all of its rows — i.e. no family branches into two transport
    /// terminal classes (the family-level invariant called out in AC #1/#8).
    /// </summary>
    /// <returns><c>true</c> when the family→terminal-state mapping is single-valued.</returns>
    public static bool FamilyTerminalStateConsistencyHolds()
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        foreach (ParityRow row in ParityOracle.Rows)
        {
            foreach (string state in row.Transport.TerminalStates)
            {
                if (map.TryGetValue(row.OperationFamily, out string? existing) && !string.Equals(existing, state, StringComparison.Ordinal))
                {
                    return false;
                }

                map[row.OperationFamily] = state;
            }
        }

        return true;
    }

    /// <summary>
    /// Evaluates exact 1-to-1 bijection between a sequence of oracle operation ids and a surface's
    /// implemented operation ids, accounting for any explicitly enumerated <paramref name="knownGap"/>.
    /// Returns diagnostic violations when the oracle is empty, either side carries blank or duplicate
    /// operation ids, an implemented operation is orphaned, a required oracle operation is missing,
    /// or a <paramref name="knownGap"/> entry is stale or unknown.
    /// </summary>
    /// <param name="oracleOperationIds">The authoritative oracle operation ids for the surface.</param>
    /// <param name="surfaceOperationIds">The operation ids implemented by the surface under test.</param>
    /// <param name="knownGap">The explicitly documented unimplemented oracle operation ids for the surface.</param>
    /// <param name="surfaceName">A descriptive surface label for diagnostic messages.</param>
    /// <returns>Zero violations when exact bijection holds; otherwise the list of bijection violations.</returns>
    public static string[] EvaluateOperationBijection(
        IEnumerable<string> oracleOperationIds,
        IEnumerable<string> surfaceOperationIds,
        IReadOnlySet<string> knownGap,
        string surfaceName)
    {
        ArgumentNullException.ThrowIfNull(oracleOperationIds);
        ArgumentNullException.ThrowIfNull(surfaceOperationIds);
        ArgumentNullException.ThrowIfNull(knownGap);
        ArgumentException.ThrowIfNullOrWhiteSpace(surfaceName);

        List<string> violations = [];
        string[] oracleList = oracleOperationIds.ToArray();
        string[] surfaceList = surfaceOperationIds.ToArray();

        if (oracleList.Length == 0)
        {
            violations.Add($"{surfaceName}: oracle operation denominator must be non-empty.");
            return violations.ToArray();
        }

        if (oracleList.Any(string.IsNullOrWhiteSpace))
        {
            violations.Add($"{surfaceName}: oracle contains a null or whitespace operation id.");
        }

        if (surfaceList.Any(string.IsNullOrWhiteSpace))
        {
            violations.Add($"{surfaceName}: surface contains a null or whitespace operation id.");
        }

        string[] oracleDuplicates = oracleList
            .GroupBy(static id => id, StringComparer.Ordinal)
            .Where(static group => group.Count() > 1)
            .Select(static group => group.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (oracleDuplicates.Length > 0)
        {
            violations.Add($"{surfaceName}: duplicate oracle operation ids: {string.Join(", ", oracleDuplicates)}");
        }

        string[] surfaceDuplicates = surfaceList
            .GroupBy(static id => id, StringComparer.Ordinal)
            .Where(static group => group.Count() > 1)
            .Select(static group => group.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (surfaceDuplicates.Length > 0)
        {
            violations.Add($"{surfaceName}: duplicate implemented operation ids: {string.Join(", ", surfaceDuplicates)}");
        }

        HashSet<string> oracleSet = new(oracleList, StringComparer.Ordinal);
        HashSet<string> surfaceSet = new(surfaceList, StringComparer.Ordinal);

        string[] orphans = surfaceSet
            .Except(oracleSet, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (orphans.Length > 0)
        {
            violations.Add($"{surfaceName}: orphaned operation ids with no matching oracle row: {string.Join(", ", orphans)}");
        }

        HashSet<string> missingSet = oracleSet
            .Except(surfaceSet, StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

        string[] surpriseMissing = missingSet
            .Except(knownGap, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (surpriseMissing.Length > 0)
        {
            violations.Add($"{surfaceName}: oracle operation ids missing from surface (wire or document in gap set): {string.Join(", ", surpriseMissing)}");
        }

        string[] surpriseImplemented = knownGap
            .Except(missingSet, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (surpriseImplemented.Length > 0)
        {
            violations.Add($"{surfaceName}: gap entries no longer missing or absent from oracle: {string.Join(", ", surpriseImplemented)}");
        }

        int expectedSurfaceCount = oracleSet.Count - knownGap.Count;
        if (surfaceSet.Count != expectedSurfaceCount)
        {
            violations.Add($"{surfaceName}: distinct implemented count {surfaceSet.Count} does not equal oracle denominator minus gap ({expectedSurfaceCount}).");
        }

        return violations.ToArray();
    }
}

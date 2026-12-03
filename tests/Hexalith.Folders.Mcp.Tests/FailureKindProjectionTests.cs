using System;
using System.Reflection;
using System.Runtime.Serialization;

using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Mcp.Errors;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.Mcp.Tests;

/// <summary>
/// Verifies the canonical <see cref="CanonicalErrorCategory"/> → MCP failure-kind projection: kind equals the
/// canonical category name verbatim, except for the REST-only <c>endpoint_destination_prohibited</c>
/// category, which falls through to <c>internal_error</c>. The canonical name is derived
/// independently from the SDK enum's <see cref="EnumMemberAttribute"/>, so this is a real cross-check of the
/// explicit switch, not a tautology.
/// </summary>
/// <remarks>
/// Retained as defense-in-depth (Story 5.4 AC #8): this enum-derived restatement cross-checks
/// <see cref="FailureKindProjection"/> from a source <b>other</b> than the oracle, so an erroneous oracle edit
/// is caught here while an erroneous projection edit is caught by the oracle-driven
/// <see cref="ParityOracleConformanceTests"/>. Keep both.
/// </remarks>
public sealed class FailureKindProjectionTests
{
    public static TheoryData<CanonicalErrorCategory> AllCategories()
    {
        TheoryData<CanonicalErrorCategory> data = [];
        foreach (CanonicalErrorCategory category in Enum.GetValues<CanonicalErrorCategory>())
        {
            data.Add(category);
        }

        return data;
    }

    public static TheoryData<ProblemDetailsClientAction> AllClientActions()
    {
        TheoryData<ProblemDetailsClientAction> data = [];
        foreach (ProblemDetailsClientAction action in Enum.GetValues<ProblemDetailsClientAction>())
        {
            data.Add(action);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllCategories))]
    public void ProjectsEveryCategoryToItsCanonicalNameExceptRestOnlyReadiness(CanonicalErrorCategory category)
    {
        string kind = FailureKindProjection.Project(category);

        string expected = category == CanonicalErrorCategory.Endpoint_destination_prohibited
            ? "internal_error"
            : EnumMemberValue(category);
        kind.ShouldBe(expected);
    }

    [Fact]
    public void ProjectsSuccessToSuccessAndInternalErrorToInternalError()
    {
        FailureKindProjection.Project(CanonicalErrorCategory.Success).ShouldBe("success");
        FailureKindProjection.Project(CanonicalErrorCategory.Internal_error).ShouldBe("internal_error");
    }

    [Fact]
    public void LockConflictProjectsToClosedMcpFailureKind()
        => FailureKindProjection.Project(CanonicalErrorCategory.Lock_conflict).ShouldBe("lock_conflict");

    [Theory]
    [MemberData(nameof(AllClientActions))]
    public void ProjectsEveryClientActionToItsCanonicalToken(ProblemDetailsClientAction action)
        => FailureKindProjection.ClientAction(action).ShouldBe(EnumMemberValue(action));

    private static string EnumMemberValue<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        FieldInfo field = typeof(TEnum).GetField(value.ToString())!;
        return field.GetCustomAttribute<EnumMemberAttribute>()!.Value!;
    }
}

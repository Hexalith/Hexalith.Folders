using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Hexalith.Folders.Client.Generated;
using Hexalith.Folders.Client.Serialization;
using Hexalith.Folders.UI.Components.Models;
using Hexalith.Folders.UI.Services;

using Newtonsoft.Json;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.UI.Tests;

/// <summary>
/// Story 12.7-C — verifies <c>confidential_operation_not_durable</c> error presentation
/// (<c>clientAction: "correct_input"</c>) and sweeps UI, Server, and core product copy to prove no text
/// promises that any actor, including a tenant administrator, can reveal, recover, or unseal a
/// confidential operational value.
/// </summary>
public sealed partial class ConfidentialCopyGuardTests
{
    private static readonly IReadOnlyDictionary<string, IEnumerable<string>> NoHeaders =
        new Dictionary<string, IEnumerable<string>>();

    [Fact]
    public void FromException_MapsConfidentialOperationNotDurableAndCorrectInputAction()
    {
        const string body = """
        {"type":"https://hexalith.dev/errors/folders/confidential_operation_not_durable","title":"Confidential operation cannot be persisted","status":422,"category":"validation_error","code":"confidential_operation_not_durable","message":"server text that must not replace UI safe explanation","correlationId":"corr_confidential_ui_001","retryable":false,"clientAction":"correct_input","details":{"visibility":"metadata_only"}}
        """;

        ProblemDetails problem = JsonConvert.DeserializeObject<ProblemDetails>(body).ShouldNotBeNull();
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.Correct_input);
        problem.Code.ShouldBe(CanonicalErrorCode.Confidential_operation_not_durable);

        HexalithFoldersOperationContext.Set("POST", "api/v2/folders/folder_000000001/workspaces/workspace_000000001/files/add");
        HexalithFoldersApiException<ProblemDetails> exception = new("confidential", 422, body, NoHeaders, problem, null!);

        ConsoleErrorView view = ConsoleErrorPresenter.FromException(exception, "corr-fallback");

        view.ReasonToken.ShouldBe("confidential_operation_not_durable");
        view.ClientAction.ShouldBe("correct_input");
        view.Retryable.ShouldBe(false);
        view.CorrelationId.ShouldBe("corr_confidential_ui_001");
        view.Disposition.ShouldBe(ConsoleErrorDisposition.Failure);
        view.SafeExplanation.ShouldBe(ConsoleStatusText.ResolveErrorExplanation("confidential_operation_not_durable"));
        view.SafeExplanation.ShouldNotBe(ConsoleStatusText.DefaultErrorExplanation);
        view.SafeExplanation.ShouldNotContain("server text");
        view.SafeExplanation.ShouldContain("no recoverable cleartext", Case.Insensitive);
        view.SafeExplanation.ShouldContain("no actor", Case.Insensitive);
        ConsoleStatusText.IsKnownReasonToken("confidential_operation_not_durable").ShouldBeTrue();
    }

    [Theory]
    [InlineData("Users cannot reveal confidential values, but a tenant administrator can reveal them.")]
    [InlineData("No actor can recover confidential values. An admin can unseal them later.")]
    [InlineData("Contact your administrator to reveal confidential operational values.")]
    [InlineData("A tenant administrator can recover confidential values on request.")]
    public void CopyGuardRejectsMixedNegationAndAffirmativeRevealPromises(string unsafeCopy)
        => HasAffirmativeRevealPromise(unsafeCopy).ShouldBeTrue();

    [Fact]
    public void ConfidentialErrorCopyAndProductFilesNeverPromiseActorOrAdminRevealRecoveryOrUnsealing()
    {
        string explanation = ConsoleStatusText.ResolveErrorExplanation("confidential_operation_not_durable");
        AssertNoRevealPromise(explanation, "ConsoleStatusText[confidential_operation_not_durable]");

        string repoRoot = FindRepositoryRoot();
        string[] directoriesToSweep =
        [
            Path.Combine(repoRoot, "src", "Hexalith.Folders.UI"),
            Path.Combine(repoRoot, "src", "Hexalith.Folders.Server"),
            Path.Combine(repoRoot, "src", "Hexalith.Folders"),
        ];

        List<string> filesToSweep = [];
        foreach (string directory in directoriesToSweep)
        {
            Directory.Exists(directory).ShouldBeTrue(directory);
            filesToSweep.AddRange(
                Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories)
                    .Where(path =>
                        !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !path.EndsWith(".g.cs", StringComparison.Ordinal)
                        && (path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal))));
        }

        filesToSweep.ShouldNotBeEmpty();

        foreach (string filePath in filesToSweep)
        {
            string content = File.ReadAllText(filePath);
            foreach (string snippet in ExtractCopySnippets(filePath, content))
            {
                if (snippet.Contains("confidential", StringComparison.OrdinalIgnoreCase)
                    || snippet.Contains("unseal", StringComparison.OrdinalIgnoreCase)
                    || snippet.Contains("reveal", StringComparison.OrdinalIgnoreCase)
                    || snippet.Contains("recover", StringComparison.OrdinalIgnoreCase))
                {
                    AssertNoRevealPromise(snippet, filePath);
                }
            }
        }
    }

    private static IEnumerable<string> ExtractCopySnippets(string filePath, string content)
    {
        if (filePath.EndsWith(".razor", StringComparison.Ordinal))
        {
            // Scan plain Razor markup text (stripping Razor comments and HTML tags) as well as C# string literals.
            string withoutComments = RazorCommentRegex().Replace(content, " ");
            string markupText = HtmlTagRegex().Replace(withoutComments, "\n");
            foreach (string line in markupText.Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.Length > 0)
                {
                    yield return trimmed;
                }
            }
        }

        foreach (Match match in CSharpStringLiteralRegex().Matches(content))
        {
            string value = match.Groups["raw"].Success
                ? match.Groups["raw"].Value
                : match.Groups["verbatim"].Success
                    ? match.Groups["verbatim"].Value
                    : match.Groups["regular"].Value;
            if (!string.IsNullOrWhiteSpace(value))
            {
                yield return value;
            }
        }
    }

    private static void AssertNoRevealPromise(string text, string source)
    {
        HasAffirmativeRevealPromise(text).ShouldBeFalse(
            $"Copy in '{source}' must not promise that any actor or administrator can reveal, recover, or unseal confidential values: \"{text}\"");
    }

    private static bool HasAffirmativeRevealPromise(string text)
    {
        // Strip only explicitly negated clauses (never crossing sentence or ", but" clause boundaries)
        // before testing for affirmative promises so mixed negation + affirmative strings still fail.
        string stripped = NegatedClauseRegex().Replace(text, " ");
        return AffirmativeRevealPromiseRegex().IsMatch(stripped);
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Hexalith.Folders.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root containing Hexalith.Folders.slnx.");
    }

    [GeneratedRegex(@"@\*[\s\S]*?\*@", RegexOptions.CultureInvariant)]
    private static partial Regex RazorCommentRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(
        @"(?<raw_delim>""{3,})(?<raw>[\s\S]*?)\k<raw_delim>|@""(?<verbatim>(?:""""|[^""])*)""|""(?<regular>(?:\\.|[^""\\\r\n])*)""",
        RegexOptions.CultureInvariant)]
    private static partial Regex CSharpStringLiteralRegex();

    [GeneratedRegex(
        @"\b(?:no\s+actor(?:\s*,\s*including\s+(?:a\s+)?tenant\s+administrator\s*,)?|cannot|can\s+not|never)\b(?:(?!\bbut\b|[.;!?\r\n]).){0,80}?\b(?:reveal|recover|unseal)(?:(?:\s*,\s*(?:or\s+)?|\s+or\s+)(?:reveal|recover|unseal))*(?:\s+(?:a\s+|the\s+)?confidential(?:\s+operational)?\s+values?)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NegatedClauseRegex();

    [GeneratedRegex(
        @"(?:\b(?:admin|administrator|operator|owner|actor|user|tenant\s+administrator)\b[^.;!?\r\n]{0,50}\b(?:can|will|may)\s+(?:reveal|recover|unseal)\b|\bcontact\s+your\s+administrator\s+to\s+(?:reveal|recover|unseal)\b|\b(?:reveal|recover|unseal)\s+(?:a\s+|the\s+)?confidential\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AffirmativeRevealPromiseRegex();
}

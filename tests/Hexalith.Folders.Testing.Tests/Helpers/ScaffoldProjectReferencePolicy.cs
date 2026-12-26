using System.Xml.Linq;
using Shouldly;

namespace Hexalith.Folders.Testing.Tests;

/// <summary>Checks direct MSBuild project-reference declarations against an independently maintained policy.</summary>
internal static class ScaffoldProjectReferencePolicy
{
    /// <summary>Discovers repository-owned projects independently and checks their reference declarations.</summary>
    internal static void VerifyRepository(string root)
    {
        XDocument policy = XDocument.Load(Path.Combine(root, "tests", "fixtures", "scaffold-project-references.xml"));
        Dictionary<string, XDocument> projects = DiscoverRepositoryProjectPaths(root)
            .ToDictionary(
                relativePath => relativePath,
                relativePath => XDocument.Load(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar))),
                StringComparer.Ordinal);

        Verify(policy, projects);
    }

    /// <summary>Reads the authoritative ordered unique project inventory declared in <c>tests/fixtures/scaffold-project-references.xml</c>.</summary>
    internal static string[] ReadPolicyProjectPaths(string root)
    {
        XDocument policy = XDocument.Load(Path.Combine(root, "tests", "fixtures", "scaffold-project-references.xml"));
        XElement policyRoot = policy.Root.ShouldNotBeNull();
        policyRoot.Name.ShouldBe((XName)"projectReferences");

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (XElement entry in policyRoot.Elements())
        {
            entry.Name.ShouldBe((XName)"project");
            string path = RequiredAttribute(entry, "path").Replace('\\', '/');
            seen.Add(path).ShouldBeTrue($"Duplicate project in scaffold reference policy: {path}");
        }

        seen.ShouldNotBeEmpty("Scaffold reference policy must declare at least one project.");
        return seen.Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Discovers all repository-owned <c>.csproj</c> files under <c>samples/</c>, <c>src/</c>, and <c>tests/</c>, excluding <c>bin/</c> and <c>obj/</c>.</summary>
    internal static string[] DiscoverRepositoryProjectPaths(string root) =>
        new[] { "samples", "src", "tests" }
            .Select(area => Path.Combine(root, area))
            .Where(Directory.Exists)
            .SelectMany(DiscoverProjectPaths)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static IEnumerable<string> DiscoverProjectPaths(string directory)
    {
        EnumerationOptions options = new() { AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string project in Directory.EnumerateFiles(directory, "*.csproj", options))
        {
            yield return project;
        }

        foreach (string child in Directory.EnumerateDirectories(directory, "*", options))
        {
            string name = Path.GetFileName(child);
            if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) || name.Equals("obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (string project in DiscoverProjectPaths(child))
            {
                yield return project;
            }
        }
    }

    /// <summary>Checks the full project inventory and each declared edge, including both MSBuild condition sites.</summary>
    internal static void Verify(XDocument policy, IReadOnlyDictionary<string, XDocument> projects)
    {
        XElement policyRoot = policy.Root.ShouldNotBeNull();
        policyRoot.Name.ShouldBe((XName)"projectReferences");
        Dictionary<string, XElement> expected = new(StringComparer.Ordinal);
        foreach (XElement entry in policyRoot.Elements())
        {
            entry.Name.ShouldBe((XName)"project");
            string path = RequiredAttribute(entry, "path");
            expected.TryAdd(path, entry).ShouldBeTrue($"Duplicate project in scaffold reference policy: {path}");
        }

        projects.Keys.Order(StringComparer.Ordinal).ToArray().ShouldBe(
            expected.Keys.Order(StringComparer.Ordinal).ToArray(),
            "The Folders project inventory differs from the scaffold reference policy.");

        foreach ((string path, XElement entry) in expected)
        {
            IEnumerable<(string Include, string? GroupCondition, string? Condition)> expectedEdges = entry.Elements().Select(reference =>
            {
                reference.Name.ShouldBe((XName)"reference");
                reference.Attributes().ShouldAllBe(attribute => attribute.Name == "include"
                    || attribute.Name == "groupCondition"
                    || attribute.Name == "condition");
                return (RequiredAttribute(reference, "include"), (string?)reference.Attribute("groupCondition"), (string?)reference.Attribute("condition"));
            });
            XElement project = projects[path].Root.ShouldNotBeNull();
            IEnumerable<(string Include, string? GroupCondition, string? Condition)> actualEdges = project.Descendants()
                .Where(reference => reference.Name.LocalName.Equals("ProjectReference", StringComparison.OrdinalIgnoreCase))
                .Select(reference =>
                {
                    XElement group = reference.Parent.ShouldNotBeNull();
                    (group.Name.LocalName.Equals("ItemGroup", StringComparison.OrdinalIgnoreCase) && group.Parent == project).ShouldBeTrue(
                        $"{path} declares a ProjectReference outside a top-level ItemGroup.");
                    reference.Attribute("Exclude").ShouldBeNull($"{path} declares a ProjectReference with an unsupported Exclude.");
                    string include = RequiredAttribute(reference, "Include").Replace('\\', '/');
                    return (include, (string?)group.Attribute("Condition"), (string?)reference.Attribute("Condition"));
                });

            var orderedExpected = OrderedUniqueEdges(expectedEdges, $"scaffold reference policy for {path}");
            var orderedActual = OrderedUniqueEdges(actualEdges, path);
            orderedActual.ShouldBe(orderedExpected, $"{path} references drifted from scaffold policy.");
        }
    }

    private static (string Include, string? GroupCondition, string? Condition)[] OrderedUniqueEdges(
        IEnumerable<(string Include, string? GroupCondition, string? Condition)> edges,
        string source)
    {
        var sorted = edges.OrderBy(edge => edge.Include, StringComparer.Ordinal)
            .ThenBy(edge => edge.GroupCondition, StringComparer.Ordinal)
            .ThenBy(edge => edge.Condition, StringComparer.Ordinal)
            .ToArray();
        sorted.Distinct().Count().ShouldBe(sorted.Length, $"Duplicate project reference in {source}.");
        return sorted;
    }

    private static string RequiredAttribute(XElement element, string name)
    {
        string? value = (string?)element.Attribute(name);
        value.ShouldNotBeNullOrWhiteSpace($"<{element.Name.LocalName}> must declare a non-empty {name}.");
        return value!;
    }
}

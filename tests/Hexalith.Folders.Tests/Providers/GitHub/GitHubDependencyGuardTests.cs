using System.Text.RegularExpressions;
using System.Xml.Linq;
using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Tests.Providers.GitHub;

public sealed class GitHubDependencyGuardTests
{
    [Fact]
    public void OctokitReferencesStayInsideGitHubProviderBoundary()
    {
        string root = FindRepositoryRoot();
        string[] inspectedRoots =
        [
            Path.Combine(root, "src"),
            Path.Combine(root, "tests"),
        ];

        string[] references = inspectedRoots
            .SelectMany(path => Directory.EnumerateFiles(path, "*.*", SearchOption.AllDirectories))
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".csproj", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("Octokit", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Allow-list rationale (architecture A-6): Octokit is confined to the GitHub provider adapter. The only
        // legitimate concrete-adapter reference outside src/.../Providers/GitHub/ is the composition-root DI
        // registration in FoldersServiceCollectionExtensions.cs (the GitHub adapter is wired there) — this entry is a
        // deliberate, architecture-sanctioned exception, NOT a weakened guard. Do not broaden it to relax the boundary.
        references.ShouldAllBe(path =>
            path.StartsWith("src/Hexalith.Folders/Providers/GitHub/", StringComparison.Ordinal)
            || string.Equals(path, "src/Hexalith.Folders/Hexalith.Folders.csproj", StringComparison.Ordinal)
            || string.Equals(path, "src/Hexalith.Folders/FoldersServiceCollectionExtensions.cs", StringComparison.Ordinal)
            || string.Equals(path, "tests/Hexalith.Folders.Contracts.Tests/Deployment/ProviderErrorDocsConformanceTests.cs", StringComparison.Ordinal)
            || path.StartsWith("tests/Hexalith.Folders.Tests/Providers/GitHub/", StringComparison.Ordinal)
            || path.StartsWith("tests/Hexalith.Folders.Tests/Providers/Abstractions/", StringComparison.Ordinal));
    }

    [Fact]
    public void SharedBuildPackageManagementPinsOctokitVersion()
    {
        string root = FindRepositoryRoot();
        string octokitVersion = ResolveCentralPackageVersion(root, "Octokit");
        string catalogPath = Path.Combine(root, "docs", "contract", "provider-compatibility-catalog.md");
        File.Exists(catalogPath).ShouldBeTrue("Story 3.10 requires explicit, reviewable GitHub compatibility assumptions.");

        ValidateCatalogOctokitVersionPins(File.ReadAllText(catalogPath), octokitVersion);
    }

    [Fact]
    public void CentralOctokitPinAndCatalogGuardRejectMissingInvalidAndDriftedVersions()
    {
        const string rootPropsWithBuildsImport = """
            <Project>
              <PropertyGroup>
                <Hexalith1BuildPackageProps>$(MSBuildThisFileDirectory)references/Hexalith.Builds/Props/Directory.Packages.props</Hexalith1BuildPackageProps>
              </PropertyGroup>
              <Import Project="$(Hexalith1BuildPackageProps)" />
            </Project>
            """;

        // 1. Missing Octokit package version in central package management fails closed.
        const string missingOctokitBuildsProps = """
            <Project>
              <ItemGroup>
                <PackageVersion Include="Other.Package" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """;
        Should.Throw<ShouldAssertException>(() =>
            ResolveCentralPackageVersionFromXml(rootPropsWithBuildsImport, missingOctokitBuildsProps, "Octokit"))
            .Message.ShouldContain("Octokit");

        // 2. Empty, non-semver, or unresolved MSBuild property values fail closed.
        foreach (string badVersion in new[] { "", "   ", "not-a-semver", "14.0", "$(UndefinedOctokitVersion)" })
        {
            string invalidBuildsProps = $"""
                <Project>
                  <ItemGroup>
                    <PackageVersion Include="Octokit" Version="{badVersion}" />
                  </ItemGroup>
                </Project>
                """;
            Should.Throw<ShouldAssertException>(() =>
                ResolveCentralPackageVersionFromXml(rootPropsWithBuildsImport, invalidBuildsProps, "Octokit"));
        }

        // 3. Valid semver resolved directly or through an MSBuild property succeeds and matches catalog.
        const string propertyBackedBuildsProps = """
            <Project>
              <PropertyGroup>
                <OctokitVersion>15.2.0</OctokitVersion>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Octokit" Version="$(OctokitVersion)" />
              </ItemGroup>
            </Project>
            """;
        string resolved = ResolveCentralPackageVersionFromXml(rootPropsWithBuildsImport, propertyBackedBuildsProps, "Octokit");
        resolved.ShouldBe("15.2.0");
        Should.NotThrow(() => ValidateCatalogOctokitVersionPins(
            "| SDK and native pin | Octokit `15.2.0` |\n- SDK: Octokit `15.2.0`, centrally pinned.",
            resolved));

        // 4. Drifted catalog version (either completely drifted or partially stale) fails closed.
        Should.Throw<ShouldAssertException>(() => ValidateCatalogOctokitVersionPins(
            "| SDK and native pin | Octokit `13.0.0` |",
            resolved))
            .Message.ShouldContain("13.0.0");

        Should.Throw<ShouldAssertException>(() => ValidateCatalogOctokitVersionPins(
            "| SDK and native pin | Octokit `15.2.0` |\n- Cancellation limitation: Octokit `14.0.0` exposes...",
            resolved))
            .Message.ShouldContain("14.0.0");

        // 5. Catalog omitting any Octokit version pin fails closed rather than passing vacuously.
        Should.Throw<ShouldAssertException>(() => ValidateCatalogOctokitVersionPins(
            "# Provider Compatibility Catalog\nNo SDK pin listed.",
            resolved));

        // 6. Unconditional child <Version> and valid Include -> Update sequence succeed.
        const string childVersionBuildsProps = """
            <Project>
              <ItemGroup>
                <PackageVersion Include="Octokit">
                  <Version>14.0.0</Version>
                </PackageVersion>
                <PackageVersion Update="Octokit" Version="15.3.0" />
              </ItemGroup>
            </Project>
            """;
        ResolveCentralPackageVersionFromXml(rootPropsWithBuildsImport, childVersionBuildsProps, "Octokit")
            .ShouldBe("15.3.0");

        // 7. Conditional child <Version>, PackageVersion Remove, orphan Update, and dual/multiple Version declarations fail closed.
        foreach (string unsafeBuildsProps in new[]
                 {
                     """
                     <Project>
                       <ItemGroup>
                         <PackageVersion Include="Octokit">
                           <Version Condition="'$(CI)' == 'true'">14.0.0</Version>
                         </PackageVersion>
                       </ItemGroup>
                     </Project>
                     """,
                     """
                     <Project>
                       <ItemGroup>
                         <PackageVersion Include="Octokit" Version="14.0.0" />
                         <PackageVersion Remove="Octokit" />
                       </ItemGroup>
                     </Project>
                     """,
                     """
                     <Project>
                       <ItemGroup>
                         <PackageVersion Update="Octokit" Version="14.0.0" />
                       </ItemGroup>
                     </Project>
                     """,
                     """
                     <Project>
                       <ItemGroup>
                         <PackageVersion Include="Octokit" Version="14.0.0">
                           <Version>14.0.0</Version>
                         </PackageVersion>
                       </ItemGroup>
                     </Project>
                     """,
                     """
                     <Project>
                       <ItemGroup>
                         <PackageVersion Include="Octokit">
                           <Version>14.0.0</Version>
                           <Version>15.0.0</Version>
                         </PackageVersion>
                       </ItemGroup>
                     </Project>
                     """,
                 })
        {
            Should.Throw<ShouldAssertException>(() =>
                ResolveCentralPackageVersionFromXml(rootPropsWithBuildsImport, unsafeBuildsProps, "Octokit"));
        }
    }

    [Fact]
    public void CompatibilityCatalogPinsGitHubProviderAssumptionsWithApprovedOq4()
    {
        string root = FindRepositoryRoot();
        string catalogPath = Path.Combine(root, "docs", "contract", "provider-compatibility-catalog.md");

        File.Exists(catalogPath).ShouldBeTrue("Story 3.10 requires explicit, reviewable GitHub compatibility assumptions.");
        string catalog = File.ReadAllText(catalogPath);
        string octokitVersion = ResolveCentralPackageVersion(root, "Octokit");

        ValidateCatalogOctokitVersionPins(catalog, octokitVersion);

        string[] requiredEvidence =
        [
            $"Octokit `{octokitVersion}`",
            "`X-GitHub-Api-Version: 2022-11-28`",
            "AppInstallationReference",
            "UserDelegatedReference",
            "`auto_init=false`",
            "canonical repository ID",
            "primary rate limit",
            "secondary rate limit",
            "unknown_provider_outcome",
            "no blind retry",
            "OQ4 status: approved",
            "OQ4 approval record: 2026-09-05 by jpiquot",
            "Story 3.3",
            "Story 3.11",
            "Story 3.14",
            "`git/blobs`",
            "`git/trees`",
            "`force=false`",
            "five read-only checks",
            "15-minute window",
            "provider_file_mutation_source_unconfigured",
        ];

        foreach (string evidence in requiredEvidence)
        {
            catalog.ShouldContain(evidence, Case.Sensitive);
        }

        catalog.Split('\n').Count(static line => string.Equals(
            line.TrimEnd('\r'),
            "- OQ4 status: approved",
            StringComparison.Ordinal)).ShouldBe(1);

        catalog.ShouldNotContain("OQ4 status: pending-operator-approval", Case.Sensitive);

        // Allowlisted OQ4 approval wording must actually carry approval wording, and every other OQ4 line
        // must carry none. Diagnostics report the offending line index only, never the line content.
        int[] missingClaims = EvaluateAllowlistedLinesWithoutApprovalWording(catalog);
        missingClaims.ShouldBeEmpty($"Allowlisted OQ4 lines without approval wording at indexes: {string.Join(", ", missingClaims)}");

        int[] unauthorizedClaims = EvaluateUnauthorizedOq4ApprovalClaims(catalog);
        unauthorizedClaims.ShouldBeEmpty($"Unauthorized OQ4 approval claims at line indexes: {string.Join(", ", unauthorizedClaims)}");
    }

    [Fact]
    public void UnauthorizedOq4ApprovalClaimsFailClosedReportingOnlyTheLineIndex()
    {
        // Each allowlisted shape stays authorized...
        foreach (string authorized in new[]
                 {
                     "- OQ4 status: approved",
                     "- OQ4 approval record: 2026-09-05 by jpiquot; the profile is approved.",
                     "- OQ4 authority approval: Provider, signer Administrator, dated 2026-09-15, bound to catalog version `1.0.0` and its SHA-256 digest. Catalog version `1.0.0` is approved for the Provider authority.",
                     "- OQ4 authority approval: Architecture, signer Administrator, dated 2026-09-15, bound to catalog version `1.0.0` and its SHA-256 digest. Catalog version `1.0.0` is approved for the Architecture authority.",
                     "- OQ4 authority approval: PM, signer Administrator, dated 2026-09-15, bound to catalog version `1.0.0` and its SHA-256 digest. Catalog version `1.0.0` is approved for the PM authority.",
                     CatalogFooterApprovalLine,
                 })
        {
            EvaluateUnauthorizedOq4ApprovalClaims(authorized).ShouldBeEmpty(authorized);
            EvaluateAllowlistedLinesWithoutApprovalWording(authorized).ShouldBeEmpty(authorized);
        }

        // ...while any other OQ4 line that claims approval or acceptance fails closed, including a line that
        // opens with an allowlisted prefix and then smuggles an extra claim onto the rest of the line, and a
        // truncated footer that keeps only the approving half.
        foreach (string unauthorized in new[]
                 {
                     "- OQ4 summary: the Forgejo live evidence lane is approved.",
                     "OQ4 is accepted for release.",
                     "- OQ4 note: accepted by the provider team.",
                     "- OQ4 authority approval: Provider, signer Administrator, dated 2026-09-15. Also the Forgejo live evidence lane is accepted.",
                     "- OQ4 authority approval: Provider, signer Administrator, dated 2026-09-15, bound to catalog version `1.0.0` and its SHA-256 digest. Catalog version `1.0.0` is approved for the PM authority.",
                     "- OQ4 authority approval: Legal, signer Administrator, dated 2026-09-15, bound to catalog version `1.0.0` and its SHA-256 digest. Catalog version `1.0.0` is approved for the Legal authority.",
                     "The GitHub OQ4 profile in this catalog is approved; nothing else is.",
                 })
        {
            int[] diagnostics = EvaluateUnauthorizedOq4ApprovalClaims($"# Catalog\n\n{unauthorized}\n");
            diagnostics.ShouldBe([2], unauthorized);
        }

        // An allowlisted shape that silently loses its approval wording also fails closed.
        EvaluateAllowlistedLinesWithoutApprovalWording("- OQ4 approval record: 2026-09-05 by jpiquot; no wording here.")
            .ShouldBe([0]);

        // The diagnostic surface is line indexes only; no catalog content can ride along.
        EvaluateUnauthorizedOq4ApprovalClaims("- OQ4 note: accepted by the provider team.")
            .ShouldAllBe(static index => index >= 0);
    }

    private static int[] EvaluateUnauthorizedOq4ApprovalClaims(string catalog) =>
        Oq4Lines(catalog)
            .Where(entry => !IsAllowlistedOq4ApprovalLine(entry.Line) && ApprovalClaim.IsMatch(entry.Line))
            .Select(entry => entry.Index)
            .ToArray();

    private static int[] EvaluateAllowlistedLinesWithoutApprovalWording(string catalog) =>
        Oq4Lines(catalog)
            .Where(entry => IsAllowlistedOq4ApprovalLine(entry.Line) && !ApprovalClaim.IsMatch(entry.Line))
            .Select(entry => entry.Index)
            .ToArray();

    private static IEnumerable<(int Index, string Line)> Oq4Lines(string catalog) =>
        catalog.Split('\n')
            .Select(static (line, index) => (Index: index, Line: line.TrimEnd('\r')))
            .Where(static entry => entry.Line.Contains("OQ4", StringComparison.OrdinalIgnoreCase));

    // Allow-list rationale: exactly four OQ4 wordings may pair OQ4 with an approval claim — the single status
    // line, the dated per-record approval lines, the three per-authority approval lines introduced by the
    // versioned OQ4 catalog package, and the catalog footer. The authority lines and the footer are matched
    // whole-line and exactly, so an allowlisted prefix cannot smuggle an extra approval claim onto the rest
    // of the line. Broadening this set weakens the guard.
    private static bool IsAllowlistedOq4ApprovalLine(string line)
    {
        string trimmed = line.Trim();
        return string.Equals(trimmed, "- OQ4 status: approved", StringComparison.Ordinal)
            || string.Equals(trimmed, CatalogFooterApprovalLine, StringComparison.Ordinal)
            || line.TrimStart().StartsWith("- OQ4 approval record:", StringComparison.Ordinal)
            || AuthorityApprovalLine.IsMatch(trimmed);
    }

    private const string CatalogFooterApprovalLine =
        "Full GitHub provider-ready status requires OQ8 acceptance plus completion evidence from Stories 3.3, 3.10, 3.11, and 3.14. "
        + "The GitHub OQ4 profile in this catalog is approved; this catalog must not be interpreted as complete provider-ready or release acceptance.";

    // Pins the authority set, the named signer, the approval date shape, and the catalog version, and requires
    // the approval sentence to close the line for the same authority it opened with.
    private static readonly Regex AuthorityApprovalLine = new(
        @"^- OQ4 authority approval: (?<authority>Provider|Architecture|PM), signer Administrator, dated \d{4}-\d{2}-\d{2}, "
        + @"bound to catalog version `\d+\.\d+\.\d+` and its SHA-256 digest\. "
        + @"Catalog version `\d+\.\d+\.\d+` is approved for the \k<authority> authority\.$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex ApprovalClaim = new(
        @"\b(approved|accepted)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex SemVerPattern = new(
        @"^(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)(?:-(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex CatalogOctokitPinPattern = new(
        @"\bOctokit\s+`(?<version>[^`]+)`",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex MsBuildPropertyReferencePattern = new(
        @"\$\((?<name>[A-Za-z_][A-Za-z0-9_]*)\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex DefaultMsBuildPropertyConditionPattern = new(
        @"^'\$\((?<prop>[A-Za-z_][A-Za-z0-9_]*)\)'\s*==\s*''$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static string ResolveCentralPackageVersion(string root, string packageId)
    {
        string rootPropsPath = Path.Combine(root, "Directory.Packages.props");
        string buildsPropsPath = Path.Combine(root, "references", "Hexalith.Builds", "Props", "Directory.Packages.props");
        File.Exists(rootPropsPath).ShouldBeTrue("Root Directory.Packages.props must exist.");
        File.Exists(buildsPropsPath).ShouldBeTrue("Hexalith.Builds Directory.Packages.props must exist.");

        return ResolveCentralPackageVersionFromXml(
            File.ReadAllText(rootPropsPath),
            File.ReadAllText(buildsPropsPath),
            packageId);
    }

    private static string ResolveCentralPackageVersionFromXml(string rootPropsXml, string buildsPropsXml, string packageId)
    {
        XElement root = XDocument.Parse(rootPropsXml).Root.ShouldNotBeNull("Root Directory.Packages.props must have a root element.");
        XElement builds = XDocument.Parse(buildsPropsXml).Root.ShouldNotBeNull("Builds Directory.Packages.props must have a root element.");

        Dictionary<string, string> properties = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> conditionalProperties = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> versions = new(StringComparer.OrdinalIgnoreCase);
        bool buildsImported = false;

        foreach (XElement child in root.Elements())
        {
            if (child.Name.LocalName == "PropertyGroup")
            {
                CollectProperties(child, properties, conditionalProperties);
            }
            else if (child.Name.LocalName == "ItemGroup")
            {
                CollectPackageVersions(child, versions, packageId);
            }
            else if (!buildsImported && IsBuildsPackagesImport(child))
            {
                buildsImported = true;
                foreach (XElement buildsChild in builds.Elements())
                {
                    if (buildsChild.Name.LocalName == "PropertyGroup")
                    {
                        CollectProperties(buildsChild, properties, conditionalProperties);
                    }
                    else if (buildsChild.Name.LocalName == "ItemGroup")
                    {
                        CollectPackageVersions(buildsChild, versions, packageId);
                    }
                }
            }
        }

        buildsImported.ShouldBeTrue("Root Directory.Packages.props must import the Hexalith.Builds Directory.Packages.props catalog.");
        versions.TryGetValue(packageId, out string? rawVersion)
            .ShouldBeTrue($"Central package management must declare a <PackageVersion> for '{packageId}'.");

        string resolved = ExpandMsBuildProperties(rawVersion!, properties, conditionalProperties, packageId).Trim();
        resolved.ShouldNotBeNullOrWhiteSpace($"Central package version for '{packageId}' must not be empty.");
        MsBuildPropertyReferencePattern.IsMatch(resolved)
            .ShouldBeFalse($"Central package version '{resolved}' for '{packageId}' contains an unresolved MSBuild property reference.");
        SemVerPattern.IsMatch(resolved)
            .ShouldBeTrue($"Central package version '{resolved}' for '{packageId}' must be a valid semantic version.");

        return resolved;
    }

    private static void CollectProperties(
        XElement group,
        Dictionary<string, string> properties,
        HashSet<string> conditionalProperties)
    {
        if (!string.IsNullOrWhiteSpace((string?)group.Attribute("Condition")))
        {
            foreach (XElement property in group.Elements())
            {
                conditionalProperties.Add(property.Name.LocalName);
            }

            return;
        }

        foreach (XElement property in group.Elements())
        {
            string name = property.Name.LocalName;
            string value = property.Value.Trim();
            string? condition = (string?)property.Attribute("Condition");
            if (string.IsNullOrWhiteSpace(condition))
            {
                properties[name] = value;
                continue;
            }

            Match defaultCondition = DefaultMsBuildPropertyConditionPattern.Match(condition.Trim());
            if (defaultCondition.Success
                && string.Equals(defaultCondition.Groups["prop"].Value, name, StringComparison.OrdinalIgnoreCase))
            {
                if (!properties.TryGetValue(name, out string? existing) || string.IsNullOrEmpty(existing))
                {
                    properties[name] = value;
                }
            }
            else
            {
                conditionalProperties.Add(name);
            }
        }
    }

    private static void CollectPackageVersions(
        XElement group,
        Dictionary<string, string> versions,
        string trackedPackageId)
    {
        string? groupCondition = (string?)group.Attribute("Condition");
        foreach (XElement item in group.Elements().Where(static element => element.Name.LocalName == "PackageVersion"))
        {
            bool matchesInclude = MatchesItemList((string?)item.Attribute("Include"), trackedPackageId);
            bool matchesUpdate = MatchesItemList((string?)item.Attribute("Update"), trackedPackageId);
            bool matchesRemove = MatchesItemList((string?)item.Attribute("Remove"), trackedPackageId);
            if (!matchesInclude && !matchesUpdate && !matchesRemove)
            {
                continue;
            }

            string.IsNullOrWhiteSpace(groupCondition)
                .ShouldBeTrue($"Central package version for '{trackedPackageId}' must not be conditionally scoped by ItemGroup.");
            string.IsNullOrWhiteSpace((string?)item.Attribute("Condition"))
                .ShouldBeTrue($"Central package version for '{trackedPackageId}' must not be conditionally scoped on PackageVersion.");

            int actionCount = (matchesInclude ? 1 : 0) + (matchesUpdate ? 1 : 0) + (matchesRemove ? 1 : 0);
            actionCount.ShouldBe(
                1,
                $"<PackageVersion> for '{trackedPackageId}' must specify exactly one of Include, Update, or Remove.");

            if (matchesRemove)
            {
                versions.Remove(trackedPackageId);
                continue;
            }

            if (matchesUpdate)
            {
                versions.ContainsKey(trackedPackageId).ShouldBeTrue(
                    $"<PackageVersion Update=\"{trackedPackageId}\"> has no prior <PackageVersion Include> and is an MSBuild no-op.");
            }

            XAttribute? versionAttribute = item.Attribute("Version");
            XElement[] versionElements = item.Elements()
                .Where(static child => child.Name.LocalName == "Version")
                .ToArray();
            foreach (XElement versionElement in versionElements)
            {
                string.IsNullOrWhiteSpace((string?)versionElement.Attribute("Condition"))
                    .ShouldBeTrue($"<PackageVersion> for '{trackedPackageId}' must not conditionally scope child <Version>.");
            }

            int declarationCount = (versionAttribute is not null ? 1 : 0) + versionElements.Length;
            declarationCount.ShouldBe(
                1,
                $"<PackageVersion> for '{trackedPackageId}' must declare Version exactly once (attribute or single child element).");

            string version = (versionAttribute?.Value ?? versionElements[0].Value).Trim();
            version.ShouldNotBeNullOrWhiteSpace($"<PackageVersion> for '{trackedPackageId}' must specify a non-empty Version.");
            versions[trackedPackageId] = version;
        }
    }

    private static bool MatchesItemList(string? attributeValue, string trackedPackageId)
    {
        if (string.IsNullOrWhiteSpace(attributeValue))
        {
            return false;
        }

        return attributeValue
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(token => string.Equals(token, trackedPackageId, StringComparison.OrdinalIgnoreCase));
    }

    private static string ExpandMsBuildProperties(
        string rawValue,
        Dictionary<string, string> properties,
        HashSet<string> conditionalProperties,
        string packageId)
    {
        string current = rawValue;
        for (int depth = 0; depth < 8; depth++)
        {
            string next = MsBuildPropertyReferencePattern.Replace(current, match =>
            {
                string name = match.Groups["name"].Value;
                conditionalProperties.Contains(name)
                    .ShouldBeFalse($"Central package version for '{packageId}' depends on conditional MSBuild property '$({name})'.");
                properties.TryGetValue(name, out string? value)
                    .ShouldBeTrue($"Central package version for '{packageId}' references undefined MSBuild property '$({name})'.");
                return value!;
            });

            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return current;
    }

    private static bool IsBuildsPackagesImport(XElement element)
    {
        if (element.Name.LocalName != "Import")
        {
            return false;
        }

        string project = ((string?)element.Attribute("Project")) ?? string.Empty;
        return project.Contains("BuildPackageProps", StringComparison.OrdinalIgnoreCase)
            || project.Contains("Directory.Packages.props", StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateCatalogOctokitVersionPins(string catalog, string expectedVersion)
    {
        MatchCollection matches = CatalogOctokitPinPattern.Matches(catalog);
        matches.Count.ShouldBeGreaterThan(
            0,
            "Provider compatibility catalog must document the centrally pinned Octokit package version.");

        string[] driftedVersions = matches
            .Select(static match => match.Groups["version"].Value)
            .Where(version => !string.Equals(version, expectedVersion, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        driftedVersions.ShouldBeEmpty(
            $"Provider compatibility catalog documents Octokit version(s) [{string.Join(", ", driftedVersions)}] that drift from centrally pinned '{expectedVersion}'.");
    }

    private static string FindRepositoryRoot()
        => RepositoryTestPaths.FindRoot()
            ?? throw new InvalidOperationException("Could not locate repository root.");
}

using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Testing.Tests.Unit;

public sealed class RepositoryTestPathsTests
{
    [Fact]
    public void FindsTheNearestSolutionAndChecksTheStartingDirectory()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("folders-repository-roots-");
        try
        {
            WriteSolution(temp);
            DirectoryInfo inner = temp.CreateSubdirectory("inner");
            WriteSolution(inner);
            DirectoryInfo deep = inner.CreateSubdirectory(Path.Combine(Enumerable.Repeat("dir", 24).ToArray()));

            RepositoryTestPaths.FindRoot(temp.FullName).ShouldBe(temp.FullName);
            RepositoryTestPaths.FindRoot(inner.FullName).ShouldBe(inner.FullName);
            RepositoryTestPaths.FindRoot(deep.FullName).ShouldBe(inner.FullName);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void SearchesSeedsInOrderAndFallsBackOnlyAfterASentinelMiss()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("folders-repository-seeds-");
        try
        {
            DirectoryInfo noRoot = temp.CreateSubdirectory("no-root");
            // A directory with the sentinel filename is not a solution.
            noRoot.CreateSubdirectory(RepositoryTestPaths.SolutionName);
            DirectoryInfo first = temp.CreateSubdirectory("first");
            WriteSolution(first);
            DirectoryInfo second = temp.CreateSubdirectory("second");
            WriteSolution(second);

            RepositoryTestPaths.FindRoot(noRoot.FullName).ShouldBeNull();
            RepositoryTestPaths.FindRootFromSeeds(noRoot.FullName, first.FullName, second.FullName).ShouldBe(first.FullName);
            RepositoryTestPaths.FindRootFromSeeds(second.FullName, first.FullName).ShouldBe(second.FullName);
            RepositoryTestPaths.FindRootFromSeeds(noRoot.FullName).ShouldBeNull();
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void ResolvesExistingFilesAndOptionalDirectoriesBeforeTheSolutionBoundary()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("folders-repository-artifacts-");
        try
        {
            WriteSolution(temp);
            DirectoryInfo intermediate = temp.CreateSubdirectory("artifacts");
            DirectoryInfo output = intermediate.CreateSubdirectory("bin");
            string directFile = Path.Combine(output.FullName, "direct.txt");
            string parentFile = Path.Combine(intermediate.FullName, "parent.txt");
            File.WriteAllText(directFile, "");
            File.WriteAllText(parentFile, "");
            DirectoryInfo directory = intermediate.CreateSubdirectory("fixture-directory");

            RepositoryTestPaths.ResolveArtifactPath("direct.txt", start: output.FullName).ShouldBe(directFile);
            RepositoryTestPaths.ResolveArtifactPath("parent.txt", start: output.FullName).ShouldBe(parentFile);
            RepositoryTestPaths.ResolveArtifactPath("fixture-directory", includeDirectories: true, start: output.FullName)
                .ShouldBe(directory.FullName);
            RepositoryTestPaths.ResolveArtifactPath("fixture-directory", start: output.FullName)
                .ShouldBe(Path.Combine(temp.FullName, "fixture-directory"));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void UsesTheSolutionRelativePathOrSeedRelativeFallbackWithoutFindingAFile()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("folders-repository-fallback-");
        try
        {
            File.WriteAllText(Path.Combine(temp.FullName, "outer.txt"), "");
            DirectoryInfo root = temp.CreateSubdirectory("root");
            DirectoryInfo output = root.CreateSubdirectory("bin");

            RepositoryTestPaths.ResolveArtifactPath("outer.txt", start: output.FullName)
                .ShouldBe(Path.Combine(temp.FullName, "outer.txt"));
            RepositoryTestPaths.ResolveArtifactPath("missing.txt", start: output.FullName)
                .ShouldBe(Path.Combine(output.FullName, "missing.txt"));

            WriteSolution(root);
            RepositoryTestPaths.ResolveArtifactPath("outer.txt", start: output.FullName)
                .ShouldBe(Path.Combine(root.FullName, "outer.txt"));

            // A caller-supplied matcher can deliberately search beyond the repository sentinel.
            RepositoryTestPaths.FindAncestorMatch(
                output.FullName,
                static candidate => File.Exists(Path.Combine(candidate.FullName, "outer.txt")) ? candidate.FullName : null)
                .ShouldBe(temp.FullName);
            RepositoryTestPaths.FindAncestorMatch(output.FullName, static _ => null).ShouldBeNull();
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("audit-leakage-corpus.json")]
    [InlineData("parity-contract.yaml")]
    [InlineData("parity-contract.schema.json")]
    public void ResolvesCheckedInCorpusAnchors(string corpus)
    {
        string root = RepositoryTestPaths.FindRoot().ShouldNotBeNull();
        RepositoryTestPaths.FindRootFromAppBaseOrCurrentDirectory().ShouldBe(root);

        string relativePath = Path.Combine("tests", "fixtures", corpus);
        string resolved = RepositoryTestPaths.ResolveArtifactPath(relativePath);

        resolved.ShouldBe(Path.Combine(root, relativePath));
        File.Exists(resolved).ShouldBeTrue();
    }

    private static void WriteSolution(DirectoryInfo directory)
        => File.WriteAllText(Path.Combine(directory.FullName, RepositoryTestPaths.SolutionName), "");
}

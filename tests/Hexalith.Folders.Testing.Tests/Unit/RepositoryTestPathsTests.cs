using System.Diagnostics;

using Hexalith.Folders.Testing.Paths;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Testing.Tests.Unit;

public sealed class RepositoryTestPathsTests
{
    private const string LookupProbeDirectoryVariable = "HEXALITH_FOLDERS_REPOSITORY_LOOKUP_PROBE_CWD";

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

            AssertPath(RepositoryTestPaths.FindRoot(temp.FullName), temp.FullName, "The outer solution should match its own directory.");
            AssertPath(RepositoryTestPaths.FindRoot(inner.FullName), inner.FullName, "The inner solution should match its own directory.");
            AssertPath(RepositoryTestPaths.FindRoot(deep.FullName), inner.FullName, "The closest solution ancestor should win.");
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

            AssertPath(RepositoryTestPaths.FindRoot(noRoot.FullName), null, "A directory with the solution name should not count.");
            AssertPath(RepositoryTestPaths.FindRootFromSeeds(noRoot.FullName, first.FullName, second.FullName), first.FullName, "A missing solution should fall back to the next seed.");
            AssertPath(RepositoryTestPaths.FindRootFromSeeds(second.FullName, first.FullName), second.FullName, "The first matching seed should win.");
            AssertPath(RepositoryTestPaths.FindRootFromSeeds(noRoot.FullName), null, "Missing solutions should yield a missing root.");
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

            AssertPath(RepositoryTestPaths.ResolveArtifactPath("direct.txt", start: output.FullName), directFile, "The starting directory should be searched.");
            AssertPath(RepositoryTestPaths.ResolveArtifactPath("parent.txt", start: output.FullName), parentFile, "Ancestor files should be found.");
            AssertPath(RepositoryTestPaths.ResolveArtifactPath("fixture-directory", includeDirectories: true, start: output.FullName),
                directory.FullName, "Existing directories should match when enabled.");
            AssertPath(RepositoryTestPaths.ResolveArtifactPath("fixture-directory", start: output.FullName),
                Path.Combine(temp.FullName, "fixture-directory"), "Ignoring directories should fall back to the solution-relative path.");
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

            AssertPath(RepositoryTestPaths.ResolveArtifactPath("outer.txt", start: output.FullName),
                Path.Combine(temp.FullName, "outer.txt"), "Without a solution boundary, the search should reach the outer file.");
            AssertPath(RepositoryTestPaths.ResolveArtifactPath("missing.txt", start: output.FullName),
                Path.Combine(output.FullName, "missing.txt"), "Without a solution or file, the search should return a seed-relative path.");

            WriteSolution(root);
            AssertPath(RepositoryTestPaths.ResolveArtifactPath("outer.txt", start: output.FullName),
                Path.Combine(root.FullName, "outer.txt"), "The search should stop at the solution boundary.");

            // A caller-supplied matcher can deliberately search beyond the repository sentinel.
            AssertPath(RepositoryTestPaths.FindAncestorMatch(
                output.FullName,
                static candidate => File.Exists(Path.Combine(candidate.FullName, "outer.txt")) ? candidate.FullName : null),
                temp.FullName, "A custom matcher should be able to search beyond the solution boundary.");
            AssertPath(RepositoryTestPaths.FindAncestorMatch(output.FullName, static _ => null), null,
                "A custom matcher that never matches should yield a missing root.");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LooksUpAppBaseAndCurrentDirectoryInAnIsolatedProcessAsync()
    {
        if (Environment.GetEnvironmentVariable(LookupProbeDirectoryVariable) is { } workingDirectoryPath)
        {
            // xUnit moves the child to its assembly directory before running the test.
            Directory.SetCurrentDirectory(workingDirectoryPath);
            DirectoryInfo workingDirectory = new(workingDirectoryPath);
            DirectoryInfo appBase = new(AppContext.BaseDirectory);
            AssertPath(RepositoryTestPaths.FindRootFromAppBaseOrCurrentDirectory(), null, "Both roots are missing.");
            WriteSolution(workingDirectory);
            AssertPath(RepositoryTestPaths.FindRootFromAppBaseOrCurrentDirectory(), workingDirectory.FullName,
                "The working directory is used when the application base misses.");
            WriteSolution(appBase);
            AssertPath(RepositoryTestPaths.FindRootFromAppBaseOrCurrentDirectory(), appBase.FullName,
                "The application base wins when both roots exist.");
            return;
        }

        DirectoryInfo temp = Directory.CreateTempSubdirectory("folders-repository-process-");
        try
        {
            DirectoryInfo appBase = temp.CreateSubdirectory("app");
            DirectoryInfo workingDirectory = temp.CreateSubdirectory("cwd");
            string assemblyName = Path.GetFileName(typeof(RepositoryTestPathsTests).Assembly.Location);
            // Relocate the test runner so the real checkout is outside both search paths.
            foreach (string source in Directory.EnumerateFiles(AppContext.BaseDirectory)
                .Where(static path => Path.GetExtension(path) is ".dll" or ".json"))
            {
                File.Copy(source, Path.Combine(appBase.FullName, Path.GetFileName(source)));
            }

            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                WorkingDirectory = workingDirectory.FullName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.Environment[LookupProbeDirectoryVariable] = workingDirectory.FullName;
            start.ArgumentList.Add(Path.Combine(appBase.FullName, assemblyName));
            start.ArgumentList.Add("-method");
            start.ArgumentList.Add($"{typeof(RepositoryTestPathsTests).FullName}.{nameof(LooksUpAppBaseAndCurrentDirectoryInAnIsolatedProcessAsync)}");

            using Process process = Process.Start(start) ?? throw new InvalidOperationException("The repository lookup subprocess could not start.");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }

            process.ExitCode.ShouldBe(0);
            // The runner can succeed with zero tests if the method filter matches nothing.
            File.Exists(Path.Combine(appBase.FullName, RepositoryTestPaths.SolutionName))
                .ShouldBeTrue("The subprocess should have executed the repository lookup assertions.");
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
        AssertPath(RepositoryTestPaths.FindRootFromAppBaseOrCurrentDirectory(), root, "The checked-in solution should be found.");

        string relativePath = Path.Combine("tests", "fixtures", corpus);
        string resolved = RepositoryTestPaths.ResolveArtifactPath(relativePath);

        AssertPath(resolved, Path.Combine(root, relativePath), "The artifact should resolve under the checked-in fixtures.");
        File.Exists(resolved).ShouldBeTrue();
    }

    private static void AssertPath(string? actual, string? expected, string scenario)
        => Assert.True(string.Equals(actual, expected, StringComparison.Ordinal), scenario);

    private static void WriteSolution(DirectoryInfo directory)
        => File.WriteAllText(Path.Combine(directory.FullName, RepositoryTestPaths.SolutionName), "");
}

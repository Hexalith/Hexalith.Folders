namespace Hexalith.Folders.Testing.Paths;

/// <summary>Finds repository roots and fixtures from test output or explicitly supplied directories.</summary>
public static class RepositoryTestPaths
{
    /// <summary>Gets the filename that identifies the Folders repository root.</summary>
    public const string SolutionName = "Hexalith.Folders.slnx";

    /// <summary>Finds the nearest solution ancestor of the supplied directory, or of the application base directory.</summary>
    /// <param name="start">The starting directory, or <see langword="null"/> to use the application base directory.</param>
    /// <returns>The root path, or <see langword="null"/> if no ancestor contains the solution.</returns>
    public static string? FindRoot(string? start = null)
        => FindAncestorMatch(
            start ?? AppContext.BaseDirectory,
            static directory => File.Exists(Path.Combine(directory.FullName, SolutionName)) ? directory.FullName : null);

    /// <summary>Finds a root from the application base, then the current directory if necessary.</summary>
    /// <returns>The root path, or <see langword="null"/> if neither starting directory has a solution ancestor.</returns>
    public static string? FindRootFromAppBaseOrCurrentDirectory()
        => FindRootFromSeeds(AppContext.BaseDirectory, Directory.GetCurrentDirectory());

    /// <summary>Finds a solution root from the first seed with a matching ancestor.</summary>
    /// <param name="seeds">The starting directories in lookup order.</param>
    /// <returns>The first matching root, or <see langword="null"/> if no seed matches.</returns>
    public static string? FindRootFromSeeds(params string[] seeds)
    {
        ArgumentNullException.ThrowIfNull(seeds);

        foreach (string seed in seeds)
        {
            if (FindRoot(seed) is { } root)
            {
                return root;
            }
        }

        return null;
    }

    /// <summary>Finds a fixture in the test output or its ancestors, stopping at the first solution ancestor.</summary>
    /// <param name="relativePath">The fixture path relative to each candidate directory.</param>
    /// <param name="includeDirectories">Whether an existing directory is also a match.</param>
    /// <param name="start">The starting directory, or <see langword="null"/> to use the application base directory.</param>
    /// <returns>The matching path, the solution-relative path if the solution is encountered first, or the starting-directory-relative path if neither is found.</returns>
    public static string ResolveArtifactPath(string relativePath, bool includeDirectories = false, string? start = null)
    {
        start ??= AppContext.BaseDirectory;
        return FindAncestorMatch(
            start,
            directory =>
            {
                string candidate = Path.Combine(directory.FullName, relativePath);
                return File.Exists(candidate)
                    || (includeDirectories && Directory.Exists(candidate))
                    || File.Exists(Path.Combine(directory.FullName, SolutionName))
                    ? candidate
                    : null;
            }) ?? Path.Combine(start, relativePath);
    }

    /// <summary>Walks from a seed to find the first matching artifact or directory, without imposing a solution boundary.</summary>
    /// <param name="start">The starting directory.</param>
    /// <param name="match">Selects a value from a candidate directory, or returns <see langword="null"/> to continue.</param>
    /// <returns>The selected value, or <see langword="null"/> if the entire ancestry was searched.</returns>
    public static string? FindAncestorMatch(string start, Func<DirectoryInfo, string?> match)
    {
        ArgumentNullException.ThrowIfNull(match);

        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            if (match(directory) is { } result)
            {
                return result;
            }
        }

        return null;
    }
}

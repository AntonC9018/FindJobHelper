using FindJobHelper.CVGeneration;

namespace FindJobHelper.Generation;

public sealed record ResolvedLatexExecutables(
    string SelectionSource,
    string Directory,
    LatexExecutablePaths Paths);

public static class LatexBinaryDirectoryResolver
{
    public const string EnvironmentVariable = "FINDJOBHELPER_LATEX_BIN_DIRECTORY";
    public const string TeXLiveRootEnvironmentVariable = "FINDJOBHELPER_TEXLIVE_ROOT";
    public const string TeXLiveYear = "2026";
    private static readonly TimeSpan XeLatexProbeTimeout = TimeSpan.FromSeconds(10);

    public static ResolvedLatexExecutables Resolve(string? commandLineDirectory) =>
        Resolve(commandLineDirectory, XeLatexProbeTimeout);

    internal static ResolvedLatexExecutables Resolve(
        string? commandLineDirectory,
        TimeSpan xelatexProbeTimeout)
    {
        if (!string.IsNullOrWhiteSpace(commandLineDirectory))
        {
            return FromDirectory(selectionSource: "--latex-bin-directory", directory: commandLineDirectory);
        }

        var environmentDirectory = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(environmentDirectory))
        {
            return FromDirectory(selectionSource: EnvironmentVariable, directory: environmentDirectory);
        }

        var discovery = new Discovery(xelatexProbeTimeout);
        var localResult = TryResolveFromLocalTeXLive(discovery);
        if (localResult is not null)
        {
            return localResult;
        }

        var pathResult = TryResolveFromPath(discovery);
        if (pathResult is not null)
        {
            return pathResult;
        }

        throw LatexBinaryDirectoryResolutionException.DiscoveryFailed(discovery.SkippedCandidates);
    }

    internal static string? TryNormalizePathDirectory(string directory)
    {
        try
        {
            return Path.GetFullPath(directory);
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or PathTooLongException
                or NotSupportedException)
        {
            return null;
        }
    }

    private static ResolvedLatexExecutables? TryResolveFromLocalTeXLive(Discovery discovery)
    {
        var localRoot = ResolveLocalTeXLiveRoot();
        var binRoot = Path.Combine(localRoot, "bin");
        if (!Directory.Exists(binRoot))
        {
            return null;
        }

        var candidateDirectories = Directory.EnumerateDirectories(binRoot)
            .OrderBy(static path => path, StringComparer.Ordinal);
        foreach (var directory in candidateDirectories)
        {
            var fullDirectory = Path.GetFullPath(directory);
            var result = discovery.TryResolve(
                selectionSource: "default local TeX Live 2026 installation",
                normalizedDirectory: fullDirectory);
            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }

    private static string ResolveLocalTeXLiveRoot()
    {
        var localRoot = Environment.GetEnvironmentVariable(TeXLiveRootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(localRoot))
        {
            return localRoot;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(
            userProfile,
            ".local",
            "share",
            "findjobhelper",
            "texlive",
            TeXLiveYear);
    }

    private static ResolvedLatexExecutables? TryResolveFromPath(Discovery discovery)
    {
        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var pathDirectories = pathVariable.Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var directory in pathDirectories)
        {
            var fullDirectory = TryNormalizePathDirectory(directory);
            if (fullDirectory is null)
            {
                continue;
            }

            var result = discovery.TryResolve(
                selectionSource: "PATH environment variable",
                normalizedDirectory: fullDirectory);
            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }

    private sealed class Discovery(TimeSpan xelatexProbeTimeout)
    {
        private readonly HashSet<string> _visitedDirectories = CreateDirectorySet();
        private readonly List<SkippedLatexCandidate> _skippedCandidates = [];

        public IReadOnlyList<SkippedLatexCandidate> SkippedCandidates => _skippedCandidates;

        public ResolvedLatexExecutables? TryResolve(
            string selectionSource,
            string normalizedDirectory)
        {
            var directory = Path.TrimEndingDirectorySeparator(normalizedDirectory);
            if (!_visitedDirectories.Add(directory))
            {
                return null;
            }

            var result = TryResolveFromDirectory(
                selectionSource: selectionSource,
                normalizedDirectory: directory);
            if (result is null)
            {
                return null;
            }

            var failure = XeLatexProbe.Run(result.Paths.XeLatex, xelatexProbeTimeout);
            if (failure is not null)
            {
                _skippedCandidates.Add(new(directory, failure));
                return null;
            }

            return result;
        }

        private static HashSet<string> CreateDirectorySet()
        {
            if (OperatingSystem.IsWindows())
            {
                return new(StringComparer.OrdinalIgnoreCase);
            }

            return new(StringComparer.Ordinal);
        }
    }

    private static ResolvedLatexExecutables FromDirectory(
        string selectionSource,
        string directory)
    {
        var fullDirectory = TryNormalizePathDirectory(directory);
        if (fullDirectory is null)
        {
            throw LatexBinaryDirectoryResolutionException.InvalidDirectory(
                selectionSource: selectionSource,
                directory: directory);
        }

        var result = TryResolveFromDirectory(selectionSource: selectionSource, normalizedDirectory: fullDirectory);
        if (result is not null)
        {
            return result;
        }

        throw LatexBinaryDirectoryResolutionException.MissingExecutables(
            selectionSource: selectionSource,
            directory: fullDirectory);
    }

    private static ResolvedLatexExecutables? TryResolveFromDirectory(
        string selectionSource,
        string normalizedDirectory)
    {
        var latexmk = ResolveExecutable(directory: normalizedDirectory, name: "latexmk");
        var xelatex = ResolveExecutable(directory: normalizedDirectory, name: "xelatex");
        if (latexmk is null)
        {
            return null;
        }
        if (xelatex is null)
        {
            return null;
        }

        var executables =
            new LatexExecutablePaths(Latexmk: latexmk, XeLatex: xelatex);
        return new(
            SelectionSource: selectionSource,
            Directory: normalizedDirectory,
            executables);
    }

    private static string? ResolveExecutable(string directory, string name)
    {
        string[] extensions = OperatingSystem.IsWindows()
            ? [".exe", ".cmd", ".bat", string.Empty]
            : [string.Empty];
        foreach (var extension in extensions)
        {
            var fileName = $"{name}{extension}";
            var path = Path.Combine(directory, fileName);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }
}

internal sealed record SkippedLatexCandidate(string Directory, XeLatexProbeFailure Failure);

internal sealed class LatexBinaryDirectoryResolutionException : InvalidOperationException
{
    private LatexBinaryDirectoryResolutionException(
        string message,
        string selectionSource,
        string? directory,
        IReadOnlyList<SkippedLatexCandidate> skippedCandidates)
        : base(message)
    {
        SelectionSource = selectionSource;
        Directory = directory;
        SkippedCandidates = skippedCandidates;
    }

    public string SelectionSource { get; }

    /// <summary><see langword="null"/> when automatic discovery found no directory.</summary>
    public string? Directory { get; }

    /// <summary>Directories that automatic discovery rejected, in probing order.</summary>
    public IReadOnlyList<SkippedLatexCandidate> SkippedCandidates { get; }

    public static LatexBinaryDirectoryResolutionException InvalidDirectory(
        string selectionSource,
        string directory)
    {
        var message =
            $"LaTeX binary directory '{directory}' selected by {selectionSource} is not a valid path.";
        return new(
            message: message,
            selectionSource: selectionSource,
            directory: directory,
            skippedCandidates: []);
    }

    public static LatexBinaryDirectoryResolutionException MissingExecutables(
        string selectionSource,
        string directory)
    {
        var message =
            $"LaTeX binary directory '{directory}' selected by {selectionSource} must contain both latexmk and xelatex.";
        return new(
            message: message,
            selectionSource: selectionSource,
            directory: directory,
            skippedCandidates: []);
    }

    public static LatexBinaryDirectoryResolutionException DiscoveryFailed(
        IReadOnlyList<SkippedLatexCandidate> skippedCandidates)
    {
        const string baseMessage =
            "Could not find one directory containing both latexmk and xelatex.";
        const string guidance =
            "Run scripts/setup-latex.sh or specify --latex-bin-directory.";
        var message = $"{baseMessage} {guidance}";
        if (skippedCandidates.Count > 0)
        {
            var descriptions = skippedCandidates.Select(static candidate =>
                $"{candidate.Directory} ({candidate.Failure.Description})");
            var formattedCandidates = string.Join(separator: "; ", values: descriptions);
            message =
                $"{baseMessage} Candidate directories were skipped because xelatex failed to run: {formattedCandidates}. {guidance}";
        }

        return new(
            message: message,
            selectionSource: "automatic discovery",
            directory: null,
            skippedCandidates: skippedCandidates);
    }
}

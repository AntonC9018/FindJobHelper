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

    public static ResolvedLatexExecutables Resolve(string? commandLineDirectory)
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

        var localRoot = Environment.GetEnvironmentVariable(TeXLiveRootEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(localRoot))
        {
            localRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "share",
                "findjobhelper",
                "texlive",
                TeXLiveYear);
        }

        var binRoot = Path.Combine(localRoot, "bin");
        if (Directory.Exists(binRoot))
        {
            foreach (var directory in Directory.EnumerateDirectories(binRoot)
                         .OrderBy(static path => path, StringComparer.Ordinal))
            {
                var result = TryResolveFromDirectory(
                    selectionSource: "default local TeX Live 2026 installation",
                    normalizedDirectory: Path.GetFullPath(directory));
                if (result is not null)
                {
                    return result;
                }
            }
        }

        var pathDirectories = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var directory in pathDirectories)
        {
            var fullDirectory = TryNormalizePathDirectory(directory);
            if (fullDirectory is null)
            {
                continue;
            }

            var result = TryResolveFromDirectory(
                selectionSource: "PATH environment variable",
                normalizedDirectory: fullDirectory);
            if (result is not null)
            {
                return result;
            }
        }

        throw new InvalidOperationException(
            "Could not find one directory containing both latexmk and xelatex. Run scripts/setup-latex.sh or specify --latex-bin-directory.");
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

internal sealed class LatexBinaryDirectoryResolutionException : InvalidOperationException
{
    private LatexBinaryDirectoryResolutionException(
        string message,
        string selectionSource,
        string directory)
        : base(message)
    {
        SelectionSource = selectionSource;
        Directory = directory;
    }

    public string SelectionSource { get; }

    public string Directory { get; }

    public static LatexBinaryDirectoryResolutionException InvalidDirectory(
        string selectionSource,
        string directory)
    {
        var message =
            $"LaTeX binary directory '{directory}' selected by {selectionSource} is not a valid path.";
        return new(
            message: message,
            selectionSource: selectionSource,
            directory: directory);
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
            directory: directory);
    }
}

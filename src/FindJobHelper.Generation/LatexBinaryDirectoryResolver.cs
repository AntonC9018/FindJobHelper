using System.ComponentModel;
using System.Diagnostics;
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
    private const int XeLatexProbeTimeoutMilliseconds = 10_000;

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

        var skippedDirectories = new List<string>();
        var localResult = TryResolveFromLocalTeXLive(skippedDirectories);
        if (localResult is not null)
        {
            return localResult;
        }

        var pathResult = TryResolveFromPath(skippedDirectories);
        if (pathResult is not null)
        {
            return pathResult;
        }

        throw CreateUnresolvedDiscoveryException(skippedDirectories);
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

    private static ResolvedLatexExecutables? TryResolveFromLocalTeXLive(
        List<string> skippedDirectories)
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
            var result = TryResolveDiscoveredDirectory(
                selectionSource: "default local TeX Live 2026 installation",
                normalizedDirectory: fullDirectory,
                skippedDirectories: skippedDirectories);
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

    private static ResolvedLatexExecutables? TryResolveFromPath(
        List<string> skippedDirectories)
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

            var result = TryResolveDiscoveredDirectory(
                selectionSource: "PATH environment variable",
                normalizedDirectory: fullDirectory,
                skippedDirectories: skippedDirectories);
            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }

    private static ResolvedLatexExecutables? TryResolveDiscoveredDirectory(
        string selectionSource,
        string normalizedDirectory,
        List<string> skippedDirectories)
    {
        var result = TryResolveFromDirectory(
            selectionSource: selectionSource,
            normalizedDirectory: normalizedDirectory);
        if (result is null)
        {
            return null;
        }

        if (!IsXeLatexRunnable(result.Paths.XeLatex))
        {
            skippedDirectories.Add(normalizedDirectory);
            return null;
        }

        return result;
    }

    private static bool IsXeLatexRunnable(string xelatexPath)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = xelatexPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add("--version");

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            process.OutputDataReceived += static (_, _) => { };
            process.ErrorDataReceived += static (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            TryCloseStandardInput(process);

            if (!process.WaitForExit(XeLatexProbeTimeoutMilliseconds))
            {
                TryKillProcess(process);
                return false;
            }

            if (process.ExitCode == 0)
            {
                return true;
            }

            return false;
        }
        catch (Exception exception) when (IsProcessProbeFailure(exception))
        {
            return false;
        }
    }

    private static bool IsProcessProbeFailure(Exception exception)
    {
        if (exception is Win32Exception)
        {
            return true;
        }
        if (exception is IOException)
        {
            return true;
        }
        if (exception is InvalidOperationException)
        {
            return true;
        }
        if (exception is UnauthorizedAccessException)
        {
            return true;
        }
        if (exception is NotSupportedException)
        {
            return true;
        }

        return false;
    }

    private static void TryCloseStandardInput(Process process)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (Exception exception) when (
            exception is IOException
                or InvalidOperationException)
        {
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (AggregateException)
        {
        }
        catch (Exception exception) when (IsProcessProbeFailure(exception))
        {
        }
    }

    private static InvalidOperationException CreateUnresolvedDiscoveryException(
        IReadOnlyList<string> skippedDirectories)
    {
        const string baseMessage =
            "Could not find one directory containing both latexmk and xelatex.";
        const string guidance =
            "Run scripts/setup-latex.sh or specify --latex-bin-directory.";
        if (skippedDirectories.Count == 0)
        {
            var message = $"{baseMessage} {guidance}";
            return new(message);
        }

        var distinctDirectories = skippedDirectories
            .Distinct(StringComparer.Ordinal);
        var formattedDirectories = string.Join(separator: ", ", values: distinctDirectories);
        var skippedMessage =
            $"{baseMessage} Candidate directories were skipped because xelatex failed to run ({formattedDirectories}). {guidance}";
        return new(skippedMessage);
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

using System.Diagnostics;
using System.Globalization;
using FindJobHelper.CVGeneration;
using FindJobHelper.Generation;

namespace FindJobHelper.Generation.Tests;

public sealed class LatexBinaryDirectoryResolverTests
{
    [Fact]
    public void CommandLineDirectorySuppliesBothExecutables()
    {
        using var fixture = new ExecutableDirectoryFixture();

        var result = LatexBinaryDirectoryResolver.Resolve(fixture.Directory);

        var expectedDirectory = Path.GetFullPath(fixture.Directory);
        Assert.Equal(expected: "--latex-bin-directory", actual: result.SelectionSource);
        Assert.Equal(expected: expectedDirectory, actual: result.Directory);
        Assert.Equal(expected: fixture.Latexmk, actual: result.Paths.Latexmk);
        Assert.Equal(expected: fixture.XeLatex, actual: result.Paths.XeLatex);
    }

    [Fact]
    public void EnvironmentVariableDirectorySuppliesBothExecutablesWithoutProbing()
    {
        using var fixture = new ExecutableDirectoryFixture();
        using var environment = new LatexEnvironmentScope();
        environment.SetEnvironmentDirectory(fixture.Directory);

        var result = LatexBinaryDirectoryResolver.Resolve(commandLineDirectory: null);

        var expectedDirectory = Path.GetFullPath(fixture.Directory);
        Assert.Equal(expected: LatexBinaryDirectoryResolver.EnvironmentVariable, actual: result.SelectionSource);
        Assert.Equal(expected: expectedDirectory, actual: result.Directory);
        Assert.Equal(expected: fixture.Latexmk, actual: result.Paths.Latexmk);
        Assert.Equal(expected: fixture.XeLatex, actual: result.Paths.XeLatex);
    }

    [Fact]
    public void CommandLineDirectoryRejectsMixedOrMissingTools()
    {
        var tempRoot = Path.GetTempPath();
        var directoryName = $"fjh-latex-{Guid.NewGuid():N}";
        var directory = Path.Combine(tempRoot, directoryName);
        Directory.CreateDirectory(directory);
        try
        {
            var latexmkName = ExecutableName("latexmk");
            var latexmkPath = Path.Combine(directory, latexmkName);
            File.WriteAllText(path: latexmkPath, contents: string.Empty);

            var exception = Assert.Throws<LatexBinaryDirectoryResolutionException>(
                () => LatexBinaryDirectoryResolver.Resolve(directory));

            Assert.Contains(
                expectedSubstring: "both latexmk and xelatex",
                actualString: exception.Message,
                StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void MalformedPathDirectoryIsSkipped()
    {
        Assert.Null(LatexBinaryDirectoryResolver.TryNormalizePathDirectory("\0"));
    }

    [UnixFact]
    public void Resolve_SkipsUnrunnableLocalTeXLiveAndFallsBackToWorkingPath()
    {
        using var workspace = new TempDirectoryScope();
        var localRoot = workspace.CreateSubdirectory("texlive");
        var brokenLocalBin = Path.Combine(localRoot, "bin", "x86_64-linux");
        CreateScriptCandidate(directory: brokenLocalBin, exitCode: 1);

        var workingPathDir = workspace.CreateSubdirectory("working-path");
        var workingExecutables = CreateVersionCheckingCandidate(workingPathDir);

        using var environment = new LatexEnvironmentScope();
        environment.SetAutomaticDiscovery(
            texLiveRoot: localRoot,
            path: workingPathDir);

        var result = LatexBinaryDirectoryResolver.Resolve(commandLineDirectory: null);

        var expectedDirectory = Path.GetFullPath(workingPathDir);
        Assert.Equal(expected: "PATH environment variable", actual: result.SelectionSource);
        Assert.Equal(expected: expectedDirectory, actual: result.Directory);
        Assert.Equal(expected: workingExecutables.Latexmk, actual: result.Paths.Latexmk);
        Assert.Equal(expected: workingExecutables.XeLatex, actual: result.Paths.XeLatex);
    }

    [UnixFact]
    public void Resolve_SkipsFailingAndUnstartablePathCandidatesAndSelectsWorkingPathCandidate()
    {
        using var workspace = new TempDirectoryScope();
        var missingLocalRoot = Path.Combine(workspace.RootPath, "missing-texlive");
        var unstartablePathDir = workspace.CreateSubdirectory("unstartable-path");
        CreateUnstartableCandidate(unstartablePathDir);

        var failingPathDir = workspace.CreateSubdirectory("failing-path");
        CreateScriptCandidate(directory: failingPathDir, exitCode: 1);

        var workingPathDir = workspace.CreateSubdirectory("working-path");
        var workingExecutables = CreateVersionCheckingCandidate(workingPathDir);

        var combinedPath = string.Join(
            separator: Path.PathSeparator,
            unstartablePathDir,
            failingPathDir,
            workingPathDir);
        using var environment = new LatexEnvironmentScope();
        environment.SetAutomaticDiscovery(
            texLiveRoot: missingLocalRoot,
            path: combinedPath);

        var result = LatexBinaryDirectoryResolver.Resolve(commandLineDirectory: null);

        var expectedDirectory = Path.GetFullPath(workingPathDir);
        Assert.Equal(expected: "PATH environment variable", actual: result.SelectionSource);
        Assert.Equal(expected: expectedDirectory, actual: result.Directory);
        Assert.Equal(expected: workingExecutables.Latexmk, actual: result.Paths.Latexmk);
        Assert.Equal(expected: workingExecutables.XeLatex, actual: result.Paths.XeLatex);
    }

    [UnixFact]
    public void Resolve_SelectsWorkingLocalTeXLiveBeforePath()
    {
        using var workspace = new TempDirectoryScope();
        var localRoot = workspace.CreateSubdirectory("texlive");
        var localBin = Path.Combine(localRoot, "bin", "x86_64-linux");
        var localExecutables = CreateVersionCheckingCandidate(localBin);

        var workingPathDir = workspace.CreateSubdirectory("working-path");
        CreateVersionCheckingCandidate(workingPathDir);

        using var environment = new LatexEnvironmentScope();
        environment.SetAutomaticDiscovery(
            texLiveRoot: localRoot,
            path: workingPathDir);

        var result = LatexBinaryDirectoryResolver.Resolve(commandLineDirectory: null);

        var expectedDirectory = Path.GetFullPath(localBin);
        Assert.Equal(expected: "default local TeX Live 2026 installation", actual: result.SelectionSource);
        Assert.Equal(expected: expectedDirectory, actual: result.Directory);
        Assert.Equal(expected: localExecutables.Latexmk, actual: result.Paths.Latexmk);
        Assert.Equal(expected: localExecutables.XeLatex, actual: result.Paths.XeLatex);
    }

    [UnixFact]
    public void Resolve_WhenAllDiscoveredCandidatesFailToRun_ReportsWhyEachWasSkipped()
    {
        using var workspace = new TempDirectoryScope();
        var localRoot = workspace.CreateSubdirectory("texlive");
        var localBin = Path.Combine(localRoot, "bin", "x86_64-linux");
        const string failingScript =
            """
            #!/bin/sh
            echo ignored output
            echo >&2
            echo "Could not start dynamically linked executable" >&2
            echo "second line" >&2
            exit 127
            """;
        CreateXeLatexScriptCandidate(directory: localBin, scriptContents: failingScript);

        var silentPathDir = workspace.CreateSubdirectory("silent-path");
        CreateScriptCandidate(directory: silentPathDir, exitCode: 1);

        var unstartablePathDir = workspace.CreateSubdirectory("unstartable-path");
        CreateUnstartableCandidate(unstartablePathDir);

        var combinedPath = string.Join(
            separator: Path.PathSeparator,
            silentPathDir,
            unstartablePathDir);
        using var environment = new LatexEnvironmentScope();
        environment.SetAutomaticDiscovery(
            texLiveRoot: localRoot,
            path: combinedPath);

        var exception = Assert.Throws<LatexBinaryDirectoryResolutionException>(
            () => LatexBinaryDirectoryResolver.Resolve(commandLineDirectory: null));

        Assert.Null(exception.Directory);
        Assert.Collection(
            exception.SkippedCandidates,
            candidate =>
            {
                Assert.Equal(expected: localBin, actual: candidate.Directory);
                var expectedFailure = new XeLatexProbeFailure.NonzeroExit(
                    ExitCode: 127,
                    FirstErrorLine: "Could not start dynamically linked executable");
                Assert.Equal(expected: expectedFailure, actual: candidate.Failure);
            },
            candidate =>
            {
                Assert.Equal(expected: silentPathDir, actual: candidate.Directory);
                var expectedFailure = new XeLatexProbeFailure.NonzeroExit(
                    ExitCode: 1,
                    FirstErrorLine: null);
                Assert.Equal(expected: expectedFailure, actual: candidate.Failure);
            },
            candidate =>
            {
                Assert.Equal(expected: unstartablePathDir, actual: candidate.Directory);
                Assert.IsType<XeLatexProbeFailure.StartError>(candidate.Failure);
            });

        string[] expectedFragments =
        [
            "Candidate directories were skipped because xelatex failed to run: ",
            $"{localBin} (exit code 127: Could not start dynamically linked executable); ",
            $"{silentPathDir} (exit code 1); ",
            $"{unstartablePathDir} (could not be run: ",
        ];
        Assert.All(expectedFragments, fragment => Assert.Contains(
            expectedSubstring: fragment,
            actualString: exception.Message,
            StringComparison.Ordinal));
    }

    [UnixFact]
    public async Task Resolve_WhenXeLatexHangs_KillsItAndReportsTheTimeout()
    {
        using var workspace = new TempDirectoryScope();
        var missingLocalRoot = Path.Combine(workspace.RootPath, "missing-texlive");
        var hangingPathDir = workspace.CreateSubdirectory("hanging-path");
        var processIdFile = Path.Combine(workspace.RootPath, "pid");
        var hangingScript =
            $"""
            #!/bin/sh
            echo $$ > '{processIdFile}'
            exec /bin/sleep 60
            """;
        CreateXeLatexScriptCandidate(directory: hangingPathDir, scriptContents: hangingScript);

        using var environment = new LatexEnvironmentScope();
        environment.SetAutomaticDiscovery(
            texLiveRoot: missingLocalRoot,
            path: hangingPathDir);

        var timeout = TimeSpan.FromSeconds(2);
        var exception = Assert.Throws<LatexBinaryDirectoryResolutionException>(
            () => LatexBinaryDirectoryResolver.Resolve(
                commandLineDirectory: null,
                xelatexProbeTimeout: timeout));

        var candidate = Assert.Single(exception.SkippedCandidates);
        var expectedFailure = new XeLatexProbeFailure.TimedOut(timeout);
        Assert.Equal(expected: expectedFailure, actual: candidate.Failure);
        Assert.Contains(
            expectedSubstring: $"{hangingPathDir} (timed out after 2 s)",
            actualString: exception.Message,
            StringComparison.Ordinal);

        var processIdText = await File.ReadAllTextAsync(processIdFile);
        var processId = int.Parse(processIdText, CultureInfo.InvariantCulture);
        await AssertProcessExitsAsync(processId);
    }

    [UnixFact]
    public void Resolve_ProbesRepeatedDirectoriesOnce()
    {
        using var workspace = new TempDirectoryScope();
        var localRoot = workspace.CreateSubdirectory("texlive");
        var localBin = Path.Combine(localRoot, "bin", "x86_64-linux");
        var probeLog = Path.Combine(workspace.RootPath, "probes");
        var loggingScript =
            $"""
            #!/bin/sh
            echo probed >> '{probeLog}'
            exit 1
            """;
        CreateXeLatexScriptCandidate(directory: localBin, scriptContents: loggingScript);

        var repeatedPath = string.Join(
            separator: Path.PathSeparator,
            localBin,
            $"{localBin}/",
            localBin);
        using var environment = new LatexEnvironmentScope();
        environment.SetAutomaticDiscovery(
            texLiveRoot: localRoot,
            path: repeatedPath);

        var exception = Assert.Throws<LatexBinaryDirectoryResolutionException>(
            () => LatexBinaryDirectoryResolver.Resolve(commandLineDirectory: null));

        Assert.Single(exception.SkippedCandidates);
        Assert.Single(File.ReadAllLines(probeLog));
    }

    [Fact]
    public void Resolve_WhenNoCandidatesExist_ThrowsWithoutSkippedMessage()
    {
        using var workspace = new TempDirectoryScope();
        var missingLocalRoot = Path.Combine(workspace.RootPath, "missing-texlive");
        var emptyPathDir = workspace.CreateSubdirectory("empty-path");

        using var environment = new LatexEnvironmentScope();
        environment.SetAutomaticDiscovery(
            texLiveRoot: missingLocalRoot,
            path: emptyPathDir);

        var exception = Assert.Throws<LatexBinaryDirectoryResolutionException>(
            () => LatexBinaryDirectoryResolver.Resolve(commandLineDirectory: null));

        Assert.Equal(
            expected: "Could not find one directory containing both latexmk and xelatex. Run scripts/setup-latex.sh or specify --latex-bin-directory.",
            actual: exception.Message);
    }

    private static async Task AssertProcessExitsAsync(int processId)
    {
        using var timeoutSource = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var process = Process.GetProcessById(processId);
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (ArgumentException)
        {
            // GetProcessById reports an already exited process this way.
        }
    }

    private static LatexExecutablePaths CreateVersionCheckingCandidate(string directory)
    {
        const string script =
            """
            #!/bin/sh
            if [ "$1" = "--version" ]; then
              exit 0
            fi
            exit 1
            """;
        return CreateXeLatexScriptCandidate(directory: directory, scriptContents: script);
    }

    private static LatexExecutablePaths CreateScriptCandidate(string directory, int exitCode)
    {
        var script = $"#!/bin/sh\nexit {exitCode}\n";
        return CreateXeLatexScriptCandidate(directory: directory, scriptContents: script);
    }

    private static LatexExecutablePaths CreateUnstartableCandidate(string directory)
    {
        const string script = "#!/nonexistent/findjobhelper-interpreter\nexit 0\n";
        return CreateXeLatexScriptCandidate(directory: directory, scriptContents: script);
    }

    private static LatexExecutablePaths CreateXeLatexScriptCandidate(
        string directory,
        string scriptContents)
    {
        Directory.CreateDirectory(directory);
        var latexmk = Path.Combine(directory, "latexmk");
        var xelatex = Path.Combine(directory, "xelatex");
        File.WriteAllText(path: latexmk, contents: string.Empty);
        var normalizedContents = scriptContents.Replace(
            oldValue: "\r\n",
            newValue: "\n",
            StringComparison.Ordinal);
        File.WriteAllText(path: xelatex, contents: normalizedContents);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                xelatex,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return new(Latexmk: latexmk, XeLatex: xelatex);
    }

    private static string ExecutableName(string name)
    {
        if (OperatingSystem.IsWindows())
        {
            return $"{name}.exe";
        }

        return name;
    }

    private sealed class TempDirectoryScope : IDisposable
    {
        public TempDirectoryScope()
        {
            var tempRoot = Path.GetTempPath();
            var directoryName = $"fjh-latex-scope-{Guid.NewGuid():N}";
            RootPath = Path.Combine(tempRoot, directoryName);
            Directory.CreateDirectory(RootPath);
        }

        public string RootPath { get; }

        public string CreateSubdirectory(string name)
        {
            var path = Path.Combine(RootPath, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose() => Directory.Delete(RootPath, recursive: true);
    }

    private sealed class LatexEnvironmentScope : IDisposable
    {
        private readonly string? _originalLatexBinDirectory =
            Environment.GetEnvironmentVariable(LatexBinaryDirectoryResolver.EnvironmentVariable);
        private readonly string? _originalTeXLiveRoot =
            Environment.GetEnvironmentVariable(LatexBinaryDirectoryResolver.TeXLiveRootEnvironmentVariable);
        private readonly string? _originalPath =
            Environment.GetEnvironmentVariable("PATH");

        public void SetEnvironmentDirectory(string directory)
        {
            Environment.SetEnvironmentVariable(
                variable: LatexBinaryDirectoryResolver.EnvironmentVariable,
                value: directory);
        }

        public void SetAutomaticDiscovery(string texLiveRoot, string path)
        {
            Environment.SetEnvironmentVariable(
                variable: LatexBinaryDirectoryResolver.EnvironmentVariable,
                value: null);
            Environment.SetEnvironmentVariable(
                variable: LatexBinaryDirectoryResolver.TeXLiveRootEnvironmentVariable,
                value: texLiveRoot);
            Environment.SetEnvironmentVariable(
                variable: "PATH",
                value: path);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(
                variable: LatexBinaryDirectoryResolver.EnvironmentVariable,
                value: _originalLatexBinDirectory);
            Environment.SetEnvironmentVariable(
                variable: LatexBinaryDirectoryResolver.TeXLiveRootEnvironmentVariable,
                value: _originalTeXLiveRoot);
            Environment.SetEnvironmentVariable(
                variable: "PATH",
                value: _originalPath);
        }
    }

    private sealed class ExecutableDirectoryFixture : IDisposable
    {
        public ExecutableDirectoryFixture()
        {
            var tempRoot = Path.GetTempPath();
            var directoryName = $"fjh-latex-{Guid.NewGuid():N}";
            Directory = Path.Combine(tempRoot, directoryName);
            System.IO.Directory.CreateDirectory(Directory);
            Latexmk = Path.Combine(Directory, ExecutableName("latexmk"));
            XeLatex = Path.Combine(Directory, ExecutableName("xelatex"));
            File.WriteAllText(path: Latexmk, contents: string.Empty);
            File.WriteAllText(path: XeLatex, contents: string.Empty);
        }

        public string Directory { get; }
        public string Latexmk { get; }
        public string XeLatex { get; }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}

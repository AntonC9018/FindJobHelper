using System.Xml.Linq;
using FindJobHelper.Generation;

namespace FindJobHelper.Generation.Tests;

public sealed class LatexBinaryDirectoryResolverTests
{
    [Fact]
    public void CommandLineDirectorySuppliesBothExecutables()
    {
        using var fixture = new ExecutableDirectoryFixture();

        var result = LatexBinaryDirectoryResolver.Resolve(fixture.Directory);

        Assert.Equal(expected: "--latex-bin-directory", actual: result.SelectionSource);
        Assert.Equal(expected: Path.GetFullPath(fixture.Directory), actual: result.Directory);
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

            Assert.Contains(expectedSubstring: "both latexmk and xelatex", actualString: exception.Message, StringComparison.Ordinal);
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

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var solutionPath = Path.Combine(
                directory.FullName,
                "FindJobHelper.slnx");
            if (File.Exists(solutionPath))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    private static string ExecutableName(string name)
    {
        if (OperatingSystem.IsWindows())
        {
            return $"{name}.exe";
        }

        return name;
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

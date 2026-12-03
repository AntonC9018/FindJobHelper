using System.Runtime.CompilerServices;

internal static class RepositoryLatexTestEnvironment
{
    [ModuleInitializer]
#pragma warning disable CA2255 // Test assemblies intentionally configure their subprocess environment at load time.
    internal static void Configure()
#pragma warning restore CA2255
    {
        var repositoryRoot = FindRepositoryRoot();
        if (repositoryRoot is null)
        {
            return;
        }

        var texLiveRoot = Path.Combine(repositoryRoot, ".tools", "texlive", "2026");
        if (!Directory.Exists(texLiveRoot))
        {
            return;
        }

        var binRoot = Path.Combine(texLiveRoot, "bin");
        if (!Directory.Exists(binRoot))
        {
            throw IncompleteInstallation(repositoryRoot);
        }
        var platformDirectories = Directory.GetDirectories(binRoot);
        var matchingBinDirectories = platformDirectories
            .Where(IsLatexBinDirectory)
            .ToArray();
        if (matchingBinDirectories.Length != 1)
        {
            throw IncompleteInstallation(repositoryRoot);
        }
        var binDirectory = matchingBinDirectories[0];

        var fontconfigFile = Path.Combine(texLiveRoot, "findjobhelper-fontconfig.conf");
        if (!File.Exists(fontconfigFile))
        {
            throw IncompleteInstallation(repositoryRoot);
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        var updatedPath = binDirectory;
        if (!string.IsNullOrEmpty(path))
        {
            updatedPath = $"{binDirectory}{Path.PathSeparator}{path}";
        }
        Environment.SetEnvironmentVariable(variable: "PATH", value: updatedPath);
        Environment.SetEnvironmentVariable(variable: "FONTCONFIG_FILE", value: fontconfigFile);
    }

    private static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var setupScript = Path.Combine(directory.FullName, "scripts", "setup-tests.sh");
            if (File.Exists(setupScript))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        return null;
    }

    private static bool IsLatexBinDirectory(string directory)
    {
        return File.Exists(Path.Combine(directory, "latexmk"))
                && File.Exists(Path.Combine(directory, "xelatex"));
    }

    private static InvalidOperationException IncompleteInstallation(string repositoryRoot)
    {
        var setupScriptPath = Path.Combine(repositoryRoot, "scripts", "setup-tests.sh");
        return new IncompleteRepositoryLatexInstallationException(setupScriptPath);
    }

    private sealed class IncompleteRepositoryLatexInstallationException : InvalidOperationException
    {
        public IncompleteRepositoryLatexInstallationException(string setupScriptPath)
            : base(FormatMessage(setupScriptPath))
        {
            SetupScriptPath = setupScriptPath;
        }

        public string SetupScriptPath { get; }

        private static string FormatMessage(string setupScriptPath)
        {
            return $"The repository-local LaTeX installation is incomplete. Run {setupScriptPath} and retry.";
        }
    }
}

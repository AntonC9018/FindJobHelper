using CliWrap;
using CliWrap.Buffered;

namespace FindJobHelper.ExperienceProject;

/// <summary>
/// Builds an experience project class library with
/// <c>dotnet publish -c Release -o</c> (ADR 0001) and reports the DLL path
/// the existing experience database loader consumes. Publish (not a plain
/// build) is required: the isolated load context resolves the database's
/// dependencies next to the DLL, and only publish emits the full closure.
/// </summary>
public static class ExperienceProjectBuilder
{
    public static string GetOutputDllPath(string projectFile, string outputDirectory)
    {
        var projectName = Path.GetFileNameWithoutExtension(projectFile);
        var dllFileName = $"{projectName}.dll";
        return Path.Combine(outputDirectory, dllFileName);
    }

    public static async Task<string> BuildAsync(
        string projectFile,
        string outputDirectory,
        CancellationToken cancellationToken = default)
    {
        var fullProjectFile = Path.GetFullPath(projectFile);
        if (!File.Exists(fullProjectFile))
        {
            throw ExperienceProjectBuildException.ProjectNotFound(fullProjectFile);
        }

        Directory.CreateDirectory(outputDirectory);
        var command = Cli.Wrap("dotnet")
            .WithArguments(new[]
            {
                "publish",
                fullProjectFile,
                "-c",
                "Release",
                "-o",
                outputDirectory,
            })
            .WithValidation(CommandResultValidation.None);
        var result = await command.ExecuteBufferedAsync(cancellationToken);
        if (result.ExitCode != 0)
        {
            var errorOutput = SelectErrorOutput(
                standardOutput: result.StandardOutput,
                standardError: result.StandardError);
            throw ExperienceProjectBuildException.BuildFailed(
                projectFile: fullProjectFile,
                exitCode: result.ExitCode,
                errorOutput: errorOutput);
        }

        var dllPath = GetOutputDllPath(projectFile: fullProjectFile, outputDirectory: outputDirectory);
        if (!File.Exists(dllPath))
        {
            throw ExperienceProjectBuildException.MissingBuildOutput(
                projectFile: fullProjectFile,
                dllPath: dllPath);
        }

        return dllPath;
    }

    private static string SelectErrorOutput(string standardOutput, string standardError)
    {
        var errorOutput = string.IsNullOrWhiteSpace(standardError)
            ? standardOutput
            : standardError;
        var trimmed = errorOutput.TrimEnd();
        var characterBudget = 4000;
        if (trimmed.Length <= characterBudget)
        {
            return trimmed;
        }

        return trimmed[^characterBudget..];
    }
}

public sealed class ExperienceProjectBuildException : Exception
{
    public ExperienceProjectBuildException(
        string message,
        string? projectFile = null,
        int? exitCode = null,
        string? dllPath = null)
        : base(message)
    {
        ProjectFile = projectFile;
        ExitCode = exitCode;
        DllPath = dllPath;
    }

    public string? ProjectFile { get; }

    public int? ExitCode { get; }

    public string? DllPath { get; }

    internal static ExperienceProjectBuildException ProjectNotFound(string projectFile)
    {
        var message = $"Experience project was not found at '{projectFile}'.";
        return new ExperienceProjectBuildException(message: message, projectFile: projectFile);
    }

    internal static ExperienceProjectBuildException BuildFailed(
        string projectFile,
        int exitCode,
        string errorOutput)
    {
        var message =
            $"Building the experience project '{projectFile}' failed with exit code {exitCode}.{Environment.NewLine}{errorOutput}";
        return new ExperienceProjectBuildException(
            message: message,
            projectFile: projectFile,
            exitCode: exitCode);
    }

    internal static ExperienceProjectBuildException MissingBuildOutput(
        string projectFile,
        string dllPath)
    {
        var message =
            $"The build reported success but the experience database DLL was not found at '{dllPath}'.";
        return new ExperienceProjectBuildException(
            message: message,
            projectFile: projectFile,
            dllPath: dllPath);
    }
}

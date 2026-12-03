using FindJobHelper.ExperienceProject;

namespace FindJobHelper.ExperienceProject.Tests;

public sealed class ExperienceProjectBuilderTests
{
    [Fact]
    public void GetOutputDllPath_UsesProjectNameInsideOutputDirectory()
    {
        var dllPath = ExperienceProjectBuilder.GetOutputDllPath(
            projectFile: "/workspaces/ws/ExperienceDatabase/ExperienceDatabase.csproj",
            outputDirectory: "/workspaces/ws/build");

        Assert.Equal(
            expected: Path.Combine("/workspaces/ws/build", "ExperienceDatabase.dll"),
            actual: dllPath);
    }

    [Fact]
    public async Task BuildAsync_BuildsFixtureProject_AndReportsDllPath()
    {
        var root = CreateTempDirectory();
        var projectFile = await WriteFixtureProjectAsync(root);
        var outputDirectory = Path.Combine(root, "build");

        var dllPath = await ExperienceProjectBuilder.BuildAsync(
            projectFile: projectFile,
            outputDirectory: outputDirectory);

        Assert.True(File.Exists(dllPath));
        Assert.Equal(
            expected: ExperienceProjectBuilder.GetOutputDllPath(projectFile: projectFile, outputDirectory: outputDirectory),
            actual: dllPath);
    }

    [Fact]
    public async Task BuildAsync_ThrowsDescriptiveException_WhenProjectIsMissing()
    {
        var root = CreateTempDirectory();
        var projectFile = Path.Combine(root, "Missing.csproj");
        var outputDirectory = Path.Combine(root, "build");
        await Assert.ThrowsAsync<ExperienceProjectBuildException>(
            () => ExperienceProjectBuilder.BuildAsync(
                projectFile: projectFile,
                outputDirectory: outputDirectory));
    }

    private static async Task<string> WriteFixtureProjectAsync(string root)
    {
        var projectDirectory = Path.Combine(root, "FixtureProject");
        Directory.CreateDirectory(projectDirectory);
        var projectFile = Path.Combine(projectDirectory, "FixtureProject.csproj");
        await File.WriteAllTextAsync(
            path: projectFile,
            contents: """
            <Project Sdk="Microsoft.NET.Sdk">
                <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                </PropertyGroup>
            </Project>
            """);
        await File.WriteAllTextAsync(
            path: Path.Combine(projectDirectory, "Fixture.cs"),
            contents: "namespace FixtureProject; public static class Fixture { }");
        return projectFile;
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "experience-project-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}

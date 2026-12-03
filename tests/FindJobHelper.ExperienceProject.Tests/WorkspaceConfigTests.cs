using FindJobHelper.ExperienceProject;

namespace FindJobHelper.ExperienceProject.Tests;

public sealed class WorkspaceConfigTests
{
    [Fact]
    public void Find_ReturnsNearestAncestorConfigFile()
    {
        var root = CreateTempDirectory();
        var nested = Path.Combine(root, "data", "some-application");
        Directory.CreateDirectory(nested);
        var configPath = Path.Combine(root, WorkspaceConfig.FileName);
        File.WriteAllText(path: configPath, contents: "{ }");

        var found = WorkspaceConfig.Find(nested);

        Assert.Equal(expected: configPath, actual: found);
    }

    [Fact]
    public void Find_ReturnsNull_WhenNoAncestorHasConfig()
    {
        var root = CreateTempDirectory();
        var nested = Path.Combine(root, "deeply", "nested");
        Directory.CreateDirectory(nested);

        var found = WorkspaceConfig.Find(nested);

        Assert.Null(found);
    }

    [Fact]
    public void Load_ReadsExperienceProject_ThroughCommentsAndTrailingCommas()
    {
        var root = CreateTempDirectory();
        var configPath = Path.Combine(root, WorkspaceConfig.FileName);
        File.WriteAllText(path: configPath, contents: """
            {
                // The experience project the tools build and load.
                "experienceProject": "src/Provider/Provider.csproj",
                "note": "URLs keep their slashes: https://example.com/a//b",
            }
            """);

        var config = WorkspaceConfig.Load(configPath);

        var combinedProjectPath = Path.Combine(root, "src", "Provider", "Provider.csproj");
        var expectedProjectPath = Path.GetFullPath(combinedProjectPath);
        Assert.Equal(
            expected: expectedProjectPath,
            actual: config.ExperienceProjectPath);
        Assert.Equal(expected: configPath, actual: config.ConfigFilePath);
    }

    [Fact]
    public void Load_ReturnsNullProject_WhenKeyIsMissing()
    {
        var root = CreateTempDirectory();
        var configPath = Path.Combine(root, WorkspaceConfig.FileName);
        File.WriteAllText(path: configPath, contents: "{ }");

        var config = WorkspaceConfig.Load(configPath);

        Assert.Null(config.ExperienceProjectPath);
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

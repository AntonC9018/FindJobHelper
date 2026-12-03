using FindJobHelper.ExperienceProject;
using FindJobHelper.WebUi;
using Microsoft.Extensions.Logging.Abstractions;

namespace FindJobHelper.WebUi.Tests;

public sealed class DatabaseManagerTests : IDisposable
{
    private readonly string _workspaceRoot;

    public DatabaseManagerTests()
    {
        var tempRoot = Path.GetTempPath();
        var runId = Guid.NewGuid().ToString("N");
        _workspaceRoot = Path.Combine(tempRoot, $"webui-db-manager-{runId}");
        Directory.CreateDirectory(_workspaceRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_workspaceRoot))
        {
            Directory.Delete(path: _workspaceRoot, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task RebuildAsync_UpdatesActiveDatabasePathWhenProjectChanges()
    {
        var projectA = CreateMinimalLibraryProject("ProjectA");
        var projectB = CreateMinimalLibraryProject("ProjectB");
        var buildDir = Path.Combine(_workspaceRoot, "build");
        Directory.CreateDirectory(buildDir);
        var initialDll = Path.Combine(buildDir, "ProjectA.dll");
        await File.WriteAllBytesAsync(path: initialDll, bytes: [], cancellationToken: CancellationToken.None);

        WriteWorkspaceConfig(projectA);
        var options = new WebUiOptions
        {
            WorkspaceRoot = _workspaceRoot,
            DatabaseBuildOutputDir = buildDir,
        };
        using var manager = new DatabaseManager(options, NullLogger<DatabaseManager>.Instance);

        await manager.ResolveStartupAsync(CancellationToken.None);
        Assert.Equal(expected: initialDll, actual: options.DatabasePath);

        WriteWorkspaceConfig(projectB);
        await manager.RebuildAsync(CancellationToken.None);

        var expectedDll = Path.Combine(buildDir, "ProjectB.dll");
        Assert.Equal(expected: expectedDll, actual: options.DatabasePath);
        Assert.True(File.Exists(expectedDll));
    }

    [Fact]
    public async Task RebuildAsync_PreservesExplicitDatabasePathOverride()
    {
        var projectB = CreateMinimalLibraryProject("ProjectB");
        var buildDir = Path.Combine(_workspaceRoot, "build");
        var explicitDll = Path.Combine(_workspaceRoot, "explicit", "Custom.dll");
        WriteWorkspaceConfig(projectB);

        var options = new WebUiOptions
        {
            WorkspaceRoot = _workspaceRoot,
            DatabasePath = explicitDll,
            DatabaseBuildOutputDir = buildDir,
        };
        using var manager = new DatabaseManager(options, NullLogger<DatabaseManager>.Instance);

        await manager.RebuildAsync(CancellationToken.None);

        Assert.Equal(expected: explicitDll, actual: options.DatabasePath);
        var builtDll = Path.Combine(buildDir, "ProjectB.dll");
        Assert.True(File.Exists(builtDll));
    }

    private string CreateMinimalLibraryProject(string name)
    {
        var projectDir = Path.Combine(_workspaceRoot, name);
        Directory.CreateDirectory(projectDir);
        var csprojPath = Path.Combine(projectDir, $"{name}.csproj");
        const string csproj = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """;
        File.WriteAllText(path: csprojPath, contents: csproj);
        var sourcePath = Path.Combine(projectDir, "Marker.cs");
        File.WriteAllText(path: sourcePath, contents: $"public sealed class {name}Marker {{ }}");
        return csprojPath;
    }

    private void WriteWorkspaceConfig(string projectPath)
    {
        var relativePath = Path.GetRelativePath(relativeTo: _workspaceRoot, path: projectPath)
            .Replace(oldChar: '\\', newChar: '/');
        var configPath = Path.Combine(_workspaceRoot, WorkspaceConfig.FileName);
        var json = $$"""
            {
              "experienceProject": "{{relativePath}}"
            }
            """;
        File.WriteAllText(path: configPath, contents: json);
    }
}

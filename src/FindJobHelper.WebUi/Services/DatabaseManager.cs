using FindJobHelper.ExperienceProject;

namespace FindJobHelper.WebUi;

public sealed record DatabaseStatus(
    string Path,
    bool Exists,
    DateTimeOffset? LastWriteUtc,
    long SizeBytes);

public sealed class DatabaseConfigurationException : InvalidOperationException
{
    private DatabaseConfigurationException(string message, string? path = null)
        : base(message)
    {
        Path = path;
    }

    public string? Path { get; }

    internal static DatabaseConfigurationException MissingNoBuildDll(string dllPath)
    {
        var message =
            $"--no-build skips the experience project build, but the experience database DLL was not found at '{dllPath}'. Build the project first or drop --no-build.";
        return new DatabaseConfigurationException(message: message, path: dllPath);
    }

    internal static DatabaseConfigurationException ProjectNotFound(string projectFile)
    {
        var message = $"ExperienceDatabase project was not found at '{projectFile}'.";
        return new DatabaseConfigurationException(message: message, path: projectFile);
    }
}

/// <summary>
/// Resolves and rebuilds the workspace's experience database DLL through the
/// shared experience project builder (ADR 0001).
/// </summary>
public sealed class DatabaseManager : IDisposable
{
    private readonly SemaphoreSlim _publishGate = new(initialCount: 1, maxCount: 1);
    private readonly WebUiOptions _options;
    private readonly ILogger<DatabaseManager> _logger;
    private readonly bool _hasExplicitDatabasePath;

    public DatabaseManager(WebUiOptions options, ILogger<DatabaseManager> logger)
    {
        _options = options;
        _logger = logger;
        _hasExplicitDatabasePath = !string.IsNullOrWhiteSpace(options.DatabasePath);
    }

    public void Dispose()
    {
        _publishGate.Dispose();
        GC.SuppressFinalize(this);
    }

    public DatabaseStatus GetStatus()
    {
        var databasePath = _options.DatabasePathOrDefault;
        var fileInfo = new FileInfo(databasePath);
        DateTimeOffset? lastWriteUtc = fileInfo.Exists ? fileInfo.LastWriteTimeUtc : null;
        var sizeBytes = fileInfo.Exists ? fileInfo.Length : 0L;
        return new DatabaseStatus(
            Path: databasePath,
            Exists: fileInfo.Exists,
            LastWriteUtc: lastWriteUtc,
            SizeBytes: sizeBytes);
    }

    /// <summary>
    /// Resolves the workspace config and ensures the startup experience database
    /// DLL is built when needed (ADR 0001 and ADR 0003).
    /// </summary>
    public async Task ResolveStartupAsync(CancellationToken cancellationToken)
    {
        var workspaceConfig = TryLoadWorkspaceConfig();
        _options.WorkspaceConfigFilePath = workspaceConfig?.ConfigFilePath ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(_options.DatabasePath))
        {
            return;
        }

        var effectiveProject = ResolveConfiguredProjectFile(workspaceConfig);
        if (effectiveProject is null)
        {
            return;
        }

        var buildOutputDirectory = _options.DatabaseBuildOutputDirOrDefault;
        var dllPath = ExperienceProjectBuilder.GetOutputDllPath(
            projectFile: effectiveProject,
            outputDirectory: buildOutputDirectory);
        if (File.Exists(dllPath))
        {
            _options.DatabasePath = dllPath;
            return;
        }

        if (_options.NoBuild)
        {
            throw DatabaseConfigurationException.MissingNoBuildDll(dllPath);
        }

        _logger.LogInformation(
            "Building the experience project '{Project}' into '{OutputDir}'.",
            effectiveProject,
            buildOutputDirectory);
        await ExperienceProjectBuilder.BuildAsync(
            projectFile: effectiveProject,
            outputDirectory: buildOutputDirectory,
            cancellationToken: cancellationToken);
        _options.DatabasePath = dllPath;
        _logger.LogInformation("Experience database DLL resolved at '{DllPath}'.", dllPath);
    }

    public async Task<string> RebuildAsync(CancellationToken cancellationToken)
    {
        await _publishGate.WaitAsync(cancellationToken);
        try
        {
            var workspaceConfig = TryLoadWorkspaceConfig();
            if (workspaceConfig is not null)
            {
                _options.WorkspaceConfigFilePath = workspaceConfig.ConfigFilePath;
            }

            var projectFile = ResolveProjectFileForRebuild(workspaceConfig);
            var outputDir = _options.DatabaseBuildOutputDirOrDefault;
            var dllPath = await ExperienceProjectBuilder.BuildAsync(
                projectFile: projectFile,
                outputDirectory: outputDir,
                cancellationToken: cancellationToken);
            if (!_hasExplicitDatabasePath)
            {
                _options.DatabasePath = dllPath;
            }

            _logger.LogInformation(
                "Experience database rebuilt into '{OutputDir}'.",
                outputDir);
            return outputDir;
        }
        finally
        {
            _publishGate.Release();
        }
    }

    private WorkspaceConfig? TryLoadWorkspaceConfig()
    {
        var workspaceConfigFilePath = Path.Combine(_options.WorkspaceRoot, WorkspaceConfig.FileName);
        if (!File.Exists(workspaceConfigFilePath))
        {
            return null;
        }

        return WorkspaceConfig.Load(workspaceConfigFilePath);
    }

    private string? ResolveConfiguredProjectFile(WorkspaceConfig? workspaceConfig)
    {
        if (!string.IsNullOrWhiteSpace(_options.ExperienceProjectPath))
        {
            return Path.GetFullPath(
                path: _options.ExperienceProjectPath,
                basePath: _options.WorkspaceRoot);
        }

        return workspaceConfig?.ExperienceProjectPath;
    }

    private string ResolveProjectFileForRebuild(WorkspaceConfig? workspaceConfig)
    {
        var configuredProject = ResolveConfiguredProjectFile(workspaceConfig);
        if (configuredProject is not null)
        {
            return configuredProject;
        }

        var projectDir = _options.ExperienceDatabaseProjectDirOrDefault;
        var projectFile = Path.Combine(projectDir, "ExperienceDatabase.csproj");
        if (!File.Exists(projectFile))
        {
            throw DatabaseConfigurationException.ProjectNotFound(projectFile);
        }

        return projectFile;
    }
}

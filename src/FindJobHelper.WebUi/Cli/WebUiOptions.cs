namespace FindJobHelper.WebUi;

public sealed class WebUiOptions
{
    public const string SectionName = "WebUi";

    /// <summary>Root of the workspace holding <c>data/</c> and <c>ExperienceDatabase/</c>.</summary>
    public string WorkspaceRoot { get; set; } = Environment.CurrentDirectory;

    /// <summary>Compiled experience database DLL used by CV generation.</summary>
    public string DatabasePath { get; set; } = string.Empty;

    /// <summary>ExperienceDatabase project directory used for rebuilds.</summary>
    public string ExperienceDatabaseProjectDir { get; set; } = string.Empty;

    /// <summary>Publish output directory for rebuilds.</summary>
    public string DatabaseBuildOutputDir { get; set; } = string.Empty;

    /// <summary>SQLite job store file backing Refresh ingestion.</summary>
    public string JobsDbPath { get; set; } = string.Empty;

    /// <summary>Application folders root override; empty resolves to <c>data/</c> under the workspace root.</summary>
    public string ApplicationsRoot { get; set; } = string.Empty;

    /// <summary>Experience project csproj override; wins over <c>experienceProject</c> in workspace config.</summary>
    public string ExperienceProjectPath { get; set; } = string.Empty;

    /// <summary>Skip the startup build; an existing database DLL is required.</summary>
    public bool NoBuild { get; set; }

    /// <summary>Absolute path of the discovered workspace config file, set during startup.</summary>
    public string WorkspaceConfigFilePath { get; set; } = string.Empty;

    public string DatabasePathOrDefault
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DatabasePath))
            {
                return Path.Combine(WorkspaceRoot, "build", "ExperienceDatabase.dll");
            }

            return DatabasePath;
        }
    }

    public string ExperienceDatabaseProjectDirOrDefault
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ExperienceDatabaseProjectDir))
            {
                return Path.Combine(WorkspaceRoot, "ExperienceDatabase");
            }

            return ExperienceDatabaseProjectDir;
        }
    }

    public string DatabaseBuildOutputDirOrDefault
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DatabaseBuildOutputDir))
            {
                return Path.Combine(WorkspaceRoot, "build");
            }

            return DatabaseBuildOutputDir;
        }
    }

    public string JobsDbPathOrDefault
    {
        get
        {
            if (string.IsNullOrWhiteSpace(JobsDbPath))
            {
                return Path.Combine(WorkspaceRoot, "data", "jobs.db");
            }

            return JobsDbPath;
        }
    }
}

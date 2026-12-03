using FindJobHelper.WebUi;

namespace FindJobHelper.WebUi.Tests;

public sealed class WebUiArgumentParserTests
{
    [Fact]
    public void Parse_RecognizesNoBuildEvenAsLastArgument()
    {
        var options = WebUiArgumentParser.Parse(
            ["--workspace", "workspace-dir", "--no-build"]);

        Assert.True(options.NoBuild);
        var expectedWorkspace = Path.GetFullPath("workspace-dir");
        Assert.Equal(expected: expectedWorkspace, actual: options.WorkspaceRoot);
    }

    [Fact]
    public void Parse_DoesNotTreatOptionValueAsSubsequentFlag()
    {
        var options = WebUiArgumentParser.Parse(
            ["--applications-root", "--no-build"]);

        Assert.False(options.NoBuild);
        Assert.Equal(expected: "--no-build", actual: options.ApplicationsRoot);
    }

    [Fact]
    public void Parse_ParsesAllSupportedFlags()
    {
        var options = WebUiArgumentParser.Parse(
            [
                "--workspace", "ws",
                "--database", "db/app.dll",
                "--experience-database-project", "exp",
                "--experience-project", "exp/ExperienceDatabase.csproj",
                "--jobs-db", "data/jobs.db",
                "--applications-root", "apps",
                "--no-build",
            ]);

        Assert.Equal(expected: Path.GetFullPath("ws"), actual: options.WorkspaceRoot);
        Assert.Equal(expected: Path.GetFullPath("db/app.dll"), actual: options.DatabasePath);
        Assert.Equal(expected: Path.GetFullPath("exp"), actual: options.ExperienceDatabaseProjectDir);
        Assert.Equal(expected: "exp/ExperienceDatabase.csproj", actual: options.ExperienceProjectPath);
        Assert.Equal(expected: Path.GetFullPath("data/jobs.db"), actual: options.JobsDbPath);
        Assert.Equal(expected: "apps", actual: options.ApplicationsRoot);
        Assert.True(options.NoBuild);
    }
}

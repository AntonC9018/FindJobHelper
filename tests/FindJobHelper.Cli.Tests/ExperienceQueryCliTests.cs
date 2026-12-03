using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ProviderFixtures.SyntheticProvider;

namespace MainCli.Tests;

public sealed class ExperienceQueryCliTests
{
    [Fact]
    public async Task Query_DefaultsToIncludeRelatedTagsAndSupportsJsonOutput()
    {
        var result = await RunCliAsync(
            "query",
            "--tag",
            ".NET",
            "--format",
            "json");

        Assert.Equal(expected: 0, actual: result.ExitCode);
        using var document = JsonDocument.Parse(result.StandardOutput);
        var root = document.RootElement;
        var includeRelatedTags = root
            .GetProperty("includeRelatedTags")
            .GetBoolean();
        Assert.True(includeRelatedTags);
        var totalMatching = root
            .GetProperty("totalMatchingExperiences")
            .GetInt32();
        Assert.Equal(expected: 4, actual: totalMatching);
        var expandedTags = root.GetProperty("expandedTags");
        Assert.Equal(expected: 3, actual: expandedTags.GetArrayLength());
    }

    [Fact]
    public async Task Query_IncludeRelatedTagsFalse_ExcludesRelatedMatches()
    {
        var result = await RunCliAsync(
            "query",
            "--tag",
            ".NET",
            "--include-related-tags",
            "false",
            "--format",
            "json");

        Assert.Equal(expected: 0, actual: result.ExitCode);
        using var document = JsonDocument.Parse(result.StandardOutput);
        var root = document.RootElement;
        var includeRelatedTags = root
            .GetProperty("includeRelatedTags")
            .GetBoolean();
        Assert.False(includeRelatedTags);
        var totalMatching = root
            .GetProperty("totalMatchingExperiences")
            .GetInt32();
        Assert.Equal(expected: 2, actual: totalMatching);
    }

    [Fact]
    public async Task Query_TextAndTypeFilters_ReturnMatchingTextOutput()
    {
        var result = await RunCliAsync(
            "query",
            "--text",
            "fictional public sample",
            "--type",
            "project");

        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Contains(
            expectedSubstring: "Example Portfolio Project",
            actualString: result.StandardOutput,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            expectedSubstring: "Example Software Engineer",
            actualString: result.StandardOutput,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_UnknownTag_ReturnsValidationErrorExitCode()
    {
        var result = await RunCliAsync(
            "query",
            "--tag",
            "DoesNotExist");

        Assert.Equal(expected: 2, actual: result.ExitCode);
        Assert.Contains(
            expectedSubstring: "Query error:",
            actualString: result.StandardError,
            StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "DoesNotExist",
            actualString: result.StandardError,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_UndefinedNumericType_ReturnsParseErrorExitCode()
    {
        var result = await RunCliAsync(
            "query",
            "--type",
            "999");

        Assert.Equal(expected: 1, actual: result.ExitCode);
        Assert.Contains(
            expectedSubstring: "999",
            actualString: result.StandardError,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_TextOutput_StripsTerminalEscapeSequences()
    {
        var result = await RunCliAsync(
            "query",
            "--text",
            "\u001b[31mdefinitely-not-found\u001b[0m");

        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.DoesNotContain(
            expectedSubstring: "\u001b",
            actualString: result.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "definitely-not-found",
            actualString: result.StandardOutput,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trace_InvalidLatexBinDirectory_ReturnsValidationErrorExitCode()
    {
        var tempRoot = Path.GetTempPath();
        var missingDirName = $"missing-latex-{Guid.NewGuid():N}";
        var missingDir = Path.Combine(tempRoot, missingDirName);
        var result = await RunCliAsync(
            "trace",
            "--config",
            FixturePath,
            "--latex-bin-directory",
            missingDir);

        Assert.Equal(expected: 2, actual: result.ExitCode);
        Assert.Contains(
            expectedSubstring: "Configuration error:",
            actualString: result.StandardError,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trace_SkipLayout_OutputsTextAndFilteredJsonTrace()
    {
        var textResult = await RunCliAsync(
            "trace",
            "--config",
            FixturePath,
            "--skip-layout");

        Assert.Equal(expected: 0, actual: textResult.ExitCode);
        Assert.Contains(
            expectedSubstring: "Selection trace — layout: skipped",
            actualString: textResult.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "NonPositiveMmrScore",
            actualString: textResult.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "SectionBudgetExhausted",
            actualString: textResult.StandardOutput,
            StringComparison.Ordinal);

        var jsonResult = await RunCliAsync(
            "trace",
            "--config",
            FixturePath,
            "--skip-layout",
            "--experience",
            "Portfolio",
            "--only-excluded",
            "--format",
            "json");

        Assert.Equal(expected: 0, actual: jsonResult.ExitCode);
        using var document = JsonDocument.Parse(jsonResult.StandardOutput);
        var root = document.RootElement;
        var layoutEvaluated = root
            .GetProperty("layoutEvaluated")
            .GetBoolean();
        Assert.False(layoutEvaluated);
        var experiences = root.GetProperty("experiences");
        Assert.Equal(expected: 1, actual: experiences.GetArrayLength());
        var portfolio = experiences[0];
        var portfolioTitle = portfolio
            .GetProperty("title")
            .GetString();
        Assert.Equal(expected: "Example Portfolio Project", actual: portfolioTitle);
        var item = portfolio.GetProperty("items")[0];
        var outcome = item
            .GetProperty("outcome")
            .GetString();
        Assert.Equal(expected: "nonPositiveMmrScore", actual: outcome);
    }

    private static async Task<ProcessResult> RunCliAsync(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        startInfo.ArgumentList.Add(typeof(CvGenerationCommand).Assembly.Location);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.ArgumentList.Add("--experience-database");
        startInfo.ArgumentList.Add(typeof(ExperienceDatabaseProvider).Assembly.Location);

        using var process = Process.Start(startInfo);
        Assert.NotNull(process);
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        return new ProcessResult(
            ExitCode: process.ExitCode,
            StandardOutput: await standardOutput,
            StandardError: await standardError);
    }

    private static string FixturePath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "cli-e2e-config.json");
        }
    }

    private sealed record ProcessResult(
        int ExitCode,
        string StandardOutput,
        string StandardError);
}

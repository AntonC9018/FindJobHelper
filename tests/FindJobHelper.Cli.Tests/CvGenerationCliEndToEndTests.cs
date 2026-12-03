using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using FindJobHelper.ExperienceProject;
using ProviderFixtures.SyntheticProvider;

namespace MainCli.Tests;

public sealed class CvGenerationCliEndToEndTests
{
    [Fact]
    public async Task Generate_RequiresConfiguration()
    {
        var result = await RunCliAsync();

        Assert.Equal(expected: 2, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "config is required", actualString: result.StandardError);
        Assert.DoesNotContain(expectedSubstring: "output-directory is required", actualString: result.StandardError);
    }

    [Fact]
    public async Task Generate_RequiresExperienceDatabase()
    {
        var result = await RunCliWithoutExperienceDatabaseAsync(
            "--config",
            FixturePath,
            "--debug");

        Assert.Equal(expected: 2, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "No experience database was specified", actualString: result.StandardError);
        Assert.Contains(expectedSubstring: "--experience-database", actualString: result.StandardError);
        Assert.Contains(expectedSubstring: "--experience-project", actualString: result.StandardError);
        Assert.Contains(expectedSubstring: WorkspaceConfig.FileName, actualString: result.StandardError);
    }

    [Fact]
    public async Task ExampleConfig_DoesNotRequireExperienceDatabase()
    {
        var result = await RunCliWithoutExperienceDatabaseAsync("example-config");

        AssertSuccessful(result);
        Assert.Contains(expectedSubstring: "requiredTags", actualString: result.StandardOutput);
    }

    [Fact]
    public async Task ExampleConfig_MasterPrintsMinimalConfiguration()
    {
        var result = await RunCliWithoutExperienceDatabaseAsync(
            "example-config",
            "--master");

        AssertSuccessful(result);
        Assert.Contains(expectedSubstring: "sectionOrder", actualString: result.StandardOutput);
        Assert.DoesNotContain(expectedSubstring: "requiredTags", actualString: result.StandardOutput);
        Assert.DoesNotContain(expectedSubstring: "selection", actualString: result.StandardOutput);
        Assert.DoesNotContain(expectedSubstring: "pageCount", actualString: result.StandardOutput);
    }

    [Fact]
    public async Task ListTags_LoadsSyntheticProviderDll()
    {
        var result = await RunCliAsync("list-tags");

        AssertSuccessful(result);
        Assert.Contains(expectedSubstring: ".NET", actualString: result.StandardOutput);
        Assert.Contains(expectedSubstring: "Testing", actualString: result.StandardOutput);
    }

    [Fact]
    public async Task ProviderFailure_DoesNotCreateOutputDirectory()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-provider-failure-");
        var missingDll = CreateTempFilePath(
            prefix: "missing-provider-",
            extension: ".dll");

        var result = await RunCliAsync(
            "--config",
            FixturePath,
            "--experience-database",
            missingDll,
            "--output-directory",
            outputDirectory,
            "--debug");

        Assert.Equal(expected: 2, actual: result.ExitCode);
        Assert.Contains(expectedSubstring: "Experience database error:", actualString: result.StandardError);
        Assert.False(Directory.Exists(outputDirectory));
    }

    [Fact]
    public async Task NewConfig_WritesExampleConfigToOutputDirectory()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-new-config-");
        try
        {
            var result = await RunCliAsync(
                "new-config",
                "--output-directory",
                outputDirectory);

            AssertSuccessful(result);
            var outputPath = Path.Combine(outputDirectory, "config.json");
            Assert.True(File.Exists(outputPath));
            Assert.Equal(
                expected: await File.ReadAllTextAsync(Path.Combine(
                    AppContext.BaseDirectory,
                    "data",
                    "cv-selection.example.json")),
                actual: await File.ReadAllTextAsync(outputPath));
            Assert.Contains(expectedSubstring: $"Created '{outputPath}'.", actualString: result.StandardOutput);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task NewConfig_MasterWritesMinimalExampleConfig()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-new-master-config-");
        try
        {
            var result = await RunCliWithoutExperienceDatabaseAsync(
                "new-config",
                "--master",
                "--output-directory",
                outputDirectory);

            AssertSuccessful(result);
            var outputPath = Path.Combine(outputDirectory, "config.json");
            Assert.True(File.Exists(outputPath));
            Assert.Equal(
                expected: await File.ReadAllTextAsync(Path.Combine(
                    AppContext.BaseDirectory,
                    "data",
                    "master-cv.example.json")),
                actual: await File.ReadAllTextAsync(outputPath));
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task NewConfig_DoesNotOverwriteExistingConfig()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-new-config-");
        Directory.CreateDirectory(outputDirectory);
        var outputPath = Path.Combine(outputDirectory, "config.json");
        const string existingContent = "existing configuration";
        await File.WriteAllTextAsync(path: outputPath, contents: existingContent);

        try
        {
            var result = await RunCliAsync(
                "new-config",
                "--output-directory",
                outputDirectory);

            Assert.NotEqual(expected: 0, actual: result.ExitCode);
            Assert.Contains(
                expectedSubstring: $"Cannot create '{outputPath}': the file already exists.",
                actualString: result.StandardError);
            Assert.Equal(expected: existingContent, actual: await File.ReadAllTextAsync(outputPath));
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Theory]
    [InlineData("tex")]
    [InlineData("md")]
    public async Task Generate_DebugOverridesRequestedFormatAndPublishesBothMarkdownVariants(
        string requestedOutputFormat)
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-e2e-");
        try
        {
            var result = await RunCliAsync(
                "--config",
                FixturePath,
                "--output-directory",
                outputDirectory,
                "--output-format",
                requestedOutputFormat,
                "--debug");

            AssertSuccessful(result);
            ExpectedProgressTransition[] expectedTransitions =
            [
                new(0, "Computing heights"),
                new(33, "Matching experiences"),
                new(67, "Creating Markdown files"),
                new(100, "Creating Markdown files"),
            ];
            AssertProgressModuleTransitions(
                result.StandardOutput,
                expectedTransitions);
            Assert.DoesNotContain(
                expectedSubstring: "Creating TeX file",
                actualString: result.StandardOutput,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                expectedSubstring: "Rendering PDF",
                actualString: result.StandardOutput,
                StringComparison.Ordinal);
            Assert.Contains(
                expectedSubstring: "Progress: 100% — Creating Markdown files",
                actualString: result.StandardOutput,
                StringComparison.Ordinal);
            Assert.DoesNotContain('\u001b', result.StandardOutput);

            var files = GetFileNames(outputDirectory);
            Assert.Equal(expected: 2, actual: files.Length);
            Assert.Contains("ExampleAlex.md", files);
            Assert.Contains("ExampleAlex-debug.md", files);
            Assert.DoesNotContain("ExampleAlex.pdf", files);
            Assert.DoesNotContain(
                files,
                file => file is "main.tex" or "log-stdout.txt" or "log-stderr.txt");

            var cleanMarkdownPath = Path.Combine(outputDirectory, "ExampleAlex.md");
            var debugMarkdownPath = Path.Combine(outputDirectory, "ExampleAlex-debug.md");
            var cleanMarkdown = await ReadAndAssertMarkdownEncodingAsync(cleanMarkdownPath);
            var debugMarkdown = await ReadAndAssertMarkdownEncodingAsync(debugMarkdownPath);

            foreach (var markdown in new[] { cleanMarkdown, debugMarkdown })
            {
                Assert.StartsWith(expectedStartString: "# Alex Example\n", actualString: markdown, StringComparison.Ordinal);
                Assert.Contains(expectedSubstring: "**Skills:** E2E Skill", actualString: markdown, StringComparison.Ordinal);
                Assert.Contains(
                    expectedSubstring: "**Technologies:** E2E JSON Configuration",
                    actualString: markdown,
                    StringComparison.Ordinal);
                Assert.Contains(expectedSubstring: "## Work Experience", actualString: markdown, StringComparison.Ordinal);
                Assert.Contains(
                    expectedSubstring: "**Phone:** 202\\*\\*\\*\\*\\*\\*\\*\\*\\*",
                    actualString: markdown,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    expectedSubstring: "202\\-555\\-0100",
                    actualString: markdown,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(expectedSubstring: @"\begin{document}", actualString: markdown, StringComparison.Ordinal);
                Assert.DoesNotContain(expectedSubstring: @"\cvevent", actualString: markdown, StringComparison.Ordinal);
            }

            Assert.DoesNotContain(expectedSubstring: "<details>", actualString: cleanMarkdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "MMR terms:", actualString: cleanMarkdown, StringComparison.Ordinal);
            Assert.Contains(
                expectedSubstring: "<details>\n<summary>Diagnostics</summary>\n\n```text\nrank:",
                actualString: debugMarkdown,
                StringComparison.Ordinal);
            Assert.Contains(
                expectedSubstring: "- <details>\n  <summary>Diagnostics</summary>\n\n  ```text\n  rank:",
                actualString: debugMarkdown,
                StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "[configured:", actualString: debugMarkdown, StringComparison.Ordinal);

            var cleanMessageIndex = result.StandardOutput.IndexOf(
                $"Generated '{cleanMarkdownPath}'.",
                StringComparison.Ordinal);
            var debugMessageIndex = result.StandardOutput.IndexOf(
                $"Generated '{debugMarkdownPath}'.",
                StringComparison.Ordinal);
            Assert.True(cleanMessageIndex >= 0);
            Assert.True(debugMessageIndex > cleanMessageIndex);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task MasterCv_DebugIncludesEveryExperienceWithoutMeasurementOrMatching()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-master-e2e-");
        try
        {
            var result = await RunCliAsync(
                "master-cv",
                "--config",
                MasterFixturePath,
                "--output-directory",
                outputDirectory,
                "--debug");

            AssertSuccessful(result);
            ExpectedProgressTransition[] expectedTransitions =
            [
                new(0, "Creating Markdown files"),
                new(100, "Creating Markdown files"),
            ];
            AssertProgressModuleTransitions(
                result.StandardOutput,
                expectedTransitions);
            Assert.DoesNotContain(expectedSubstring: "Computing heights", actualString: result.StandardOutput);
            Assert.DoesNotContain(expectedSubstring: "Matching experiences", actualString: result.StandardOutput);

            var files = GetFileNames(outputDirectory);
            Assert.Equal(
                expected: new[] { "ExampleAlexMasterResume-debug.md", "ExampleAlexMasterResume.md" },
                actual: files);
            var markdown = await ReadAndAssertMarkdownEncodingAsync(
                Path.Combine(outputDirectory, "ExampleAlexMasterResume.md"));
            Assert.StartsWith(
                expectedStartString: "# Alex Example\n\nExample Software Engineer\n",
                actualString: markdown,
                StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "Master Resume", actualString: markdown, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "Example Software Engineer", actualString: markdown, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "Example Documentation Engineer", actualString: markdown, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "Example Portfolio Project", actualString: markdown, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "Example Computer Science Degree", actualString: markdown, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "Built a fictional \\.NET service", actualString: markdown, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "Added deterministic automated tests", actualString: markdown, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Generate_MarkdownPublishesOnlyCleanMarkdownWithUnblurredContactData()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-clean-markdown-e2e-");
        try
        {
            var result = await RunCliAsync(
                "--config",
                FixturePath,
                "--output-directory",
                outputDirectory,
                "--output-format",
                "mD");

            AssertSuccessful(result);
            ExpectedProgressTransition[] expectedTransitions =
            [
                new(0, "Computing heights"),
                new(33, "Matching experiences"),
                new(67, "Creating Markdown files"),
                new(100, "Creating Markdown files"),
            ];
            AssertProgressModuleTransitions(
                result.StandardOutput,
                expectedTransitions);

            var markdownFile = Assert.Single(GetFileNames(outputDirectory));
            Assert.Equal(expected: "ExampleAlex.md", actual: markdownFile);
            var markdown = await ReadAndAssertMarkdownEncodingAsync(
                Path.Combine(outputDirectory, markdownFile));

            Assert.StartsWith(expectedStartString: "# Alex Example\n", actualString: markdown, StringComparison.Ordinal);
            Assert.Contains(
                expectedSubstring: "**Phone:** 202\\-555\\-0100",
                actualString: markdown,
                StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "**Skills:** E2E Skill", actualString: markdown, StringComparison.Ordinal);
            var gitHubIndex = markdown.IndexOf("**GitHub:**", StringComparison.Ordinal);
            var linkedInIndex = markdown.IndexOf("**LinkedIn:**", StringComparison.Ordinal);
            var youTubeIndex = markdown.IndexOf("**YouTube:**", StringComparison.Ordinal);
            var portfolioIndex = markdown.IndexOf("**Portfolio:**", StringComparison.Ordinal);
            Assert.True(gitHubIndex >= 0);
            Assert.True(linkedInIndex > gitHubIndex);
            Assert.True(youTubeIndex > linkedInIndex);
            Assert.True(portfolioIndex > youTubeIndex);
            Assert.Contains(expectedSubstring: "## Work Experience", actualString: markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "<details>", actualString: markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "raw:", actualString: markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "coverage:", actualString: markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "matches:", actualString: markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "MMR terms:", actualString: markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: @"\begin{document}", actualString: markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: @"\cvevent", actualString: markdown, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Generate_ConfigProfessionAndCustomHeaderOrderOverrideDefaults()
    {
        var rootDirectory = CreateTempDirectoryPath("FindJobHelper-header-e2e-");
        Directory.CreateDirectory(rootDirectory);
        var configPath = Path.Combine(rootDirectory, "config.json");
        var outputDirectory = Path.Combine(rootDirectory, "output");
        try
        {
            var fixtureContent = await File.ReadAllTextAsync(FixturePath);
            var config = TestJsonTree.Parse(fixtureContent)
                .Set("profession", "Config Profession")
                .SetJson(path: "header.links.order", json: """["linkedin", "GITHUB"]""")
                .ToJsonString();
            await File.WriteAllTextAsync(path: configPath, contents: config);

            var result = await RunCliAsync(
                "--config",
                configPath,
                "--output-directory",
                outputDirectory,
                "--output-format",
                "md");

            AssertSuccessful(result);
            var markdownPath = Path.Combine(outputDirectory, "ExampleAlex.md");
            var markdown = await ReadAndAssertMarkdownEncodingAsync(markdownPath);
            Assert.Contains(expectedSubstring: "\nConfig Profession\n", actualString: markdown, StringComparison.Ordinal);
            var linkedInIndex = markdown.IndexOf("**LinkedIn:**", StringComparison.Ordinal);
            var gitHubIndex = markdown.IndexOf("**GitHub:**", StringComparison.Ordinal);
            Assert.True(linkedInIndex >= 0);
            Assert.True(gitHubIndex > linkedInIndex);
            Assert.DoesNotContain(expectedSubstring: "**YouTube:**", actualString: markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedSubstring: "**Portfolio:**", actualString: markdown, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Generate_CustomHeaderOrderReportsEveryMissingValue()
    {
        var rootDirectory = CreateTempDirectoryPath("FindJobHelper-missing-header-e2e-");
        Directory.CreateDirectory(rootDirectory);
        var configPath = Path.Combine(rootDirectory, "config.json");
        var outputDirectory = Path.Combine(rootDirectory, "output");
        try
        {
            var fixtureContent = await File.ReadAllTextAsync(FixturePath);
            var config = TestJsonTree.Parse(fixtureContent)
                .SetJson(path: "header.links.order", json: """["YouTube", "Portfolio"]""")
                .ToJsonString();
            await File.WriteAllTextAsync(path: configPath, contents: config);
            var environment = new Dictionary<string, string?>
            {
                ["PersonalInfo__YouTube"] = null,
                ["PersonalInfo__Portfolio"] = null,
            };

            var result = await RunCliWithEnvironmentAsync(
                environment,
                "--config",
                configPath,
                "--output-directory",
                outputDirectory,
                "--output-format",
                "md");

            Assert.Equal(expected: 2, actual: result.ExitCode);
            Assert.Contains(expectedSubstring: "Header link 'YouTube' is required", actualString: result.StandardError);
            Assert.Contains(expectedSubstring: "Header link 'Portfolio' is required", actualString: result.StandardError);
        }
        finally
        {
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Generate_UnsupportedOutputFormatFailsBeforePublishingArtifacts()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-invalid-format-e2e-");
        Directory.CreateDirectory(outputDirectory);
        var unrelatedFile = Path.Combine(outputDirectory, "keep.txt");
        await File.WriteAllTextAsync(path: unrelatedFile, contents: "keep");
        try
        {
            var result = await RunCliAsync(
                "--config",
                FixturePath,
                "--output-directory",
                outputDirectory,
                "--output-format",
                "html",
                "--debug");

            Assert.NotEqual(expected: 0, actual: result.ExitCode);
            Assert.Contains(
                expectedSubstring: "'html' is not a valid CvOutputFormat",
                actualString: result.StandardOutput,
                StringComparison.Ordinal);
            Assert.Equal(expected: new[] { "keep.txt" }, actual: GetFileNames(outputDirectory));
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Generate_ExplicitTexPublishesOnlyPdf()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-explicit-tex-e2e-");
        try
        {
            var result = await RunCliAsync(
                "--config",
                FixturePath,
                "--output-directory",
                outputDirectory,
                "--output-format",
                "TeX");

            AssertSuccessful(result);
            ExpectedProgressTransition[] expectedTransitions =
            [
                new(0, "Computing heights"),
                new(25, "Matching experiences"),
                new(50, "Creating TeX file"),
                new(75, "Rendering PDF"),
                new(100, "Rendering PDF"),
            ];
            AssertProgressModuleTransitions(
                result.StandardOutput,
                expectedTransitions);
            Assert.DoesNotContain(
                expectedSubstring: "Creating Markdown files",
                actualString: result.StandardOutput,
                StringComparison.Ordinal);
            Assert.Contains(
                expectedSubstring: "Progress: 100% — Rendering PDF",
                actualString: result.StandardOutput,
                StringComparison.Ordinal);

            var pdfFile = Assert.Single(GetFileNames(outputDirectory));
            Assert.Equal(expected: "ExampleAlex.pdf", actual: pdfFile);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Generate_FullSelectionFixturePublishesPdf()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-multipage-e2e-");
        try
        {
            var result = await RunCliAsync(
                "--config",
                MultiPageFixturePath,
                "--output-directory",
                outputDirectory);

            Assert.True(
                result.ExitCode == 0,
                $"CLI exited with {result.ExitCode}.{Environment.NewLine}stdout:{Environment.NewLine}{result.StandardOutput}{Environment.NewLine}stderr:{Environment.NewLine}{result.StandardError}");
            var pdfPath = Path.Combine(outputDirectory, "ExampleAlex.pdf");
            Assert.True(File.Exists(pdfPath));
            Assert.Single(Directory.GetFiles(outputDirectory));
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Generate_ExplicitLayoutFixturePublishesPdf()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-explicit-e2e-");
        try
        {
            var result = await RunCliAsync(
                "--config",
                ExplicitFixturePath,
                "--output-directory",
                outputDirectory);

            Assert.True(
                result.ExitCode == 0,
                $"CLI exited with {result.ExitCode}.{Environment.NewLine}stdout:{Environment.NewLine}{result.StandardOutput}{Environment.NewLine}stderr:{Environment.NewLine}{result.StandardError}");
            var pdfPath = Path.Combine(outputDirectory, "ExampleAlex.pdf");
            Assert.True(File.Exists(pdfPath));
            Assert.Single(Directory.GetFiles(outputDirectory));
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Generate_NoMinimumScoreLimitPublishesPdf()
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-entry-19-e2e-");
        try
        {
            var result = await RunCliAsync(
                "--config",
                Entry19FixturePath,
                "--output-directory",
                outputDirectory);

            Assert.True(
                result.ExitCode == 0,
                $"CLI exited with {result.ExitCode}.{Environment.NewLine}stdout:{Environment.NewLine}{result.StandardOutput}{Environment.NewLine}stderr:{Environment.NewLine}{result.StandardError}");
            var pdfPath = Path.Combine(outputDirectory, "ExampleAlex.pdf");
            Assert.True(File.Exists(pdfPath));
            Assert.Single(Directory.GetFiles(outputDirectory));
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("md", false)]
    [InlineData("tex", true)]
    [InlineData("md", true)]
    public async Task Generate_MarkdownPathsRetainUnattainableExactPageCountValidation(
        string requestedOutputFormat,
        bool debug)
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-unattainable-e2e-");
        try
        {
            var arguments = new List<string>
            {
                "--config",
                UnattainableFixturePath,
                "--output-directory",
                outputDirectory,
                "--output-format",
                requestedOutputFormat,
            };
            if (debug)
            {
                arguments.Add("--debug");
            }

            var result = await RunCliAsync([.. arguments]);

            Assert.NotEqual(expected: 0, actual: result.ExitCode);
            Assert.Contains(expectedSubstring: "Configured pageCount 2", actualString: result.StandardError, StringComparison.Ordinal);
            if (Directory.Exists(outputDirectory))
            {
                Assert.Empty(Directory.GetFiles(outputDirectory));
            }
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("md", false)]
    [InlineData("tex", true)]
    [InlineData("md", true)]
    public async Task Generate_UnderfilledExplicitLayoutFailsWithoutPublishingArtifacts(
        string? requestedOutputFormat,
        bool debug)
    {
        var outputDirectory = CreateTempDirectoryPath("FindJobHelper-explicit-underfill-");
        var configPath = CreateTempFilePath(
            prefix: "FindJobHelper-explicit-underfill-",
            extension: ".json");
        try
        {
            var configuration = JsonNode.Parse(await File.ReadAllTextAsync(FixturePath))!
                .AsObject();
            configuration.Remove("limitToOnePage");
            configuration.Remove("pageCount");
            configuration["sectionOrder"] = JsonNode.Parse(
                """[{ "pages": "1-10", "sections": ["WorkExperience"] }]""");
            await File.WriteAllTextAsync(path: configPath, contents: configuration.ToJsonString());

            var arguments = new List<string>
            {
                "--config",
                configPath,
                "--output-directory",
                outputDirectory,
            };
            if (requestedOutputFormat is not null)
            {
                arguments.Add("--output-format");
                arguments.Add(requestedOutputFormat);
            }
            if (debug)
            {
                arguments.Add("--debug");
            }

            var result = await RunCliAsync([.. arguments]);

            Assert.NotEqual(expected: 0, actual: result.ExitCode);
            Assert.Contains(
                expectedSubstring: "Explicit layout block 1-10",
                actualString: result.StandardError,
                StringComparison.Ordinal);
            Assert.Contains(
                expectedSubstring: "naturally occupies",
                actualString: result.StandardError,
                StringComparison.Ordinal);
            if (Directory.Exists(outputDirectory))
            {
                Assert.Empty(Directory.GetFiles(outputDirectory));
            }
        }
        finally
        {
            File.Delete(configPath);
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    private static void AssertSuccessful(ProcessResult result)
    {
        Assert.True(
            result.ExitCode == 0,
            $"CLI exited with {result.ExitCode}.{Environment.NewLine}stdout:{Environment.NewLine}{result.StandardOutput}{Environment.NewLine}stderr:{Environment.NewLine}{result.StandardError}");
    }

    private static void AssertProgressModuleTransitions(
        string output,
        IReadOnlyList<ExpectedProgressTransition> transitions)
    {
        var previousIndex = -1;
        foreach (var transition in transitions)
        {
            var expected = $"Progress: {transition.Percentage}% — {transition.Module}";
            var index = output.IndexOf(
                expected,
                previousIndex + 1,
                StringComparison.Ordinal);
            Assert.True(
                index > previousIndex,
                $"Progress transition '{expected}' was missing or out of order.{Environment.NewLine}{output}");
            previousIndex = index;
        }
    }

    private static string[] GetFileNames(string directory)
    {
        return Directory.GetFiles(directory)
            .Select(Path.GetFileName)
            .Where(static file => file is not null)
            .Select(static file => file!)
            .OrderBy(static file => file, StringComparer.Ordinal)
            .ToArray();
    }

    private static async Task<string> ReadAndAssertMarkdownEncodingAsync(string path)
    {
        var markdownBytes = await File.ReadAllBytesAsync(path);
        Assert.False(markdownBytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));

        var markdown = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain('\r', markdown);
        Assert.EndsWith(expectedEndString: "\n", actualString: markdown, StringComparison.Ordinal);
        Assert.False(markdown.EndsWith("\n\n", StringComparison.Ordinal));
        return markdown;
    }

    private static Task<ProcessResult> RunCliAsync(params string[] arguments)
    {
        return RunCliCoreAsync(
            addExperienceDatabase: true,
            environmentOverrides: null,
            arguments);
    }

    private static Task<ProcessResult> RunCliWithEnvironmentAsync(
        IReadOnlyDictionary<string, string?> environmentOverrides,
        params string[] arguments)
    {
        return RunCliCoreAsync(
            addExperienceDatabase: true,
            environmentOverrides,
            arguments);
    }

    private static Task<ProcessResult> RunCliWithoutExperienceDatabaseAsync(
        params string[] arguments)
    {
        return RunCliCoreAsync(
            addExperienceDatabase: false,
            environmentOverrides: null,
            arguments);
    }

    private static async Task<ProcessResult> RunCliCoreAsync(
        bool addExperienceDatabase,
        IReadOnlyDictionary<string, string?>? environmentOverrides,
        params string[] arguments)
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

        var command = arguments.FirstOrDefault();
        var acceptsExperienceDatabase = command is not "example-config" and not "new-config";
        if (ShouldAddExperienceDatabase())
        {
            var experienceDatabasePath = typeof(ExperienceDatabaseProvider).Assembly.Location;
            startInfo.ArgumentList.Add("--experience-database");
            startInfo.ArgumentList.Add(experienceDatabasePath);
        }

        bool ShouldAddExperienceDatabase()
        {
            if (!addExperienceDatabase)
            {
                return false;
            }
            if (!acceptsExperienceDatabase)
            {
                return false;
            }

            if (arguments.Contains(
                    "--experience-database",
                    StringComparer.Ordinal))
            {
                return false;
            }

            return true;
        }

        startInfo.Environment["PersonalInfo__Email"] = "e2e@example.test";
        startInfo.Environment["PersonalInfo__Phone"] = "202-555-0100";
        startInfo.Environment["PersonalInfo__FirstName"] = "Alex";
        startInfo.Environment["PersonalInfo__LastName"] = "Example";
        startInfo.Environment["PersonalInfo__Profession"] = "Example Software Engineer";
        startInfo.Environment["PersonalInfo__City"] = "Example City";
        startInfo.Environment["PersonalInfo__Country"] = "Example Country";
        startInfo.Environment["PersonalInfo__GitHub"] = "https://example.test/github";
        startInfo.Environment["PersonalInfo__LinkedIn"] = "https://example.test/linkedin";
        startInfo.Environment["PersonalInfo__YouTube"] = "https://example.test/youtube";
        startInfo.Environment["PersonalInfo__Portfolio"] = "https://example.test/portfolio";
        if (environmentOverrides is not null)
        {
            foreach (var (name, value) in environmentOverrides)
            {
                if (value is null)
                {
                    startInfo.Environment.Remove(name);
                    continue;
                }

                startInfo.Environment[name] = value;
            }
        }

        using var process = Process.Start(startInfo);
        Assert.NotNull(process);
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        return new(
            process.ExitCode,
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

    private static string MultiPageFixturePath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "cli-e2e-multipage-config.json");
        }
    }

    private static string MasterFixturePath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "cli-e2e-master-config.json");
        }
    }

    private static string Entry19FixturePath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "cli-e2e-entry-19-config.json");
        }
    }

    private static string ExplicitFixturePath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "cli-e2e-explicit-config.json");
        }
    }

    private static string UnattainableFixturePath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "cli-e2e-unattainable-config.json");
        }
    }

    private static string CreateTempDirectoryPath(string prefix)
    {
        var tempRoot = Path.GetTempPath();
        var directoryName = $"{prefix}{Guid.NewGuid():N}";
        return Path.Combine(tempRoot, directoryName);
    }

    private static string CreateTempFilePath(string prefix, string extension)
    {
        var tempRoot = Path.GetTempPath();
        var fileName = $"{prefix}{Guid.NewGuid():N}{extension}";
        return Path.Combine(tempRoot, fileName);
    }

    private readonly record struct ExpectedProgressTransition(
        int Percentage,
        string Module);

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}

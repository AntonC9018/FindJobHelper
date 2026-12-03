using System.Text.Json;
using FindJobHelper.WebUi;
using Microsoft.Extensions.Logging.Abstractions;

namespace FindJobHelper.WebUi.Tests;

public sealed class ConfigEditorTests : IDisposable
{
    private readonly string _workspaceRoot;

    public ConfigEditorTests()
    {
        var tempRoot = Path.GetTempPath();
        var runId = Guid.NewGuid().ToString("N");
        _workspaceRoot = Path.Combine(tempRoot, $"webui-config-editor-{runId}");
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
    public void GetSchemaJson_ProducesValidSchemaWithExpectedConstraints()
    {
        var editor = CreateEditor();

        var schemaJson = editor.GetSchemaJson();

        using var document = JsonDocument.Parse(schemaJson);
        var root = document.RootElement;
        var properties = root.GetProperty("properties");
        var hasRequiredTags = properties.TryGetProperty("requiredTags", out _);
        var hasSectionOrder = properties.TryGetProperty("sectionOrder", out _);
        Assert.True(hasRequiredTags);
        Assert.True(hasSectionOrder);
        var additionalProperties = root.GetProperty("additionalProperties").GetBoolean();
        Assert.False(additionalProperties);
    }

    [Fact]
    public async Task SaveAsync_RejectsInvalidConfigWithoutWritingFile()
    {
        var editor = CreateEditor();
        var folder = Path.Combine(_workspaceRoot, "app");
        Directory.CreateDirectory(folder);

        var outcome = await editor.SaveAsync(
            folder: folder,
            content: """{ "unknownProperty": true }""",
            cancellationToken: CancellationToken.None);

        Assert.False(outcome.Saved);
        Assert.NotEmpty(outcome.Errors);
        var configPath = Path.Combine(folder, "config.json");
        Assert.False(File.Exists(configPath));
    }

    [Fact]
    public async Task SaveAsync_WritesValidJsoncVerbatim()
    {
        var editor = CreateEditor();
        var folder = Path.Combine(_workspaceRoot, "app");
        Directory.CreateDirectory(folder);
        const string validJsonc = """
            {
              // Keep comment verbatim.
              "limitToOnePage": true,
              "requiredTags": [
                { "name": ".NET", "weight": 1.0 }
              ],
              "skills": [
                "C#"
              ],
              "technologies": [
                ".NET"
              ],
              "mmr": {
                "relevanceWeight": 0.72,
                "saturationQuota": 2,
                "saturationPenalty": 0.18
              },
              "selection": {
                "education": {
                  "itemBudget": 1,
                  "scoreLowerBound": 0
                },
                "workExperience": {
                  "itemBudget": 1,
                  "scoreLowerBound": 0
                },
                "personalProjects": {
                  "itemBudget": 1,
                  "scoreLowerBound": 0
                }
              },
              "sectionOrder": [
                "WorkExperience",
                "PersonalProjects",
                "Education"
              ]
            }
            """;

        var outcome = await editor.SaveAsync(
            folder: folder,
            content: validJsonc,
            cancellationToken: CancellationToken.None);

        Assert.Empty(outcome.Errors);
        Assert.True(outcome.Saved);
        var configPath = Path.Combine(folder, "config.json");
        var written = await File.ReadAllTextAsync(configPath, CancellationToken.None);
        Assert.Equal(expected: validJsonc, actual: written);
    }

    private ConfigEditor CreateEditor()
    {
        var options = new WebUiOptions
        {
            WorkspaceRoot = _workspaceRoot,
        };
        return new ConfigEditor(options, NullLogger<ConfigEditor>.Instance);
    }
}

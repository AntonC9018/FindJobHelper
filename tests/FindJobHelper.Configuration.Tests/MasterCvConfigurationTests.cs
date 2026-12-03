using FindJobHelper.Configuration;
using FindJobHelper.Configuration.Json;

namespace FindJobHelper.Configuration.Tests;

public sealed class MasterCvConfigurationTests
{
    [Fact]
    public async Task LoadAsync_MapsOrderOnlyDocumentConfiguration()
    {
        var configuration = await LoadAsync(
            """
            {
              "skills": ["Architecture"],
              "technologies": [".NET"],
              "sectionOrder": ["WorkExperience", "PersonalProjects"],
              "profession": "Software Engineer",
              "header": { "links": { "order": ["linkedin", "GITHUB"] } }
            }
            """);

        Assert.Equal(expected: new[] { "Architecture" }, actual: configuration.Skills.ToArray());
        Assert.Equal(expected: new[] { ".NET" }, actual: configuration.Technologies.ToArray());
        Assert.Equal(
            expected: new[] { Section.WorkExperience, Section.PersonalProjects },
            actual: configuration.SectionOrder.ToArray());
        Assert.Equal(expected: "Software Engineer", actual: configuration.Profession);
        Assert.Equal(
            expected: new[] { HeaderLinkName.LinkedIn, HeaderLinkName.GitHub },
            actual: configuration.HeaderLinkOrder.ToArray());
    }

    [Fact]
    public async Task LoadAsync_RejectsPageLayoutForm()
    {
        var exception = await LoadInvalidAsync(
            """
            {
              "skills": ["Architecture"],
              "technologies": [".NET"],
              "sectionOrder": [
                { "page": 1, "sections": ["WorkExperience"] }
              ]
            }
            """);

        Assert.Contains(expectedSubstring: "string-array form", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("requiredTags")]
    [InlineData("selection")]
    [InlineData("mmr")]
    [InlineData("pageCount")]
    [InlineData("limitToOnePage")]
    public async Task LoadAsync_RejectsSelectionAndPageProperties(string property)
    {
        var json = $$"""
            {
              "skills": ["Architecture"],
              "technologies": [".NET"],
              "sectionOrder": ["WorkExperience"],
              "{{property}}": null
            }
            """;

        var exception = await LoadInvalidAsync(json);

        Assert.Contains(expectedSubstring: property, actualString: exception.Message, StringComparison.Ordinal);
    }

    private static async Task<MasterCvConfiguration> LoadAsync(string json)
    {
        var tempDirectory = Path.GetTempPath();
        var fileName = $"master-cv-config-{Guid.NewGuid():N}.json";
        var path = Path.Combine(tempDirectory, fileName);
        await File.WriteAllTextAsync(path: path, contents: json);
        try
        {
            return await MasterCvConfigurationLoader.LoadAsync(
                path,
                CancellationToken.None);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<CvConfigurationException> LoadInvalidAsync(string json)
    {
        return await Assert.ThrowsAsync<CvConfigurationException>(
            () => LoadAsync(json));
    }
}

using FindJobHelper.Core;

namespace ProviderFixtures.SyntheticProvider;

public sealed record SyntheticTags(Tag DotNet, Tag Testing, Tag Documentation);

public readonly record struct SyntheticTagsResult(
    SyntheticTags Tags,
    TagsDatabase TagsDatabase);

public static class TagsDatabaseFactory
{
    public static SyntheticTagsResult Create()
    {
        var builder = new TagsDatabaseBuilder();
        var dotnet = builder.Tag(".NET");
        var testing = builder.Tag("Testing");
        var documentation = builder.Tag("Documentation");
        testing.IsIncludedIn(dotnet)
            .By(0.25f)
            .WhichIsIncludedInIt()
            .By(0.1f);
        documentation.IsIncludedIn(dotnet)
            .By(0.1f)
            .WhichIsIncludedInIt()
            .By(0.05f);

        var result = builder.Build();
        if (result.Errors is not null)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, result.Errors));
        }

        var dotNetTag = new Tag(dotnet.Name);
        var testingTag = new Tag(testing.Name);
        var documentationTag = new Tag(documentation.Name);
        var tags = new SyntheticTags(
            DotNet: dotNetTag,
            Testing: testingTag,
            Documentation: documentationTag);
        return new(
            Tags: tags,
            TagsDatabase: result.Database!);
    }
}

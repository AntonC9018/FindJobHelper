namespace FindJobHelper.Core.Tests;

public sealed class TagsTests
{
    [Fact]
    public void TransitiveCBA()
    {
        var built = CreateOkTags(
            tags =>
        {
            tags.b.IsIncludedIn(tags.a)
                    .By(0.9f)
                    .WhichIsIncludedInIt()
                    .By(0.9f);
            tags.c.IsIncludedIn(tags.b)
                    .By(0.9f)
                    .WhichIsIncludedInIt()
                    .By(0.9f);
        });
        _ = built.Database;

        Equal(0.8f, built.Tags.c.Relations.GetOverlapWith(built.Tags.a));
    }

    [Fact(Skip = "Currently ignoring this case, because it gets complicated.")]
    public void PointedAtTagDoesntLinkBack_IsAnError()
    {
        var result = Errors(tags =>
        {
            tags.a.IsIncludedIn(tags.b).By(0.9f);
        });
        var err = Assert.Single(result.Errors);
        Assert.Equal(expected: new NotEnoughInformationToImplyInclusionTransitively
        {
            TagA = result.Tags.a,
            TagB = result.Tags.b,
        }, actual: err);
    }

    private static void Equal(float a, OverlapScore b)
    {
        Assert.Equal(expected: a, actual: b.Value, tolerance: 0.001f);
    }

    private readonly record struct CreatedTagsSetup(
        TagsDatabaseCreateResult Result,
        Tags<TagBuilder> Tags);

    private readonly record struct TagBuildErrorsResult(
        Tags<Tag> Tags,
        List<TagsDatabaseCreationError> Errors);

    private readonly record struct BuiltTagsResult(
        Tags<TagNode> Tags,
        TagsDatabase Database);

    private sealed class Tags<T> : KnownTags<T>
    {
        public Tags<U> Map<U>(Func<T, U> f) => (Tags<U>) MapImpl(f);

        public required T a { get; init; }
        public required T b { get; init; }
        public required T c { get; init; }
        public required T d { get; init; }
        public required T e { get; init; }
    }

    private static CreatedTagsSetup CreateTestTags(
        Action<Tags<TagBuilder>> configure)
    {
        var builder = new TagsDatabaseBuilder();
        var t = new Tags<TagBuilder>
        {
            a = builder.Tag("a"),
            b = builder.Tag("b"),
            c = builder.Tag("c"),
            d = builder.Tag("d"),
            e = builder.Tag("e"),
        };
        configure(t);

        var tagsResult = builder.Build();
        return new(tagsResult, t);
    }

    private TagBuildErrorsResult Errors(
        Action<Tags<TagBuilder>> configure)
    {
        var setup = CreateTestTags(configure);
        Assert.NotNull(setup.Result.Errors);
        var tags = setup.Tags.Map(x => new Tag(x.Name));
        return new(tags, setup.Result.Errors);
    }

    private BuiltTagsResult CreateOkTags(
        Action<Tags<TagBuilder>> configure)
    {
        var setup = CreateTestTags(configure);
        Assert.Empty(setup.Result.Errors ?? []);
        var db = setup.Result.Database!;
        var tags = setup.Tags.Map(x => db.Find(x.Name));
        return new(tags, db);
    }

}

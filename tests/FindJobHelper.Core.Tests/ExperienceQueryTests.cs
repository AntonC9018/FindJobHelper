using System.Collections.Immutable;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class ExperienceQueryTests
{
    [Fact]
    public void Execute_WithDefaultIncludeRelatedTags_ExpandsRelatedTags()
    {
        var fixture = CreateFixture();

        var result = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Tags = [".NET"],
            });

        Assert.True(result.IncludeRelatedTags);
        Assert.Equal(expected: [".NET"], actual: result.QueriedTags.AsEnumerable());
        Assert.Equal(
            expected: [".NET", "C#", "Testing", "Documentation"],
            actual: result.ExpandedTags.Select(static projection => projection.Tag));

        var directTag = Assert.Single(result.ExpandedTags, static x => x.Tag == ".NET");
        Assert.True(directTag.IsDirect);
        Assert.Equal(expected: 1.0f, actual: directTag.Coefficient);

        var aliasTag = Assert.Single(result.ExpandedTags, static x => x.Tag == "C#");
        Assert.True(aliasTag.IsDirect);
        Assert.Equal(expected: 1.0f, actual: aliasTag.Coefficient);

        var relatedTag = Assert.Single(result.ExpandedTags, static x => x.Tag == "Testing");
        Assert.False(relatedTag.IsDirect);
        Assert.Equal(expected: 0.4f, actual: relatedTag.Coefficient, precision: 3);
        Assert.Equal(expected: [".NET"], actual: relatedTag.FromQueryTags.AsEnumerable());

        Assert.Equal(expected: 3, actual: result.TotalMatchingExperiences);
        Assert.Equal(
            expected: ["Backend Engineer", "Alias Showcase", "QA Engineer"],
            actual: result.Matches.Select(static match => match.Title));

        var qaMatch = Assert.Single(result.Matches, static match => match.Title == "QA Engineer");
        Assert.Equal(expected: 0.0f, actual: qaMatch.DirectTagScore);
        Assert.True(qaMatch.TotalTagScore > 0.0f);
        var qaItem = Assert.Single(qaMatch.Items);
        var qaTagMatch = Assert.Single(qaItem.MatchedTags);
        Assert.Equal(expected: "Testing", actual: qaTagMatch.Tag);
        Assert.False(qaTagMatch.IsDirect);
        Assert.Equal(expected: [".NET"], actual: qaTagMatch.FromQueryTags.AsEnumerable());
    }

    [Fact]
    public void Execute_WithQueriedAlias_PreservesAliasNameInFromQueryTags()
    {
        var fixture = CreateFixture();

        var result = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Tags = ["C#"],
            });

        var relatedProjection = Assert.Single(result.ExpandedTags, static x => x.Tag == "Testing");
        Assert.Equal(expected: ["C#"], actual: relatedProjection.FromQueryTags.AsEnumerable());

        var qaMatch = Assert.Single(result.Matches, static match => match.Title == "QA Engineer");
        var qaItem = Assert.Single(qaMatch.Items);
        var qaTagMatch = Assert.Single(qaItem.MatchedTags);
        Assert.Equal(expected: ["C#"], actual: qaTagMatch.FromQueryTags.AsEnumerable());
    }

    [Fact]
    public void Execute_WithIncludeRelatedTagsFalse_MatchesDirectAndAliasesOnly()
    {
        var fixture = CreateFixture();

        var result = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Tags = [".NET"],
                IncludeRelatedTags = false,
            });

        Assert.False(result.IncludeRelatedTags);
        Assert.Equal(
            expected: [".NET", "C#"],
            actual: result.ExpandedTags.Select(static projection => projection.Tag));
        Assert.All(result.ExpandedTags, static projection => Assert.True(projection.IsDirect));
        Assert.Equal(
            expected: ["Backend Engineer", "Alias Showcase"],
            actual: result.Matches.Select(static match => match.Title));
        Assert.DoesNotContain(result.Matches, static match => match.Title == "QA Engineer");

        var backendMatch = Assert.Single(result.Matches, static match => match.Title == "Backend Engineer");
        var backendItem = Assert.Single(backendMatch.Items);
        Assert.Equal(
            expected: "Built high-throughput gRPC microservices in .NET.",
            actual: backendItem.Text);
    }

    [Fact]
    public void Execute_MatchAllTags_RequiresEveryQueriedTagToBeCovered()
    {
        var fixture = CreateFixture();

        var result = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Tags = [".NET", "Rust"],
                IncludeRelatedTags = false,
                MatchAllTags = true,
            });

        var match = Assert.Single(result.Matches);
        Assert.Equal(expected: "Backend Engineer", actual: match.Title);
        Assert.Equal(expected: 2, actual: match.Items.Length);
    }

    [Fact]
    public void Execute_TextSearch_MatchesHeaderDescriptionBulletsUrlsAndTagNames()
    {
        var fixture = CreateFixture();

        var headerResult = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Text = "distributed systems",
            });

        var headerMatch = Assert.Single(headerResult.Matches);
        Assert.Equal(expected: "Backend Engineer", actual: headerMatch.Title);
        Assert.True(headerMatch.MatchedTextInHeader);
        Assert.Equal(expected: 3, actual: headerMatch.Items.Length);

        var urlResult = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Text = "crates.io/demo",
            });

        var urlMatch = Assert.Single(urlResult.Matches);
        Assert.Equal(expected: "Rust CLI Tool", actual: urlMatch.Title);
        Assert.False(urlMatch.MatchedTextInHeader);
        var urlItem = Assert.Single(urlMatch.Items);
        Assert.True(urlItem.MatchedText);
        Assert.Contains(expected: "https://crates.io/demo", collection: urlItem.Urls);

        var embeddedLinkResult = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Text = "change/123",
            });

        var embeddedLinkMatch = Assert.Single(embeddedLinkResult.Matches);
        Assert.Equal(expected: "Rust CLI Tool", actual: embeddedLinkMatch.Title);
        var embeddedLinkItem = Assert.Single(embeddedLinkMatch.Items);
        Assert.True(embeddedLinkItem.MatchedText);
        Assert.Contains(
            expected: "https://example.test/change/123",
            collection: embeddedLinkItem.Urls);
    }

    [Fact]
    public void Execute_CombinesTagTextTypeAndLimitFilters()
    {
        var fixture = CreateFixture();

        var result = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Tags = [".NET"],
                IncludeRelatedTags = true,
                Type = ExperienceType.Job,
                Limit = 1,
            });

        Assert.Equal(expected: 2, actual: result.TotalMatchingExperiences);
        var match = Assert.Single(result.Matches);
        Assert.Equal(expected: "Backend Engineer", actual: match.Title);
        Assert.Equal(expected: ExperienceType.Job, actual: match.Type);

        var combinedTextAndTag = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Tags = [".NET"],
                IncludeRelatedTags = true,
                Text = "regression",
            });

        var qaMatch = Assert.Single(combinedTextAndTag.Matches);
        Assert.Equal(expected: "QA Engineer", actual: qaMatch.Title);

        var separateBulletsMatch = ExperienceQueryEngine.Execute(
            database: fixture.Database,
            tagsDatabase: fixture.TagsDatabase,
            request: new ExperienceQueryRequest
            {
                Tags = [".NET"],
                IncludeRelatedTags = false,
                Text = "telemetry",
            });

        var backendSeparate = Assert.Single(separateBulletsMatch.Matches);
        Assert.Equal(expected: "Backend Engineer", actual: backendSeparate.Title);
        Assert.Equal(expected: 2, actual: backendSeparate.Items.Length);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            ExperienceQueryEngine.Execute(
                database: fixture.Database,
                tagsDatabase: fixture.TagsDatabase,
                request: new ExperienceQueryRequest(),
                cancellationToken: cts.Token));
    }

    [Fact]
    public void Execute_RejectsUnknownTagsAndNonPositiveLimits()
    {
        var fixture = CreateFixture();

        var unknownException = Assert.Throws<UnknownQueryTagException>(() =>
            ExperienceQueryEngine.Execute(
                database: fixture.Database,
                tagsDatabase: fixture.TagsDatabase,
                request: new ExperienceQueryRequest
                {
                    Tags = [".NET", "NonExistentA", "NonExistentB"],
                }));

        Assert.Equal(
            expected: ["NonExistentA", "NonExistentB"],
            actual: unknownException.UnknownTags.AsEnumerable());
        Assert.Contains(
            expectedSubstring: "NonExistentA",
            actualString: unknownException.Message,
            StringComparison.Ordinal);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ExperienceQueryEngine.Execute(
                database: fixture.Database,
                tagsDatabase: fixture.TagsDatabase,
                request: new ExperienceQueryRequest
                {
                    Limit = 0,
                }));
    }

    private static QueryFixture CreateFixture()
    {
        var tagsBuilder = new TagsDatabaseBuilder();
        var dotnet = tagsBuilder.Tag(".NET", "C#");
        var testing = tagsBuilder.Tag("Testing");
        var documentation = tagsBuilder.Tag("Documentation");
        var rust = tagsBuilder.Tag("Rust");

        testing.IsIncludedIn(dotnet)
            .By(0.5f)
            .WhichIsIncludedInIt()
            .By(0.4f);
        documentation.IsIncludedIn(dotnet)
            .By(0.2f)
            .WhichIsIncludedInIt()
            .By(0.1f);

        var builtTags = tagsBuilder.Build();
        if (builtTags.Errors is not null)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, builtTags.Errors));
        }

        var dotnetTag = new Tag(".NET");
        var csharpTag = new Tag("C#");
        var testingTag = new Tag("Testing");
        var documentationTag = new Tag("Documentation");
        var rustTag = new Tag("Rust");

        var dbBuilder = new ExperienceDatabaseBuilder();
        var acme = dbBuilder.Place("Acme Corp");
        var personal = dbBuilder.Place(Place.Personal);

        dbBuilder.Job(job =>
        {
            job.Title("Backend Engineer");
            job.Place(acme);
            job.Description($"Worked on distributed systems and service reliability.");
            var start = new OptionalDateParts(Year: 2023, Month: 1);
            var end = new OptionalDateParts(Year: 2025, Month: 1);
            job.DateRange(DateRange.Completed(start: start, end: end));
            job.Item(item =>
            {
                item.Text($"Built high-throughput gRPC microservices in .NET.");
                item.Tag(dotnetTag, 10);
            });
            job.Item(item =>
            {
                item.Text($"Implemented a telemetry sidecar in Rust.");
                item.Tag(rustTag, 8);
            });
            job.Item(item =>
            {
                item.Text($"Authored onboarding docs.");
                item.Tag(documentationTag, 5);
            });
        });

        dbBuilder.PersonalProject(project =>
        {
            project.Title("Alias Showcase");
            project.Place(personal);
            var start = new OptionalDateParts(Year: 2024, Month: 6);
            project.DateRange(DateRange.Ongoing(start));
            project.Item(item =>
            {
                item.Text($"Created a Roslyn analyzer in C#.");
                item.Tag(csharpTag, 9);
            });
        });

        dbBuilder.Job(job =>
        {
            job.Title("QA Engineer");
            job.Place(acme);
            var start = new OptionalDateParts(Year: 2021, Month: 1);
            var end = new OptionalDateParts(Year: 2022, Month: 12);
            job.DateRange(DateRange.Completed(start: start, end: end));
            job.Item(item =>
            {
                item.Text($"Built an automated regression harness.");
                item.Tag(testingTag, 9);
            });
        });

        dbBuilder.PersonalProject(project =>
        {
            project.Title("Rust CLI Tool");
            project.Place(personal);
            var start = new OptionalDateParts(Year: 2022, Month: 3);
            var end = new OptionalDateParts(Year: 2022, Month: 9);
            project.DateRange(DateRange.Completed(start: start, end: end));
            project.Item(item =>
            {
                var link = new Href
                {
                    Url = new Uri("https://example.test/change/123"),
                    Text = new PlainText
                    {
                        Text = "details",
                    },
                };
                item.Text($"Published a fast parser CLI ({link}).");
                item.Url("https://crates.io/demo");
                item.Tag(rustTag, 10);
            });
        });

        return new QueryFixture(
            Database: dbBuilder.Build(),
            TagsDatabase: builtTags.Database!);
    }

    private sealed record QueryFixture(
        ExperienceDatabase Database,
        TagsDatabase TagsDatabase);
}

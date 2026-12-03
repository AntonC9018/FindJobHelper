using System.Collections.Immutable;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core;

public sealed class UnknownQueryTagException : InvalidOperationException
{
    public UnknownQueryTagException(ImmutableArray<string> unknownTags)
        : base(FormatMessage(unknownTags))
    {
        UnknownTags = unknownTags;
    }

    public ImmutableArray<string> UnknownTags { get; }

    private static string FormatMessage(ImmutableArray<string> unknownTags)
    {
        var formatted = string.Join(separator: ", ", values: unknownTags.Select(static tag => $"'{tag}'"));
        return $"Unknown tag(s) in experience query: {formatted}.";
    }
}

public sealed record ExperienceQueryRequest
{
    public ImmutableArray<string> Tags { get; init; } = [];

    /// <summary>
    /// When <see langword="true"/> (the default), queried tags expand through the
    /// tag graph to drag related tags with their relation coefficients. When
    /// <see langword="false"/>, only direct tag matches (and exact bidirectional aliases)
    /// are matched.
    /// </summary>
    public bool IncludeRelatedTags { get; init; } = true;

    public string? Text { get; init; }

    public ExperienceType? Type { get; init; }

    public bool MatchAllTags { get; init; }

    public int? Limit { get; init; }
}

public sealed record QueriedTagProjection(
    string Tag,
    float Coefficient,
    bool IsDirect,
    ImmutableArray<string> FromQueryTags);

public sealed record ExperienceQueryTagMatch(
    string Tag,
    float EvidenceScore,
    float Coefficient,
    float Contribution,
    bool IsDirect,
    ImmutableArray<string> FromQueryTags);

public sealed record ExperienceItemTag(string Tag, int Score);

public sealed record ExperienceQueryItemMatch(
    int ItemIndex,
    string Text,
    float TotalScore,
    float DirectScore,
    bool MatchedText,
    ItemRequirement Required,
    ImmutableArray<ExperienceQueryTagMatch> MatchedTags,
    ImmutableArray<ExperienceItemTag> AllTags,
    ImmutableArray<string> Urls);

public sealed record ExperienceQueryMatch(
    string Title,
    string Place,
    ExperienceType Type,
    string DateRange,
    string? Description,
    ImmutableArray<string> Urls,
    float TotalTagScore,
    float DirectTagScore,
    bool MatchedTextInHeader,
    int TotalItemCount,
    ImmutableArray<ExperienceQueryItemMatch> Items);

public sealed record ExperienceQueryResult(
    bool IncludeRelatedTags,
    ImmutableArray<string> QueriedTags,
    ImmutableArray<QueriedTagProjection> ExpandedTags,
    string? Text,
    ExperienceType? Type,
    bool MatchAllTags,
    int TotalMatchingExperiences,
    ImmutableArray<ExperienceQueryMatch> Matches);

public static class ExperienceQueryEngine
{
    public static ExperienceQueryResult Execute(
        ExperienceDatabase database,
        TagsDatabase tagsDatabase,
        ExperienceQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(tagsDatabase);
        ArgumentNullException.ThrowIfNull(request);

        cancellationToken.ThrowIfCancellationRequested();

        if (request.Limit is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: nameof(request),
                actualValue: request.Limit,
                message: "Query limit must be positive when specified.");
        }

        var normalizedTags = NormalizeTags(request.Tags);
        var normalizedText = NormalizeText(request.Text);
        var hasTagFilter = !normalizedTags.IsEmpty;
        var hasTextFilter = normalizedText is not null;

        var weightedTags = BuildQueryWeightedTags(
            tagsDatabase: tagsDatabase,
            tagNames: normalizedTags,
            includeRelatedTags: request.IncludeRelatedTags);
        var expandedTags = BuildExpandedProjections(weightedTags);

        var matches = new List<CandidateExperienceMatch>();
        foreach (var experience in database.Experiences)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (request.Type is { } requestedType)
            {
                if (experience.Type != requestedType)
                {
                    continue;
                }
            }

            var candidate = EvaluateExperience(
                experience: experience,
                weightedTags: weightedTags,
                hasTagFilter: hasTagFilter,
                matchAllTags: request.MatchAllTags,
                normalizedText: normalizedText,
                hasTextFilter: hasTextFilter);
            if (candidate is not null)
            {
                matches.Add(candidate);
            }
        }

        var sorted = SortMatches(matches, hasTagFilter: hasTagFilter);
        var totalMatching = sorted.Count;
        var limited = ApplyLimit(sorted, request.Limit);

        return new ExperienceQueryResult(
            IncludeRelatedTags: request.IncludeRelatedTags,
            QueriedTags: normalizedTags,
            ExpandedTags: expandedTags,
            Text: normalizedText,
            Type: request.Type,
            MatchAllTags: request.MatchAllTags,
            TotalMatchingExperiences: totalMatching,
            Matches: limited);
    }

    internal static WeightedTags BuildQueryWeightedTags(
        TagsDatabase tagsDatabase,
        ImmutableArray<string> tagNames,
        bool includeRelatedTags)
    {
        if (tagNames.IsEmpty)
        {
            return WeightedTags.Empty;
        }

        var unknownTags = ImmutableArray.CreateBuilder<string>();
        var namedWeights = new List<NamedTagWeight>(tagNames.Length);
        foreach (var tagName in tagNames)
        {
            try
            {
                var node = tagsDatabase.Find(tagName);
                namedWeights.Add(new NamedTagWeight(Tag: node.Tag.Name, Weight: 1.0f));
            }
            catch (TagNotFoundException)
            {
                unknownTags.Add(tagName);
            }
        }

        if (unknownTags.Count > 0)
        {
            throw new UnknownQueryTagException(unknownTags.DrainToImmutable());
        }

        var weightedInputs = namedWeights.ToArray();
        var expanded = tagsDatabase.Weighted(weightedInputs);
        if (includeRelatedTags)
        {
            return expanded;
        }

        return FilterToDirectProjections(expanded);
    }

    internal static ImmutableArray<string> NormalizeTags(ImmutableArray<string> tags)
    {
        if (tags.IsDefaultOrEmpty)
        {
            return [];
        }

        var result = ImmutableArray.CreateBuilder<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawTag in tags)
        {
            var trimmed = rawTag?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }

            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result.DrainToImmutable();
    }

    internal static string? NormalizeText(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed;
    }

    internal static bool ExperienceHeaderMatchesText(ExperienceList experience, string queryText)
    {
        if (ContainsIgnoreCase(text: experience.Title.Value, needle: queryText))
        {
            return true;
        }

        if (ContainsIgnoreCase(text: experience.Place.Name.Value, needle: queryText))
        {
            return true;
        }

        if (experience.Description is not null)
        {
            var descriptionText = experience.Description.ToString() ?? string.Empty;
            if (ContainsIgnoreCase(text: descriptionText, needle: queryText))
            {
                return true;
            }
        }

        var headerUrls = CollectSearchableUrls(experience.Urls, experience.Description);
        foreach (var url in headerUrls)
        {
            if (ContainsIgnoreCase(text: url, needle: queryText))
            {
                return true;
            }
        }

        return false;
    }

    internal static ImmutableArray<string> CollectSearchableUrls(
        ImmutableArray<RegularString> explicitUrls,
        IRichTextNode? richText)
    {
        var urls = ImmutableArray.CreateBuilder<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!explicitUrls.IsDefaultOrEmpty)
        {
            foreach (var url in explicitUrls)
            {
                if (seen.Add(url.Value))
                {
                    urls.Add(url.Value);
                }
            }
        }

        if (richText is not null)
        {
            CollectRichTextUrls(richText, seen, urls);
        }

        return urls.DrainToImmutable();
    }

    private static void CollectRichTextUrls(
        IRichTextNode node,
        HashSet<string> seen,
        ImmutableArray<string>.Builder urls)
    {
        if (node is Href href)
        {
            var hrefTarget = href.Url.OriginalString;
            if (seen.Add(hrefTarget))
            {
                urls.Add(hrefTarget);
            }

            CollectRichTextUrls(href.Text, seen, urls);
            return;
        }

        if (node is RichText richText)
        {
            foreach (var child in richText.Items)
            {
                CollectRichTextUrls(child, seen, urls);
            }
        }
    }

    internal static ImmutableArray<ExperienceItemTag> ToItemTags(ImmutableArray<TagReference> tags)
    {
        if (tags.IsDefaultOrEmpty)
        {
            return [];
        }

        return tags
            .Select(static tagRef => new ExperienceItemTag(Tag: tagRef.Tag.Name, Score: tagRef.Score))
            .ToImmutableArray();
    }

    internal static bool ItemMatchesText(ExperienceListItem item, string queryText)
    {
        var itemText = item.Text.ToString() ?? string.Empty;
        if (ContainsIgnoreCase(text: itemText, needle: queryText))
        {
            return true;
        }

        var itemUrls = CollectSearchableUrls(item.Urls, item.Text);
        foreach (var url in itemUrls)
        {
            if (ContainsIgnoreCase(text: url, needle: queryText))
            {
                return true;
            }
        }

        foreach (var tagRef in item.Tags)
        {
            if (ContainsIgnoreCase(text: tagRef.Tag.Name, needle: queryText))
            {
                return true;
            }
        }

        return false;
    }

    private static WeightedTags FilterToDirectProjections(WeightedTags expanded)
    {
        var directProjections = ImmutableArray.CreateBuilder<WeightedTagProjection>();
        foreach (var projection in expanded.Projections)
        {
            var directOrigins = projection.Origins
                .Where(static origin => origin.IsDirect)
                .ToImmutableArray();
            if (directOrigins.IsEmpty)
            {
                continue;
            }

            directProjections.Add(new WeightedTagProjection(
                targetTag: projection.TargetTag,
                maximumCoefficient: projection.MaximumDirectCoefficient,
                maximumDirectCoefficient: projection.MaximumDirectCoefficient,
                origins: directOrigins));
        }

        return new WeightedTags(
            requiredTagGroups: expanded.RequiredTagGroups,
            projections: directProjections.DrainToImmutable());
    }

    private static ImmutableArray<QueriedTagProjection> BuildExpandedProjections(WeightedTags weightedTags)
    {
        return weightedTags.Projections
            .OrderByDescending(static projection => projection.MaximumDirectCoefficient > 0)
            .ThenByDescending(static projection => projection.MaximumCoefficient)
            .ThenBy(static projection => projection.TargetTag.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static projection =>
            {
                var isDirect = projection.MaximumDirectCoefficient > 0;
                var fromQueryTags = ExtractOriginNames(projection.Origins);
                return new QueriedTagProjection(
                    Tag: projection.TargetTag.Name,
                    Coefficient: projection.MaximumCoefficient,
                    IsDirect: isDirect,
                    FromQueryTags: fromQueryTags);
            })
            .ToImmutableArray();
    }

    private static ImmutableArray<string> ExtractOriginNames(ImmutableArray<TagMatchOrigin> origins)
    {
        return origins
            .SelectMany(static origin => origin.RequiredTagGroup.ConfiguredTags)
            .Select(static configured => configured.Tag.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
    }

    private static CandidateExperienceMatch? EvaluateExperience(
        ExperienceList experience,
        WeightedTags weightedTags,
        bool hasTagFilter,
        bool matchAllTags,
        string? normalizedText,
        bool hasTextFilter)
    {
        var headerMatchesText = false;
        if (hasTextFilter)
        {
            headerMatchesText = ExperienceHeaderMatchesText(
                experience: experience,
                queryText: normalizedText!);
        }

        var matchedItems = ImmutableArray.CreateBuilder<ExperienceQueryItemMatch>();
        var coveredRequiredGroups = new HashSet<RequiredTagGroup>();
        var experienceMatchesTagFilter = !hasTagFilter;
        var experienceMatchesTextFilter = !hasTextFilter;
        if (headerMatchesText)
        {
            experienceMatchesTextFilter = true;
        }
        float totalTagScore = 0;
        float directTagScore = 0;

        for (var index = 0; index < experience.Items.Length; index++)
        {
            var item = experience.Items[index];
            var scoredTags = hasTagFilter
                ? weightedTags.Match(item.Tags)
                : ScoredTags.Empty;
            var itemMatchesTags = false;
            if (hasTagFilter)
            {
                itemMatchesTags = !scoredTags.IsEmpty;
            }

            var itemMatchesText = false;
            if (hasTextFilter)
            {
                itemMatchesText = ItemMatchesText(item: item, queryText: normalizedText!);
            }

            if (itemMatchesTags)
            {
                experienceMatchesTagFilter = true;
            }

            if (itemMatchesText)
            {
                experienceMatchesTextFilter = true;
            }

            if (!ShouldIncludeQueryItem(
                    hasTagFilter: hasTagFilter,
                    hasTextFilter: hasTextFilter,
                    headerMatchesText: headerMatchesText,
                    itemMatchesTags: itemMatchesTags,
                    itemMatchesText: itemMatchesText))
            {
                continue;
            }

            foreach (var (group, coverage) in scoredTags.RequirementGroupCoverage)
            {
                if (coverage > 0)
                {
                    coveredRequiredGroups.Add(group);
                }
            }

            var itemDirectScore = scoredTags.Matches.Sum(static match => match.DirectContribution);
            var itemTagMatches = BuildItemTagMatches(scoredTags);
            var itemText = item.Text.ToString() ?? string.Empty;
            var itemUrls = CollectSearchableUrls(item.Urls, item.Text);
            var itemAllTags = ToItemTags(item.Tags);

            matchedItems.Add(new ExperienceQueryItemMatch(
                ItemIndex: index,
                Text: itemText,
                TotalScore: scoredTags.Sum,
                DirectScore: itemDirectScore,
                MatchedText: itemMatchesText,
                Required: item.Required,
                MatchedTags: itemTagMatches,
                AllTags: itemAllTags,
                Urls: itemUrls));

            totalTagScore += scoredTags.Sum;
            directTagScore += itemDirectScore;
        }

        if (!experienceMatchesTagFilter)
        {
            return null;
        }

        if (!experienceMatchesTextFilter)
        {
            return null;
        }

        if (hasTagFilter)
        {
            if (matchAllTags)
            {
                if (coveredRequiredGroups.Count < weightedTags.RequiredTagGroups.Length)
                {
                    return null;
                }
            }
        }

        ImmutableArray<ExperienceQueryItemMatch> orderedItems;
        if (hasTagFilter)
        {
            orderedItems = matchedItems
                .OrderByDescending(static item => item.TotalScore)
                .ThenByDescending(static item => item.DirectScore)
                .ThenBy(static item => item.ItemIndex)
                .ToImmutableArray();
        }
        else
        {
            orderedItems = matchedItems.DrainToImmutable();
        }

        var description = experience.Description?.ToString();
        var urls = CollectSearchableUrls(experience.Urls, experience.Description);
        var dateRangeText = experience.DateRange.ToString();
        var match = new ExperienceQueryMatch(
            Title: experience.Title.Value,
            Place: experience.Place.Name.Value,
            Type: experience.Type,
            DateRange: dateRangeText,
            Description: description,
            Urls: urls,
            TotalTagScore: totalTagScore,
            DirectTagScore: directTagScore,
            MatchedTextInHeader: headerMatchesText,
            TotalItemCount: experience.Items.Length,
            Items: orderedItems);

        return new CandidateExperienceMatch(
            Match: match,
            DateRange: experience.DateRange);
    }

    private static bool ShouldIncludeQueryItem(
        bool hasTagFilter,
        bool hasTextFilter,
        bool headerMatchesText,
        bool itemMatchesTags,
        bool itemMatchesText)
    {
        if (!hasTagFilter)
        {
            if (!hasTextFilter)
            {
                return true;
            }

            if (headerMatchesText)
            {
                return true;
            }

            return itemMatchesText;
        }

        if (itemMatchesTags)
        {
            return true;
        }

        if (hasTextFilter)
        {
            return itemMatchesText;
        }

        return false;
    }

    private static ImmutableArray<ExperienceQueryTagMatch> BuildItemTagMatches(ScoredTags scoredTags)
    {
        if (scoredTags.Matches.IsDefaultOrEmpty)
        {
            return [];
        }

        var itemTagMatches = scoredTags.Matches
            .OrderByDescending(static match => match.RelevanceContribution)
            .ThenBy(static match => match.TargetTag.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static match =>
            {
                var isDirect = match.Projection.MaximumDirectCoefficient > 0;
                var origins = ExtractOriginNames(match.Projection.Origins);
                return new ExperienceQueryTagMatch(
                    Tag: match.TargetTag.Name,
                    EvidenceScore: match.EvidenceScore,
                    Coefficient: match.Projection.MaximumCoefficient,
                    Contribution: match.BaseContribution,
                    IsDirect: isDirect,
                    FromQueryTags: origins);
            })
            .ToImmutableArray();
        return itemTagMatches;
    }

    private static List<CandidateExperienceMatch> SortMatches(
        List<CandidateExperienceMatch> matches,
        bool hasTagFilter)
    {
        if (hasTagFilter)
        {
            return matches
                .OrderByDescending(static candidate => candidate.Match.TotalTagScore)
                .ThenByDescending(static candidate => candidate.Match.DirectTagScore)
                .ThenByDescending(static candidate => candidate.DateRange, DateRangeComparer.ByEnd)
                .ThenBy(static candidate => candidate.Match.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return matches
            .OrderByDescending(static candidate => candidate.DateRange, DateRangeComparer.ByEnd)
            .ThenBy(static candidate => candidate.Match.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static ImmutableArray<ExperienceQueryMatch> ApplyLimit(
        List<CandidateExperienceMatch> sorted,
        int? limit)
    {
        if (limit is { } maxCount && maxCount < sorted.Count)
        {
            return sorted
                .Take(maxCount)
                .Select(static candidate => candidate.Match)
                .ToImmutableArray();
        }

        return sorted
            .Select(static candidate => candidate.Match)
            .ToImmutableArray();
    }

    private static bool ContainsIgnoreCase(string text, string needle)
    {
        return text.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record CandidateExperienceMatch(
        ExperienceQueryMatch Match,
        DateRange DateRange);
}

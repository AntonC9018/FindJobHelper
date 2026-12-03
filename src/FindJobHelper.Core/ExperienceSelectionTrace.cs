using System.Collections.Immutable;
using System.Globalization;

namespace FindJobHelper.Core;

public enum ExperienceItemTraceOutcome
{
    Selected,
    OutsideConfiguredSections,
    NoTagMatches,
    BelowScoreLowerBound,
    ZeroItemBudget,
    ExclusionSetConflict,
    AdmissionPolicyRejected,
    SectionBudgetExhausted,
    NonPositiveMmrScore,
    Outranked,
}

public sealed record SelectionTraceTagMatch(
    string Tag,
    float EvidenceScore,
    float Coefficient,
    float BaseContribution,
    float DirectMatchBonus,
    float RelevanceContribution,
    bool IsDirect,
    ImmutableArray<string> RequiredTags);

public sealed record ExperienceItemTrace(
    int ItemIndex,
    string Text,
    ExperienceItemTraceOutcome Outcome,
    string? SelectionReason,
    string? DependencyOfText,
    string? RejectionDetail,
    float RawScore,
    float? ScoreLowerBound,
    MmrScoreBreakdown? ScoreBreakdown,
    ImmutableArray<SelectionTraceTagMatch> MatchedTags,
    ImmutableArray<ExperienceItemTag> AllTags,
    ItemRequirement Required,
    ImmutableArray<string> Urls = default);

public sealed record ExperienceListTrace(
    string Title,
    string Place,
    ExperienceType Type,
    string DateRange,
    string? Section,
    bool Included,
    bool IncludedAsEmptyHeading,
    int SelectedItemCount,
    int TotalItemCount,
    float AppliedRecencyBoost,
    string Summary,
    ImmutableArray<ExperienceItemTrace> Items,
    string? Description = null,
    ImmutableArray<string> Urls = default);

public sealed record SectionBudgetSummary(
    string Section,
    int RequestedMinimum,
    int RequestedMaximum,
    int ActualCount,
    int RemainingMaximumBudget,
    float ScoreLowerBound);

public sealed record ExperienceSelectionTraceFilter
{
    public string? ExperienceText { get; init; }

    public ImmutableArray<string> Tags { get; init; } = [];

    /// <summary>
    /// When <see langword="true"/> (the default), <see cref="Tags"/> expands through
    /// the tag graph to include related tags.
    /// </summary>
    public bool IncludeRelatedTags { get; init; } = true;

    public string? Text { get; init; }

    public bool OnlyExcluded { get; init; }
}

public sealed record ExperienceSelectionTrace(
    bool LayoutEvaluated,
    string? LayoutValidationError,
    ImmutableArray<SectionBudgetSummary> Budgets,
    ImmutableArray<ExperienceListTrace> Experiences)
{
    public static ExperienceSelectionTrace Empty { get; } = new(
        LayoutEvaluated: false,
        LayoutValidationError: null,
        Budgets: [],
        Experiences: []);

    public ExperienceSelectionTrace Filter(
        ExperienceSelectionTraceFilter filter,
        TagsDatabase tagsDatabase)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(tagsDatabase);

        var experienceQuery = ExperienceQueryEngine.NormalizeText(filter.ExperienceText);
        var textQuery = ExperienceQueryEngine.NormalizeText(filter.Text);
        var normalizedTags = ExperienceQueryEngine.NormalizeTags(filter.Tags);
        var hasTagFilter = !normalizedTags.IsEmpty;
        var filterTags = ExperienceQueryEngine.BuildQueryWeightedTags(
            tagsDatabase: tagsDatabase,
            tagNames: normalizedTags,
            includeRelatedTags: filter.IncludeRelatedTags);

        var filteredExperiences = ImmutableArray.CreateBuilder<ExperienceListTrace>();
        foreach (var experience in Experiences)
        {
            if (experienceQuery is not null)
            {
                if (!MatchesExperienceTitleOrPlace(experience, experienceQuery))
                {
                    continue;
                }
            }

            var headerMatchesText = false;
            if (textQuery is not null)
            {
                headerMatchesText = ExperienceHeaderMatchesText(experience, textQuery);
            }

            var filteredItems = FilterItems(
                items: experience.Items,
                filterTags: filterTags,
                hasTagFilter: hasTagFilter,
                textQuery: textQuery,
                headerMatchesText: headerMatchesText,
                onlyExcluded: filter.OnlyExcluded);

            if (ShouldIncludeExperience(
                    experience: experience,
                    filteredItems: filteredItems,
                    hasTagFilter: hasTagFilter,
                    textQuery: textQuery,
                    headerMatchesText: headerMatchesText,
                    onlyExcluded: filter.OnlyExcluded))
            {
                filteredExperiences.Add(experience with
                {
                    Items = filteredItems,
                });
            }
        }

        return this with
        {
            Experiences = filteredExperiences.DrainToImmutable(),
        };
    }

    internal static string DescribeExperienceOutcome(
        string? section,
        bool included,
        bool includedAsEmptyHeading,
        int selectedItemCount,
        int totalItemCount,
        ImmutableArray<ExperienceItemTrace> items)
    {
        if (section is null)
        {
            return "Excluded: experience type does not match any configured CV section.";
        }

        if (included)
        {
            if (!includedAsEmptyHeading)
            {
                return $"Included in '{section}' with {selectedItemCount} of {totalItemCount} item(s).";
            }
        }

        var reasonSummary = SummarizeExclusionReasons(items);
        if (includedAsEmptyHeading)
        {
            if (reasonSummary.Length > 0)
            {
                return $"Included in '{section}' as heading only (0 of {totalItemCount} items selected; {reasonSummary}).";
            }

            return $"Included in '{section}' as heading only (0 items).";
        }

        if (totalItemCount == 0)
        {
            return $"Excluded from '{section}': experience has no items.";
        }

        return $"Excluded from '{section}' (0 of {totalItemCount} items selected; {reasonSummary}).";
    }

    private static string SummarizeExclusionReasons(ImmutableArray<ExperienceItemTrace> items)
    {
        var counts = items
            .Where(static item => item.Outcome != ExperienceItemTraceOutcome.Selected)
            .GroupBy(static item => item.Outcome)
            .OrderByDescending(static group => group.Count())
            .ThenBy(static group => group.Key)
            .Select(static group => FormatOutcomeCount(group.Key, group.Count()))
            .ToArray();
        return string.Join(separator: ", ", values: counts);
    }

    private static string FormatOutcomeCount(ExperienceItemTraceOutcome outcome, int count)
    {
        var label = outcome switch
        {
            ExperienceItemTraceOutcome.OutsideConfiguredSections => "outside configured sections",
            ExperienceItemTraceOutcome.NoTagMatches => "no matching tags",
            ExperienceItemTraceOutcome.BelowScoreLowerBound => "below score lower bound",
            ExperienceItemTraceOutcome.ZeroItemBudget => "section item budget is 0",
            ExperienceItemTraceOutcome.ExclusionSetConflict => "blocked by exclusion set",
            ExperienceItemTraceOutcome.AdmissionPolicyRejected => "rejected by page layout",
            ExperienceItemTraceOutcome.SectionBudgetExhausted => "section item budget exhausted",
            ExperienceItemTraceOutcome.NonPositiveMmrScore => "non-positive MMR score",
            ExperienceItemTraceOutcome.Outranked => "outranked before selection stopped",
            _ => outcome.ToString(),
        };
        var countText = count.ToString(CultureInfo.InvariantCulture);
        return $"{countText} {label}";
    }

    private static bool MatchesExperienceTitleOrPlace(ExperienceListTrace experience, string query)
    {
        if (experience.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (experience.Place.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool ExperienceHeaderMatchesText(ExperienceListTrace experience, string query)
    {
        if (MatchesExperienceTitleOrPlace(experience, query))
        {
            return true;
        }

        if (experience.Description is not null)
        {
            if (experience.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (!experience.Urls.IsDefaultOrEmpty)
        {
            foreach (var url in experience.Urls)
            {
                if (url.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ImmutableArray<ExperienceItemTrace> FilterItems(
        ImmutableArray<ExperienceItemTrace> items,
        WeightedTags filterTags,
        bool hasTagFilter,
        string? textQuery,
        bool headerMatchesText,
        bool onlyExcluded)
    {
        var result = ImmutableArray.CreateBuilder<ExperienceItemTrace>();
        foreach (var item in items)
        {
            if (onlyExcluded)
            {
                if (item.Outcome == ExperienceItemTraceOutcome.Selected)
                {
                    continue;
                }
            }

            if (hasTagFilter)
            {
                var tagRefs = item.AllTags
                    .Select(static itemTag =>
                    {
                        var tag = new Tag(itemTag.Tag);
                        return new TagReference(tag, itemTag.Score);
                    })
                    .ToImmutableArray();
                var matches = filterTags.Match(tagRefs);
                if (matches.IsEmpty)
                {
                    continue;
                }
            }

            if (textQuery is not null)
            {
                if (!headerMatchesText)
                {
                    if (!TraceItemMatchesText(item, textQuery))
                    {
                        continue;
                    }
                }
            }

            result.Add(item);
        }

        return result.DrainToImmutable();
    }

    private static bool TraceItemMatchesText(ExperienceItemTrace item, string query)
    {
        if (item.Text.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!item.Urls.IsDefaultOrEmpty)
        {
            foreach (var url in item.Urls)
            {
                if (url.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        foreach (var tagRef in item.AllTags)
        {
            if (tagRef.Tag.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ShouldIncludeExperience(
        ExperienceListTrace experience,
        ImmutableArray<ExperienceItemTrace> filteredItems,
        bool hasTagFilter,
        string? textQuery,
        bool headerMatchesText,
        bool onlyExcluded)
    {
        if (onlyExcluded)
        {
            var allItemsSelected = experience.SelectedItemCount == experience.TotalItemCount;
            if (experience.Included)
            {
                if (allItemsSelected)
                {
                    return false;
                }
            }
        }

        if (hasTagFilter)
        {
            if (filteredItems.Length > 0)
            {
                return true;
            }

            return false;
        }

        if (textQuery is not null)
        {
            if (headerMatchesText)
            {
                return true;
            }

            if (filteredItems.Length > 0)
            {
                return true;
            }

            return false;
        }

        if (onlyExcluded)
        {
            if (!experience.Included)
            {
                return true;
            }

            if (filteredItems.Length > 0)
            {
                return true;
            }

            return false;
        }

        return true;
    }
}

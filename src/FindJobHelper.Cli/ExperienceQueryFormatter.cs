using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommandDotNet;
using CommandDotNet.TypeDescriptors;
using FindJobHelper.Core;

public enum QueryOutputFormat
{
    Text,
    Json,
}

internal sealed class QueryOutputFormatTypeDescriptor :
    IArgumentTypeDescriptor,
    IAllowedValuesTypeDescriptor
{
    private static readonly HashSet<string> AllowedValues =
        new(["text", "json"], StringComparer.OrdinalIgnoreCase);

    public bool CanSupport(Type type) => type == typeof(QueryOutputFormat);

    public string GetDisplayName(IArgument argument) => nameof(QueryOutputFormat);

    public object ParseString(IArgument argument, string value)
    {
        if (string.Equals(a: value, b: "text", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return QueryOutputFormat.Text;
        }

        if (string.Equals(a: value, b: "json", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return QueryOutputFormat.Json;
        }

        throw new FormatException();
    }

    public IEnumerable<string> GetAllowedValues(IArgument argument) => AllowedValues;
}

internal sealed class ExperienceTypeDescriptor :
    IArgumentTypeDescriptor,
    IAllowedValuesTypeDescriptor
{
    private static readonly HashSet<string> AllowedValues =
        new(Enum.GetNames<ExperienceType>(), StringComparer.OrdinalIgnoreCase);

    public bool CanSupport(Type type) => type == typeof(ExperienceType);

    public string GetDisplayName(IArgument argument) => nameof(ExperienceType);

    public object ParseString(IArgument argument, string value)
    {
        if (Enum.TryParse<ExperienceType>(value, ignoreCase: true, out var parsed))
        {
            if (Enum.IsDefined(parsed))
            {
                return parsed;
            }
        }

        throw new FormatException();
    }

    public IEnumerable<string> GetAllowedValues(IArgument argument) => AllowedValues;
}

internal static class ExperienceQueryFormatter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
        },
    };

    public static string FormatQuery(ExperienceQueryResult result, QueryOutputFormat format)
    {
        if (format == QueryOutputFormat.Json)
        {
            return JsonSerializer.Serialize(result, JsonOptions);
        }

        return FormatQueryText(result);
    }

    public static string FormatTrace(ExperienceSelectionTrace trace, QueryOutputFormat format)
    {
        if (format == QueryOutputFormat.Json)
        {
            return JsonSerializer.Serialize(trace, JsonOptions);
        }

        return FormatTraceText(trace);
    }

    private static string FormatQueryText(ExperienceQueryResult result)
    {
        var sb = new StringBuilder();
        AppendQueryHeader(sb, result);

        if (result.Matches.IsEmpty)
        {
            sb.AppendLine("No matching experiences found.");
            return sb.ToString();
        }

        foreach (var match in result.Matches)
        {
            sb.AppendLine();
            var header = FormatExperienceHeader(
                title: match.Title,
                place: match.Place,
                type: match.Type,
                dateRange: match.DateRange);
            if (!result.QueriedTags.IsEmpty)
            {
                var scoreText = FormatScore(match.TotalTagScore);
                var directText = FormatScore(match.DirectTagScore);
                sb.AppendLine($"{header} [score={scoreText}, direct={directText}, items={match.Items.Length}/{match.TotalItemCount}]");
            }
            else
            {
                sb.AppendLine($"{header} [items={match.Items.Length}/{match.TotalItemCount}]");
            }

            if (match.MatchedTextInHeader)
            {
                sb.AppendLine("  (header matched text query)");
            }

            if (!string.IsNullOrWhiteSpace(match.Description))
            {
                sb.AppendLine($"  Description: {match.Description}");
            }

            foreach (var item in match.Items)
            {
                AppendQueryItem(sb, item, hasTagFilter: !result.QueriedTags.IsEmpty);
            }
        }

        return sb.ToString();
    }

    private static void AppendQueryHeader(StringBuilder sb, ExperienceQueryResult result)
    {
        var filters = new List<string>();
        if (!result.QueriedTags.IsEmpty)
        {
            var tagList = string.Join(separator: ", ", values: result.QueriedTags);
            var relatedMode = result.IncludeRelatedTags ? "related=on" : "related=off";
            var matchMode = result.MatchAllTags ? "match=all" : "match=any";
            filters.Add($"tags=[{tagList}] ({relatedMode}, {matchMode})");
        }

        if (result.Text is not null)
        {
            filters.Add($"text=\"{result.Text}\"");
        }

        if (result.Type is { } type)
        {
            filters.Add($"type={type}");
        }

        var filterSummary = filters.Count == 0
            ? "all experiences"
            : string.Join(separator: "; ", values: filters);
        sb.AppendLine(
            $"Matched {result.Matches.Length} of {result.TotalMatchingExperiences} experience(s) ({filterSummary}).");

        if (!result.ExpandedTags.IsEmpty)
        {
            var expanded = result.ExpandedTags
                .Select(static projection => FormatExpandedTag(projection))
                .ToArray();
            var expandedLine = string.Join(separator: ", ", values: expanded);
            sb.AppendLine($"Effective tags: {expandedLine}");
        }
    }

    private static string FormatExpandedTag(QueriedTagProjection projection)
    {
        var kind = projection.IsDirect ? "direct" : "related";
        var coeff = FormatScore(projection.Coefficient);
        return $"{projection.Tag} ({kind}, {coeff})";
    }

    private static void AppendQueryItem(
        StringBuilder sb,
        ExperienceQueryItemMatch item,
        bool hasTagFilter)
    {
        var tagParts = new List<string>();
        if (hasTagFilter)
        {
            var scoreText = FormatScore(item.TotalScore);
            tagParts.Add($"score={scoreText}");
            if (!item.MatchedTags.IsEmpty)
            {
                var matched = item.MatchedTags
                    .Select(static match => FormatQueryTagMatch(match))
                    .ToArray();
                var matchedJoined = string.Join(separator: ", ", values: matched);
                tagParts.Add($"matched=[{matchedJoined}]");
            }
        }

        if (item.MatchedText)
        {
            tagParts.Add("text-match");
        }

        if (item.Required != ItemRequirement.None)
        {
            tagParts.Add($"required={item.Required}");
        }

        var allTags = item.AllTags
            .Select(static tagRef => $"{tagRef.Tag}:{tagRef.Score.ToString(CultureInfo.InvariantCulture)}")
            .ToArray();
        if (allTags.Length > 0)
        {
            var allTagsJoined = string.Join(separator: ", ", values: allTags);
            tagParts.Add($"tags=[{allTagsJoined}]");
        }

        var suffix = string.Empty;
        if (tagParts.Count > 0)
        {
            var joinedParts = string.Join(separator: "; ", values: tagParts);
            suffix = $" ({joinedParts})";
        }

        sb.AppendLine($"  - [#{item.ItemIndex}] {item.Text}{suffix}");
    }

    private static string FormatQueryTagMatch(ExperienceQueryTagMatch match)
    {
        var contrib = FormatScore(match.Contribution);
        if (match.IsDirect)
        {
            return $"{match.Tag}={contrib}";
        }

        var origins = string.Join(separator: "/", values: match.FromQueryTags);
        return $"{match.Tag}={contrib} via {origins}";
    }

    private static string FormatTraceText(ExperienceSelectionTrace trace)
    {
        var sb = new StringBuilder();
        var layoutLabel = trace.LayoutEvaluated
            ? "evaluated (XeLaTeX page layout)"
            : "skipped (scoring/MMR/budgets only)";
        sb.AppendLine($"Selection trace — layout: {layoutLabel}");
        if (!string.IsNullOrWhiteSpace(trace.LayoutValidationError))
        {
            sb.AppendLine($"Layout validation notice: {trace.LayoutValidationError}");
        }

        if (!trace.Budgets.IsEmpty)
        {
            sb.AppendLine("Section budgets:");
            foreach (var budget in trace.Budgets)
            {
                var maxLabel = budget.RequestedMaximum == int.MaxValue
                    ? "unbounded"
                    : budget.RequestedMaximum.ToString(CultureInfo.InvariantCulture);
                var lowerBound = FormatScore(budget.ScoreLowerBound);
                sb.AppendLine(
                    $"  - {budget.Section}: selected={budget.ActualCount}, min={budget.RequestedMinimum}, max={maxLabel}, scoreLowerBound={lowerBound}");
            }
        }

        if (trace.Experiences.IsEmpty)
        {
            sb.AppendLine("No experiences matched the trace filter.");
            return sb.ToString();
        }

        foreach (var experience in trace.Experiences)
        {
            sb.AppendLine();
            var header = FormatExperienceHeader(
                title: experience.Title,
                place: experience.Place,
                type: experience.Type,
                dateRange: experience.DateRange);
            sb.AppendLine(header);
            sb.AppendLine($"  Status: {experience.Summary}");
            if (experience.AppliedRecencyBoost > 0)
            {
                var recencyText = FormatScore(experience.AppliedRecencyBoost);
                sb.AppendLine($"  Applied recency boost: {recencyText}");
            }

            foreach (var item in experience.Items)
            {
                AppendTraceItem(sb, item);
            }
        }

        return sb.ToString();
    }

    private static void AppendTraceItem(StringBuilder sb, ExperienceItemTrace item)
    {
        var outcomeLabel = FormatOutcome(item);
        var metrics = FormatTraceMetrics(item);
        sb.AppendLine($"  - [#{item.ItemIndex}] [{outcomeLabel}] {item.Text}");
        if (metrics.Length > 0)
        {
            sb.AppendLine($"      {metrics}");
        }

        if (!item.MatchedTags.IsEmpty)
        {
            var matched = item.MatchedTags
                .Select(static match => FormatTraceTagMatch(match))
                .ToArray();
            var matchedJoined = string.Join(separator: ", ", values: matched);
            sb.AppendLine($"      matched tags: {matchedJoined}");
        }
        else if (!item.AllTags.IsEmpty)
        {
            var itemTags = item.AllTags
                .Select(static tagRef => $"{tagRef.Tag}:{tagRef.Score.ToString(CultureInfo.InvariantCulture)}")
                .ToArray();
            var itemTagsJoined = string.Join(separator: ", ", values: itemTags);
            sb.AppendLine($"      item tags (0 matched): {itemTagsJoined}");
        }
    }

    private static string FormatOutcome(ExperienceItemTrace item)
    {
        if (item.Outcome == ExperienceItemTraceOutcome.Selected)
        {
            if (!string.IsNullOrWhiteSpace(item.DependencyOfText))
            {
                return $"Selected ({item.SelectionReason}; dependency of: {item.DependencyOfText})";
            }

            return $"Selected ({item.SelectionReason})";
        }

        if (!string.IsNullOrWhiteSpace(item.RejectionDetail))
        {
            return $"{item.Outcome}: {item.RejectionDetail}";
        }

        return item.Outcome.ToString();
    }

    private static string FormatTraceMetrics(ExperienceItemTrace item)
    {
        var parts = new List<string>();
        var rawText = FormatScore(item.RawScore);
        if (item.ScoreLowerBound is { } lowerBound && lowerBound > 0)
        {
            var boundText = FormatScore(lowerBound);
            parts.Add($"raw={rawText} (lowerBound={boundText})");
        }
        else
        {
            parts.Add($"raw={rawText}");
        }

        if (item.ScoreBreakdown is { } breakdown)
        {
            var mmrText = FormatScore(breakdown.NormalizedMmrScore);
            var relText = FormatScore(breakdown.WeightedRelevanceTerm);
            var simText = FormatScore(breakdown.WeightedSimilarityPenalty);
            var satText = FormatScore(breakdown.WeightedSaturationPenalty);
            if (breakdown.SelectionOrdinal > 0)
            {
                parts.Add($"ordinal=#{breakdown.SelectionOrdinal}");
            }

            parts.Add($"mmr={mmrText} (rel={relText}, -sim={simText}, -sat={satText})");
        }

        return string.Join(separator: "; ", values: parts);
    }

    private static string FormatTraceTagMatch(SelectionTraceTagMatch match)
    {
        var rel = FormatScore(match.RelevanceContribution);
        if (match.IsDirect)
        {
            return $"{match.Tag}={rel} (direct)";
        }

        var origins = string.Join(separator: "/", values: match.RequiredTags);
        return $"{match.Tag}={rel} (related via {origins})";
    }

    private static string FormatExperienceHeader(
        string title,
        string place,
        ExperienceType type,
        string dateRange)
    {
        if (string.IsNullOrWhiteSpace(place))
        {
            return $"{title} [{type}] ({dateRange})";
        }

        return $"{title} — {place} [{type}] ({dateRange})";
    }

    private static string FormatScore(float value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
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
                var safeDescription = SanitizeTerminalText(match.Description);
                sb.AppendLine($"  Description: {safeDescription}");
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
            var sanitizedTags = result.QueriedTags.Select(static tag => SanitizeTerminalText(tag));
            var tagList = string.Join(separator: ", ", values: sanitizedTags);
            var relatedMode = result.IncludeRelatedTags ? "related=on" : "related=off";
            var matchMode = result.MatchAllTags ? "match=all" : "match=any";
            filters.Add($"tags=[{tagList}] ({relatedMode}, {matchMode})");
        }

        if (result.Text is not null)
        {
            var safeText = SanitizeTerminalText(result.Text);
            filters.Add($"text=\"{safeText}\"");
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
        var safeTag = SanitizeTerminalText(projection.Tag);
        return $"{safeTag} ({kind}, {coeff})";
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
            .Select(static tagRef => $"{SanitizeTerminalText(tagRef.Tag)}:{tagRef.Score.ToString(CultureInfo.InvariantCulture)}")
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

        var safeItemText = SanitizeTerminalText(item.Text);
        sb.AppendLine($"  - [#{item.ItemIndex}] {safeItemText}{suffix}");
    }

    private static string FormatQueryTagMatch(ExperienceQueryTagMatch match)
    {
        var contrib = FormatScore(match.Contribution);
        var safeTag = SanitizeTerminalText(match.Tag);
        if (match.IsDirect)
        {
            return $"{safeTag}={contrib}";
        }

        var sanitizedOrigins = match.FromQueryTags.Select(static origin => SanitizeTerminalText(origin));
        var origins = string.Join(separator: "/", values: sanitizedOrigins);
        return $"{safeTag}={contrib} via {origins}";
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
            var safeValidationError = SanitizeTerminalText(trace.LayoutValidationError);
            sb.AppendLine($"Layout validation notice: {safeValidationError}");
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
                var safeSection = SanitizeTerminalText(budget.Section);
                sb.AppendLine(
                    $"  - {safeSection}: selected={budget.ActualCount}, min={budget.RequestedMinimum}, max={maxLabel}, scoreLowerBound={lowerBound}");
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
            var safeSummary = SanitizeTerminalText(experience.Summary);
            sb.AppendLine($"  Status: {safeSummary}");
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
        var outcomeLabel = SanitizeTerminalText(FormatOutcome(item));
        var metrics = SanitizeTerminalText(FormatTraceMetrics(item));
        var safeItemText = SanitizeTerminalText(item.Text);
        sb.AppendLine($"  - [#{item.ItemIndex}] [{outcomeLabel}] {safeItemText}");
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
                .Select(static tagRef => $"{SanitizeTerminalText(tagRef.Tag)}:{tagRef.Score.ToString(CultureInfo.InvariantCulture)}")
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
        var safeTag = SanitizeTerminalText(match.Tag);
        if (match.IsDirect)
        {
            return $"{safeTag}={rel} (direct)";
        }

        var sanitizedOrigins = match.RequiredTags.Select(static origin => SanitizeTerminalText(origin));
        var origins = string.Join(separator: "/", values: sanitizedOrigins);
        return $"{safeTag}={rel} (related via {origins})";
    }

    private static string FormatExperienceHeader(
        string title,
        string place,
        ExperienceType type,
        string dateRange)
    {
        var safeTitle = SanitizeTerminalText(title);
        var safeDateRange = SanitizeTerminalText(dateRange);
        if (string.IsNullOrWhiteSpace(place))
        {
            return $"{safeTitle} [{type}] ({safeDateRange})";
        }

        var safePlace = SanitizeTerminalText(place);
        return $"{safeTitle} — {safePlace} [{type}] ({safeDateRange})";
    }

    private static readonly Regex AnsiEscapeRegex = new(
        pattern: @"\x1B(?:\][^\x07\x1B]*(?:\x07|\x1B\\)|\[[0-?]*[ -/]*[@-~]|[@-Z\\-_])",
        options: RegexOptions.Compiled);

    private static string SanitizeTerminalText(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var withoutEscapes = AnsiEscapeRegex.Replace(input: value, replacement: string.Empty);
        var sb = new StringBuilder(withoutEscapes.Length);
        foreach (var ch in withoutEscapes)
        {
            if (char.IsControl(ch))
            {
                sb.Append(' ');
                continue;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static string FormatScore(float value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}

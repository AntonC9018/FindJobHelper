using System.Collections.Immutable;
using CodegenCS;
using FindJobHelper.Configuration;
using FindJobHelper.Core;
using FindJobHelper.Core.Helper;
using static FindJobHelper.Core.Helper.DiagnosticFormatting;

namespace FindJobHelper.CVGeneration;

public enum CvMarkdownRenderMode
{
    Clean,
    Annotated,
}

public static class CvMarkdownRenderer
{
    public static void Render(
        CvDataModel model,
        CvMarkdownRenderMode mode,
        IProgressReporter progress,
        ICodegenTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(writer);
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported Markdown render mode.");
        }

        var totalWorkUnits = GetWorkUnitCount(model);
        var completedWorkUnits = 0;
        progress.Report(new(
            CompletedWorkUnits: completedWorkUnits,
            TotalWorkUnits: totalWorkUnits,
            Detail: "Creating Markdown files"));
        var blocks = new List<FormattableString>
        {
            $$"""
            # {{Text(model.Name.First)}} {{Text(model.Name.Last)}}

            {{Text(model.Profession.Value)}}
            """,
        };
        ReportBlock("Creating Markdown files — document header");

        if (HasMetadata(model))
        {
            var metadata = RenderMetadata(model);
            blocks.Add(metadata);
        }
        ReportBlock("Creating Markdown files — metadata");
        if (model.Summary is not null)
        {
            blocks.Add($$"""
                ## Summary

                {{model.Summary.ToMarkdownString()}}
                """);
        }
        ReportBlock("Creating Markdown files — summary");

        foreach (var section in model.SectionOrder)
        {
            if (!CvLatexFragmentRenderer.IsSectionEmpty(section, model))
            {
                var renderedSection = RenderSection(section, model, mode);
                blocks.Add(renderedSection);
            }
            ReportBlock("Creating Markdown files — section");
        }

        var footer = RenderFooter(model);
        if (footer is not null)
        {
            blocks.Add(footer);
        }
        ReportBlock("Creating Markdown files — footer");

        FormattableString document =
            $"{blocks.Render(RenderEnumerableOptions.LineBreaksWithSpacer)}";
        writer.WriteLine(document);

        void ReportBlock(string detail)
        {
            completedWorkUnits++;
            progress.Report(new(
                CompletedWorkUnits: completedWorkUnits,
                TotalWorkUnits: totalWorkUnits,
                Detail: detail));
        }
    }

    public static int GetWorkUnitCount(CvDataModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return checked(model.SectionOrder.Length + 5);
    }

    private static bool HasMetadata(CvDataModel model)
    {
        if (!model.CategorizedInfos.IsEmpty)
        {
            return true;
        }

        if (!model.CategorizedInfoLists.IsEmpty)
        {
            return true;
        }

        return false;
    }

    private static FormattableString RenderMetadata(CvDataModel model)
    {
        var items = model.CategorizedInfos
            .Select(RenderMetadataItem)
            .Concat(model.CategorizedInfoLists.Select(RenderMetadataList));
        return $"{items.Render(RenderEnumerableOptions.LineBreaksWithoutSpacer)}";
    }

    private static FormattableString RenderMetadataItem(CategorizedInfo info) =>
        $"**{Text(info.Category.DisplayName)}:** {CategoryValue(info.Category, info.Value)}";

    private static FormattableString RenderMetadataList(CategorizedInfoList list)
    {
        var values = string.Join(
            ", ",
            list.Values.Select(value => CategoryValue(list.Category, value)));
        return $"**{Text(list.Category.DisplayName)}:** {values}";
    }

    private static FormattableString RenderSection(
        Section section,
        CvDataModel model,
        CvMarkdownRenderMode mode)
    {
        var contents = model.DispatchSection(
            section,
            renderLanguages: RenderLanguages,
            renderEvents: events => RenderEvents(events, mode));
        return $$"""
            ## {{section.ToDisplayString()}}

            {{contents}}
            """;
    }

    private static FormattableString RenderLanguages(
        ImmutableArray<LanguageProficiencyInfo> languages)
    {
        var items = languages.Select(static language =>
        {
            var skills = RenderLanguageSkills(language.Skills);
            var languageName = Text(language.Language.Name);
            var proficiency = Text(language.GeneralProficiencyLevel.Value);
            return (FormattableString)
                $"- **{languageName}:** {proficiency}{skills}";
        });
        return $"{items.Render(RenderEnumerableOptions.LineBreaksWithoutSpacer)}";

        static string RenderLanguageSkills(ImmutableArray<LanguageSkill> skills)
        {
            if (skills.IsEmpty)
            {
                return string.Empty;
            }

            var renderedSkills = skills.Select(static skill => Text(skill.Text));
            var joinedSkills = string.Join(", ", renderedSkills);
            return $" · {joinedSkills}";
        }
    }

    private static FormattableString RenderEvents(
        ImmutableArray<Event> events,
        CvMarkdownRenderMode mode)
    {
        var items = events.Select(@event => RenderEvent(@event, mode));
        return $"{items.Render(RenderEnumerableOptions.LineBreaksWithSpacer)}";
    }

    private static FormattableString RenderEvent(
        Event @event,
        CvMarkdownRenderMode mode)
    {
        return mode switch
        {
            CvMarkdownRenderMode.Clean => RenderCleanEvent(@event),
            CvMarkdownRenderMode.Annotated => RenderAnnotatedEvent(@event),
            _ => throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                "Unsupported Markdown render mode."),
        };
    }

    private static FormattableString RenderCleanEvent(Event @event)
    {
        var blocks = new List<FormattableString>
        {
            $"### {Text(@event.Title)}",
        };

        var place = FormatEventPlace(@event.Place);
        blocks.Add($"*{Text(@event.DateRange)}{place}*");

        if (@event.Text is not null)
        {
            blocks.Add($"{@event.Text.ToMarkdownString()}");
        }

        var bullets = @event.SubItems
            .Select(RenderCleanSubItem)
            .ToList();
        if (!@event.Urls.IsEmpty)
        {
            var links = string.Join(
                " | ",
                @event.Urls.Select(static url => Autolink(url.Value)));
            bullets.Add($"- **Links:** {links}");
        }
        if (bullets.Count > 0)
        {
            blocks.Add($"{bullets.Render(RenderEnumerableOptions.LineBreaksWithoutSpacer)}");
        }

        return $"{blocks.Render(RenderEnumerableOptions.LineBreaksWithSpacer)}";
    }

    private static FormattableString RenderAnnotatedEvent(Event @event)
    {
        var blocks = new List<FormattableString>
        {
            $"### {Text(@event.Title)}",
            $"{FormatDiagnosticDetails(FormatEventMetrics(@event.DebugInfo))}",
        };

        var place = FormatEventPlace(@event.Place);
        blocks.Add($"*{Text(@event.DateRange)}{place}*");

        if (@event.Text is not null)
        {
            blocks.Add($"{@event.Text.ToMarkdownString()}");
        }

        var bullets = @event.SubItems
            .Select(RenderAnnotatedSubItem)
            .ToList();
        if (!@event.Urls.IsEmpty)
        {
            var links = string.Join(
                " | ",
                @event.Urls.Select(static url => Autolink(url.Value)));
            bullets.Add($"- **Links:** {links}");
        }
        if (bullets.Count > 0)
        {
            blocks.Add($"{bullets.Render(RenderEnumerableOptions.LineBreaksWithoutSpacer)}");
        }

        return $"{blocks.Render(RenderEnumerableOptions.LineBreaksWithSpacer)}";
    }

    private static string FormatEventPlace(Place place)
    {
        if (place.IsPersonal)
        {
            return string.Empty;
        }

        var formattedPlace = Text(place.Name);
        return $" · {formattedPlace}";
    }

    private static FormattableString RenderCleanSubItem(SubEvent item)
    {
        var content = item.Text.ToMarkdownString();
        return $"- {content}";
    }

    private static FormattableString RenderAnnotatedSubItem(SubEvent item)
    {
        return $"""
            - {FormatDiagnosticDetails(FormatBulletMetrics(item))}

              {item.Text.ToMarkdownString()}
            """;
    }

    private static FormattableString? RenderFooter(CvDataModel model)
    {
        var links = new List<string>(2);
        if (!model.Website.IsNull)
        {
            var websiteLink = Autolink(model.Website.Value!);
            links.Add(websiteLink);
        }
        if (!model.GitHub.IsNull)
        {
            var gitHubLink = Autolink(model.GitHub.Value!);
            links.Add(gitHubLink);
        }
        if (links.Count == 0)
        {
            return null;
        }

        return (FormattableString) $"{string.Join(" · ", links)}";
    }

    private static string FormatEventMetrics(SelectionDebugInfo debugInfo)
    {
        var rankScore = FormatScore(debugInfo.Score);
        var rawScore = FormatScore(debugInfo.RawScore);
        var lines = new List<string>
        {
            $"rank: {rankScore}",
            $"raw: {rawScore}",
        };
        AppendCoverage(lines, debugInfo.RequirementCoverage);
        AppendMatches(lines, debugInfo.TagMatches);
        return string.Join("\n", lines);
    }

    private static string FormatBulletMetrics(SubEvent item)
    {
        var debugInfo = item.DebugInfo;
        var lines = new List<string>();
        if (debugInfo.MmrScoreBreakdown is not { } breakdown)
        {
            var rankScore = FormatScore(debugInfo.Score);
            var rawScore = FormatScore(debugInfo.RawScore);
            lines.Add($"rank: {rankScore}");
            lines.Add($"raw: {rawScore}");
        }
        else
        {
            var rankScore = FormatScore(breakdown.NormalizedMmrScore);
            var baseRelevance = FormatScore(breakdown.BaseRelevance);
            var directMatchBonus = FormatScore(breakdown.DirectMatchBonus);
            var recencyBonus = FormatScore(breakdown.RecencyBonus);
            var adjustedRelevance = FormatScore(breakdown.AdjustedPreMmrRelevance);
            var relevanceTerm = FormatSignedScore(breakdown.WeightedRelevanceTerm);
            var similarityPenalty = FormatSignedScore(-breakdown.WeightedSimilarityPenalty);
            var saturationPenalty = FormatSignedScore(-breakdown.WeightedSaturationPenalty);

            lines.Add($"rank: {rankScore}");
            lines.Add("relevance:");
            lines.Add($"  base: {baseRelevance}");
            lines.Add($"  direct match: {directMatchBonus}");
            lines.Add($"  recency: {recencyBonus}");
            lines.Add($"  adjusted: {adjustedRelevance}");
            lines.Add("MMR terms:");
            lines.Add($"  relevance: {relevanceTerm}");
            lines.Add($"  similarity: {similarityPenalty}");
            lines.Add($"  saturation: {saturationPenalty}");
        }

        AppendCoverage(lines, debugInfo.RequirementCoverage);
        AppendMatches(lines, debugInfo.TagMatches);
        return string.Join("\n", lines);
    }

    private static void AppendCoverage(
        List<string> lines,
        ImmutableArray<DebugRequirementCoverage> coverage)
    {
        if (coverage.IsEmpty)
        {
            return;
        }

        lines.Add("coverage (unboosted; used for similarity and saturation):");
        lines.AddRange(coverage.Select(x =>
            $"  {FormatRequirementLabel(x.Requirement)}: {FormatScore(x.Score)}"));
    }

    private static void AppendMatches(
        List<string> lines,
        ImmutableArray<DebugTagMatch> matches)
    {
        if (matches.IsEmpty)
        {
            return;
        }

        lines.Add("matches:");
        foreach (var match in matches)
        {
            var baseContribution = FormatScore(match.BaseContribution);
            var directContribution = FormatScore(match.DirectContribution);
            var directMatchBonus = FormatScore(match.DirectMatchBonus);
            var finalRelevance = FormatScore(match.RelevanceContribution);

            lines.Add($"  {match.TargetTag.Name}:");
            lines.Add($"    base contribution: {baseContribution}");
            lines.Add($"    direct contribution: {directContribution}");
            lines.Add($"    direct match bonus: {directMatchBonus}");
            lines.Add($"    final relevance: {finalRelevance}");
            if (match.Origins.IsEmpty)
            {
                continue;
            }

            var bestContribution = match.Origins.Max(static x => x.Contribution);
            var bestOrigins = match.Origins
                .Where(x => x.Contribution == bestContribution)
                .ToImmutableArray();
            var additionalOrigins = match.Origins
                .Where(x => x.Contribution != bestContribution)
                .ToImmutableArray();

            var bestOriginHeading = bestOrigins.Length == 1
                ? "    best requirement origin (unboosted):"
                : "    best requirement origins (unboosted):";
            lines.Add(bestOriginHeading);
            var bestOriginLines = bestOrigins.Select(FormatOriginLine);
            lines.AddRange(bestOriginLines);

            if (!additionalOrigins.IsEmpty)
            {
                lines.Add("    additional requirement origins (unboosted):");
                var additionalOriginLines = additionalOrigins.Select(FormatOriginLine);
                lines.AddRange(additionalOriginLines);
            }
        }
    }

    private static string FormatOriginLine(DebugTagMatchOrigin origin)
    {
        var label = FormatRequirementLabel(origin.Requirement);
        var contribution = FormatOriginContribution(origin);
        return $"      {label}: {contribution}";
    }

    private static string FormatOriginContribution(DebugTagMatchOrigin origin)
    {
        var directSuffix = origin.IsDirect ? " (direct)" : "";
        return $"{FormatScore(origin.Contribution)}{directSuffix}";
    }

    private static string FormatFencedBlock(string contents) =>
        $"```text\n{contents}\n```";

    private static string FormatDiagnosticDetails(string contents)
    {
        var fencedBlock = FormatFencedBlock(contents);
        return $"<details>\n<summary>Diagnostics</summary>\n\n{fencedBlock}\n</details>";
    }

    private static string FormatRequirementLabel(RequiredTagGroup requirement) =>
        requirement.ConfiguredTags[0].Tag.Name;

    private static string CategoryValue(Category category, RegularString value)
    {
        var renderedValue = category.IsUrl ? Autolink(value.Value) : Text(value);
        return renderedValue;
    }

    private static string Autolink(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            throw InvalidMarkdownAutolinkUrlException.Create(
                url: value,
                paramName: nameof(value));
        }
        return $"<{uri.AbsoluteUri}>";
    }

    private static string Text(RegularString value) => Text(value.Value);

    private static string Text<T>(T value)
        where T : ISpanFormattable =>
        Text($"{value}");

    private static string Text(string value) =>
        MarkdownConverter.ToMarkdownStructuralText(value);
}

internal sealed class InvalidMarkdownAutolinkUrlException : ArgumentException
{
    private InvalidMarkdownAutolinkUrlException(
        string url,
        string message,
        string paramName)
        : base(message: message, paramName: paramName)
    {
        Url = url;
    }

    public string Url { get; }

    public static InvalidMarkdownAutolinkUrlException Create(
        string url,
        string paramName)
    {
        var message = $"The given URL '{url}' must be absolute.";
        return new(url: url, message: message, paramName: paramName);
    }
}

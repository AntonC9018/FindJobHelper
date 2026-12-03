using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace FindJobHelper.WebUi;

/// <summary>Recruiter block of <c>metadata.json</c>. Present when name or profile url is set.</summary>
public sealed record RecruiterMetadata(
    string? Name,
    string? Title,
    string? ProfileUrl,
    string? Location,
    string? Notes)
{
    public bool IsPresent
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(ProfileUrl))
            {
                return true;
            }

            return false;
        }
    }
}

/// <summary>
/// Agent-written per-folder contract ingested by Refresh. Unknown properties
/// are ignored; key aliases accept snake_case/camelCase variants; <see cref="State"/>
/// is always a canonical wire name.
/// </summary>
public sealed record ApplicationMetadata(
    string? Nr,
    string Title,
    string Company,
    string? CompanyUrl,
    string? JobUrl,
    string? SourceUrl,
    string? RequisitionId,
    string State,
    string? StateNote,
    RecruiterMetadata? Recruiter)
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static bool TryParse(
        string json,
        [NotNullWhen(true)] out ApplicationMetadata? metadata,
        [NotNullWhen(false)] out string? error)
    {
        metadata = null;
        error = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, ParseOptions);
        }
        catch (JsonException ex)
        {
            error = $"Invalid JSON: {ex.Message}";
            return false;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "metadata.json must contain a JSON object.";
                return false;
            }

            var properties = IndexProperties(document.RootElement);
            var title = ReadText(properties, "title") ?? string.Empty;
            var company = ReadText(properties, "company") ?? string.Empty;
            var companyUrl = ReadText(properties, "company_url", "companyUrl");
            var jobUrl = ReadText(properties, "job_url", "jobUrl");
            var sourceUrl = ReadText(properties, "source_url", "sourceUrl");
            var requisitionId = ReadText(properties, "requisition_id", "requisitionId");
            var rawState = ReadText(properties, "state", "status");
            var derived = ApplicationStateExtensions.DeriveFromStatus(rawState);
            var explicitNote = ReadText(properties, "state_note", "stateNote", "note");
            var rawNote = explicitNote ?? derived.Note;
            var canonical = Canonicalize(state: derived.State, rawState: rawState, note: rawNote);
            var recruiter = ReadRecruiter(properties);
            var nr = ReadNr(properties);
            var wireState = canonical.State.ToWireName();
            metadata = new ApplicationMetadata(
                Nr: nr,
                Title: title,
                Company: company,
                CompanyUrl: companyUrl,
                JobUrl: jobUrl,
                SourceUrl: sourceUrl,
                RequisitionId: requisitionId,
                State: wireState,
                StateNote: canonical.Note,
                Recruiter: recruiter);
            return true;
        }
    }

    public static string PatchStateJson(string json, string stateWireName, string? note)
    {
        return JsoncStatePatcher.PatchState(
            json: json,
            stateWireName: stateWireName,
            note: note);
    }

    private static DerivedApplicationState Canonicalize(
        ApplicationState state,
        string? rawState,
        string? note)
    {
        if (state != ApplicationState.NotApplicable)
        {
            return new DerivedApplicationState(State: state, Note: note);
        }

        var legacyText = rawState;
        if (string.IsNullOrWhiteSpace(legacyText))
        {
            legacyText = note;
        }

        return ApplicationStateExtensions.PromoteLegacyNotApplicable(
            raw: legacyText,
            note: note);
    }

    private static RecruiterMetadata? ReadRecruiter(Dictionary<string, JsonElement> properties)
    {
        if (!properties.TryGetValue("recruiter", out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var recruiterProperties = IndexProperties(element);
        var name = ReadText(recruiterProperties, "name");
        var title = ReadText(recruiterProperties, "title", "headline");
        var profileUrl = ReadText(recruiterProperties, "profile_url", "profileUrl", "url");
        var location = ReadText(recruiterProperties, "location");
        var notes = ReadText(recruiterProperties, "notes", "note");
        return new RecruiterMetadata(
            Name: name,
            Title: title,
            ProfileUrl: profileUrl,
            Location: location,
            Notes: notes);
    }

    private static string? ReadNr(Dictionary<string, JsonElement> properties)
    {
        return ReadText(properties, "nr", "number");
    }

    private static string? ReadText(Dictionary<string, JsonElement> properties, params string[] names)
    {
        foreach (var name in names)
        {
            if (!properties.TryGetValue(name, out var element))
            {
                continue;
            }

            if (element.ValueKind == JsonValueKind.String)
            {
                var normalized = Normalize(element.GetString());
                if (normalized is not null)
                {
                    return normalized;
                }

                return null;
            }

            if (element.ValueKind == JsonValueKind.Number)
            {
                return element.GetRawText();
            }
        }

        return null;
    }

    private static Dictionary<string, JsonElement> IndexProperties(JsonElement element)
    {
        var index = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            index[property.Name] = property.Value;
        }

        return index;
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}

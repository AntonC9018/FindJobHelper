namespace FindJobHelper.WebUi;

public enum ApplicationState
{
    Added,
    Generated,
    Sent,
    FollowedUp,
    Interview,
    Rejection,
    Closed,
    NotApplicable,
    Other,
}

public readonly record struct DerivedApplicationState(ApplicationState State, string? Note);

public static class ApplicationStateExtensions
{
    /// <summary>
    /// Every wire name in pipeline order: what got produced, then what
    /// happened to it. The UI renders the filters in this order and the API
    /// error quotes it, so it doubles as the canonical vocabulary listing.
    /// </summary>
    public static IReadOnlyList<string> AllWireNames { get; } =
    [
        "added",
        "generated",
        "sent",
        "followed-up",
        "interview",
        "rejection",
        "closed",
        "n/a",
        "other",
    ];

    public static string ToWireName(this ApplicationState state)
    {
        return state switch
        {
            ApplicationState.Added => "added",
            ApplicationState.Generated => "generated",
            ApplicationState.Sent => "sent",
            ApplicationState.FollowedUp => "followed-up",
            ApplicationState.Interview => "interview",
            ApplicationState.Rejection => "rejection",
            ApplicationState.Closed => "closed",
            ApplicationState.NotApplicable => "n/a",
            ApplicationState.Other => "other",
            _ => throw new ArgumentOutOfRangeException(
                paramName: nameof(state),
                actualValue: state,
                message: null),
        };
    }

    public static string ToEventType(this ApplicationState state)
    {
        return state switch
        {
            ApplicationState.Generated => "generated",
            ApplicationState.Sent => "sent",
            ApplicationState.FollowedUp => "followed-up",
            ApplicationState.Interview => "interview",
            ApplicationState.Rejection => "rejection",
            ApplicationState.Closed => "closed",
            _ => "state_changed",
        };
    }

    public static bool TryParseWireName(string value, out ApplicationState state)
    {
        var normalized = value.Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "added":
                state = ApplicationState.Added;
                return true;
            case "generated":
                state = ApplicationState.Generated;
                return true;
            case "sent":
                state = ApplicationState.Sent;
                return true;
            case "followed-up":
            case "followed up":
            case "followup":
                state = ApplicationState.FollowedUp;
                return true;
            case "interview":
            case "interviewing":
            case "interviewed":
                state = ApplicationState.Interview;
                return true;
            case "rejection":
            case "rejected":
            case "reject":
                state = ApplicationState.Rejection;
                return true;
            case "closed":
            case "close":
                state = ApplicationState.Closed;
                return true;
            case "n/a":
            case "na":
            case "not-applicable":
                state = ApplicationState.NotApplicable;
                return true;
            case "other":
                state = ApplicationState.Other;
                return true;
            default:
                state = default;
                return false;
        }
    }

    /// <summary>
    /// Renders the canonical <c>status</c> column value: the state token plus
    /// an optional parenthesized note.
    /// </summary>
    public static string ToStatusText(this ApplicationState state, string? note)
    {
        var wireName = state.ToWireName();
        var trimmedNote = note?.Trim();
        if (string.IsNullOrEmpty(trimmedNote))
        {
            return wireName;
        }

        return $"{wireName} ({trimmedNote})";
    }

    /// <summary>
    /// Derives the display state from the free-form <c>status</c> text written
    /// by agents or the user.
    /// </summary>
    public static DerivedApplicationState DeriveFromStatus(string? rawStatus)
    {
        var raw = rawStatus?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new DerivedApplicationState(State: ApplicationState.Added, Note: null);
        }

        var lowered = raw.ToLowerInvariant();
        if (TryParseWireName(lowered, out var exactState))
        {
            var extractedNote = ExtractNote(raw);
            return new DerivedApplicationState(State: exactState, Note: extractedNote);
        }

        if (lowered.StartsWith("n/a", StringComparison.Ordinal))
        {
            return PromoteLegacyNotApplicable(raw: raw, note: raw);
        }

        if (StartsWithAny(lowered, ["cv generated", "generated"]))
        {
            return new DerivedApplicationState(State: ApplicationState.Generated, Note: null);
        }

        if (StartsWithAny(lowered, ["sent", "applied", "https://", "mail seems broken"]))
        {
            return new DerivedApplicationState(State: ApplicationState.Sent, Note: null);
        }

        if (lowered.StartsWith("followed", StringComparison.Ordinal))
        {
            return new DerivedApplicationState(State: ApplicationState.FollowedUp, Note: raw);
        }

        if (lowered.StartsWith("interview", StringComparison.Ordinal))
        {
            return new DerivedApplicationState(State: ApplicationState.Interview, Note: null);
        }

        if (lowered.StartsWith("reject", StringComparison.Ordinal))
        {
            return new DerivedApplicationState(State: ApplicationState.Rejection, Note: null);
        }

        return new DerivedApplicationState(State: ApplicationState.Other, Note: raw);
    }

    /// <summary>
    /// Promotes legacy <c>n/a</c> outcomes that now have dedicated states
    /// (<c>closed</c>, <c>rejection</c>) and drops the redundant note.
    /// </summary>
    public static DerivedApplicationState PromoteLegacyNotApplicable(
        string? raw,
        string? note = null)
    {
        var reason = note?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            reason = raw?.Trim();
        }

        if (Mentions(text: reason, keyword: "closed"))
        {
            return new DerivedApplicationState(State: ApplicationState.Closed, Note: null);
        }

        if (Mentions(text: reason, keyword: "rejected"))
        {
            return new DerivedApplicationState(State: ApplicationState.Rejection, Note: null);
        }

        return new DerivedApplicationState(State: ApplicationState.NotApplicable, Note: note);
    }

    private static bool StartsWithAny(string text, ReadOnlySpan<string> prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Mentions(string? text, string keyword)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string? ExtractNote(string raw)
    {
        var rawSpan = raw.AsSpan();
        var open = rawSpan.IndexOf('(');
        if (open < 0)
        {
            return null;
        }

        var close = rawSpan.LastIndexOf(')');
        if (close <= open)
        {
            return null;
        }

        var note = rawSpan[(open + 1)..close];
        var trimmedNote = note.Trim();
        if (trimmedNote.IsEmpty)
        {
            return null;
        }

        return trimmedNote.ToString();
    }
}

namespace FindJobHelper.WebUi;

public sealed record ApplicationFileSet(IReadOnlyList<string> AllFiles)
{
    public string? Pdf
    {
        get
        {
            var nonDebugPdf = AllFiles.FirstOrDefault(IsPrimaryCvPdf);
            if (nonDebugPdf is not null)
            {
                return nonDebugPdf;
            }

            var anyPdf = AllFiles.FirstOrDefault(IsPdf);
            if (anyPdf is not null)
            {
                return anyPdf;
            }

            return null;
        }
    }

    public string? Config => AllFiles.FirstOrDefault(IsConfigFile);

    public string? JobDescription => AllFiles.FirstOrDefault(IsJobDescriptionFile);

    public string? CompanyResearch => AllFiles.FirstOrDefault(IsCompanyResearchFile);

    public string? CoverLetter => AllFiles.FirstOrDefault(IsCoverLetterFile);

    public string? AnnotatedMarkdown => AllFiles.FirstOrDefault(IsAnnotatedMarkdownFile);

    private static bool IsPrimaryCvPdf(string name)
    {
        if (!IsPdf(name))
        {
            return false;
        }

        if (name.EndsWith("-debug.pdf", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static bool IsPdf(string name)
    {
        return name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConfigFile(string name)
    {
        return string.Equals(a: name, b: "config.json", comparisonType: StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsJobDescriptionFile(string name)
    {
        return name.StartsWith("job", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCompanyResearchFile(string name)
    {
        if (name.StartsWith("company", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(a: name, b: "research.md", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool IsCoverLetterFile(string name)
    {
        return name.StartsWith("cover", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAnnotatedMarkdownFile(string name)
    {
        return name.EndsWith("-debug.md", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Recruiter attached to an application, verbatim from SQLite.</summary>
public sealed record RecruiterView(
    string Name,
    string? Title,
    string? ProfileUrl,
    string? Location,
    string? Notes);

/// <summary>Single event in an application's timeline, verbatim.</summary>
public sealed record ApplicationEventView(
    long Id,
    string Type,
    string OccurredAt,
    string? Note,
    string? Payload);

/// <summary>
/// Another application sharing this recruiter that already has a followed-up event.
/// </summary>
public sealed record AlreadyTextedInfo(
    string ApplicationKey,
    string Title,
    string Company,
    string FollowedUpAt);

public sealed record ApplicationSummary(
    string Key,
    string? Nr,
    string Title,
    string Company,
    string? CompanyUrl,
    string? JobUrl,
    string? SourceUrl,
    string? RequisitionId,
    string State,
    string? StateNote,
    string CreatedAt,
    string? FolderPath,
    bool FolderExists,
    ApplicationFileSet Files,
    RecruiterView? Recruiter,
    IReadOnlyList<ApplicationEventView> Events,
    IReadOnlyList<AlreadyTextedInfo> AlreadyTexted);

/// <summary>
/// Builds application summaries from the SQLite store and per-folder file listings.
/// </summary>
public sealed class ApplicationCatalog
{
    private static readonly string[] ExcludedFileSuffixes =
    [
        ".aux",
        ".log",
        ".out",
        ".fls",
        ".fdb_latexmk",
        ".xdv",
        ".synctex.gz",
        ".bak",
    ];

    private readonly JobStore _store;

    public ApplicationCatalog(JobStore store)
    {
        _store = store;
    }

    public async Task<IReadOnlyList<ApplicationSummary>> GetApplicationsAsync(
        CancellationToken cancellationToken)
    {
        var applications = await _store.ListApplicationsAsync(cancellationToken);
        var recruiters = await _store.ListRecruitersAsync(cancellationToken);
        var events = await _store.ListEventsAsync(cancellationToken);
        var recruiterById = recruiters.ToDictionary(
            keySelector: static recruiter => recruiter.Id,
            elementSelector: static recruiter => recruiter);
        var eventsByApplication = GroupEvents(events);
        var followedUpByRecruiter = BuildFollowedUpMap(applications, eventsByApplication);
        var root = _store.ResolveApplicationsRoot();
        var summaries = new List<ApplicationSummary>(applications.Count);
        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var recruiter = LookupRecruiter(application, recruiterById);
            var appEvents = LookupEvents(application.Id, eventsByApplication);
            var alreadyTexted = LookupAlreadyTexted(application, followedUpByRecruiter);
            var summary = BuildSummary(
                application: application,
                root: root,
                recruiter: recruiter,
                events: appEvents,
                alreadyTexted: alreadyTexted);
            summaries.Add(summary);
        }

        return summaries;
    }

    /// <summary>
    /// Resolves a single UI key directly from SQLite without scanning unrelated folders.
    /// </summary>
    public async Task<ApplicationSummary?> FindByKeyAsync(
        string key,
        CancellationToken cancellationToken)
    {
        var stored = await _store.FindApplicationByKeyAsync(key, cancellationToken);
        if (stored is null)
        {
            return null;
        }

        StoredRecruiter? recruiter = null;
        IReadOnlyList<AlreadyTextedInfo> alreadyTexted = [];
        if (stored.RecruiterId is { } recruiterId)
        {
            recruiter = await _store.FindRecruiterByIdAsync(recruiterId, cancellationToken);
            alreadyTexted = await _store.ListFollowedUpSiblingsAsync(
                recruiterId: recruiterId,
                excludeFolder: stored.Folder,
                cancellationToken: cancellationToken);
        }

        var events = await _store.ListEventsForApplicationAsync(stored.Id, cancellationToken);
        var root = _store.ResolveApplicationsRoot();
        return BuildSummary(
            application: stored,
            root: root,
            recruiter: recruiter,
            events: events,
            alreadyTexted: alreadyTexted);
    }

    /// <summary>Resolves an application key to a full folder path on disk.</summary>
    public async Task<string?> ResolveFolderAsync(
        string key,
        CancellationToken cancellationToken)
    {
        var stored = await _store.FindApplicationByKeyAsync(key, cancellationToken);
        if (stored is null)
        {
            return null;
        }

        var root = _store.ResolveApplicationsRoot();
        var fullPath = ResolveFolderPath(root: root, relativeFolder: stored.Folder);
        if (!Directory.Exists(fullPath))
        {
            return null;
        }

        return fullPath;
    }

    private static ApplicationSummary BuildSummary(
        StoredApplication application,
        string root,
        StoredRecruiter? recruiter,
        IReadOnlyList<StoredEvent> events,
        IReadOnlyList<AlreadyTextedInfo> alreadyTexted)
    {
        var fullPath = ResolveFolderPath(root: root, relativeFolder: application.Folder);
        var folderExists = Directory.Exists(fullPath);
        var filesPath = folderExists ? fullPath : null;
        var files = ScanFiles(filesPath);
        var recruiterView = MapRecruiter(recruiter);
        var eventViews = MapEvents(events);
        return new ApplicationSummary(
            Key: application.Folder,
            Nr: application.Nr,
            Title: application.Title,
            Company: application.Company,
            CompanyUrl: application.CompanyUrl,
            JobUrl: application.JobUrl,
            SourceUrl: application.SourceUrl,
            RequisitionId: application.RequisitionId,
            State: application.State,
            StateNote: application.StateNote,
            CreatedAt: application.CreatedAt,
            FolderPath: application.Folder,
            FolderExists: folderExists,
            Files: files,
            Recruiter: recruiterView,
            Events: eventViews,
            AlreadyTexted: alreadyTexted);
    }

    private static string ResolveFolderPath(string root, string relativeFolder)
    {
        var relative = relativeFolder.Replace(oldChar: '/', newChar: Path.DirectorySeparatorChar);
        var combined = Path.Combine(root, relative);
        return Path.GetFullPath(combined);
    }

    private static StoredRecruiter? LookupRecruiter(
        StoredApplication application,
        IReadOnlyDictionary<long, StoredRecruiter> recruiterById)
    {
        if (application.RecruiterId is not { } recruiterId)
        {
            return null;
        }

        if (recruiterById.TryGetValue(recruiterId, out var stored))
        {
            return stored;
        }

        return null;
    }

    private static IReadOnlyList<StoredEvent> LookupEvents(
        long applicationId,
        IReadOnlyDictionary<long, IReadOnlyList<StoredEvent>> eventsByApplication)
    {
        if (eventsByApplication.TryGetValue(applicationId, out var stored))
        {
            return stored;
        }

        return [];
    }

    private static RecruiterView? MapRecruiter(StoredRecruiter? stored)
    {
        if (stored is null)
        {
            return null;
        }

        return new RecruiterView(
            Name: stored.Name,
            Title: stored.Title,
            ProfileUrl: stored.ProfileUrl,
            Location: stored.Location,
            Notes: stored.Notes);
    }

    private static IReadOnlyList<ApplicationEventView> MapEvents(IReadOnlyList<StoredEvent> events)
    {
        if (events.Count == 0)
        {
            return [];
        }

        var views = new List<ApplicationEventView>(events.Count);
        foreach (var storedEvent in events)
        {
            var view = new ApplicationEventView(
                Id: storedEvent.Id,
                Type: storedEvent.Type,
                OccurredAt: storedEvent.OccurredAt,
                Note: storedEvent.Note,
                Payload: storedEvent.Payload);
            views.Add(view);
        }

        return views;
    }

    private static IReadOnlyList<AlreadyTextedInfo> LookupAlreadyTexted(
        StoredApplication application,
        IReadOnlyDictionary<long, IReadOnlyList<AlreadyTextedInfo>> followedUpByRecruiter)
    {
        if (application.RecruiterId is not { } recruiterId)
        {
            return [];
        }

        if (!followedUpByRecruiter.TryGetValue(recruiterId, out var group))
        {
            return [];
        }

        var others = new List<AlreadyTextedInfo>();
        foreach (var info in group)
        {
            var isSelf = string.Equals(
                a: info.ApplicationKey,
                b: application.Folder,
                comparisonType: StringComparison.OrdinalIgnoreCase);
            if (isSelf)
            {
                continue;
            }

            others.Add(info);
        }

        return others;
    }

    private static IReadOnlyDictionary<long, IReadOnlyList<AlreadyTextedInfo>> BuildFollowedUpMap(
        IReadOnlyList<StoredApplication> applications,
        IReadOnlyDictionary<long, IReadOnlyList<StoredEvent>> eventsByApplication)
    {
        var groups = new Dictionary<long, List<AlreadyTextedInfo>>();
        foreach (var application in applications)
        {
            if (application.RecruiterId is not { } recruiterId)
            {
                continue;
            }

            var latest = LatestFollowedUpAt(application.Id, eventsByApplication);
            if (latest is null)
            {
                continue;
            }

            var info = new AlreadyTextedInfo(
                ApplicationKey: application.Folder,
                Title: application.Title,
                Company: application.Company,
                FollowedUpAt: latest);
            if (!groups.TryGetValue(recruiterId, out var group))
            {
                group = [];
                groups[recruiterId] = group;
            }

            group.Add(info);
        }

        var ordered = new Dictionary<long, IReadOnlyList<AlreadyTextedInfo>>(groups.Count);
        foreach (var pair in groups)
        {
            var sorted = pair.Value
                .OrderByDescending(static info => info.FollowedUpAt, StringComparer.Ordinal)
                .ThenBy(static info => info.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            ordered[pair.Key] = sorted;
        }

        return ordered;
    }

    private static string? LatestFollowedUpAt(
        long applicationId,
        IReadOnlyDictionary<long, IReadOnlyList<StoredEvent>> eventsByApplication)
    {
        if (!eventsByApplication.TryGetValue(applicationId, out var events))
        {
            return null;
        }

        string? latest = null;
        foreach (var stored in events)
        {
            var isFollowedUp = string.Equals(
                a: stored.Type,
                b: "followed-up",
                comparisonType: StringComparison.Ordinal);
            if (!isFollowedUp)
            {
                continue;
            }

            if (IsAtOrAfter(candidate: stored.OccurredAt, currentLatest: latest))
            {
                latest = stored.OccurredAt;
            }
        }

        return latest;
    }

    private static bool IsAtOrAfter(string candidate, string? currentLatest)
    {
        if (currentLatest is null)
        {
            return true;
        }

        var comparison = string.Compare(
            strA: candidate,
            strB: currentLatest,
            comparisonType: StringComparison.Ordinal);
        if (comparison >= 0)
        {
            return true;
        }

        return false;
    }

    private static Dictionary<long, IReadOnlyList<StoredEvent>> GroupEvents(
        IReadOnlyList<StoredEvent> events)
    {
        var grouped = new Dictionary<long, List<StoredEvent>>();
        foreach (var stored in events)
        {
            if (!grouped.TryGetValue(stored.ApplicationId, out var group))
            {
                group = [];
                grouped[stored.ApplicationId] = group;
            }

            group.Add(stored);
        }

        return grouped.ToDictionary(
            keySelector: static pair => pair.Key,
            elementSelector: static pair => (IReadOnlyList<StoredEvent>) pair.Value);
    }

    private static ApplicationFileSet ScanFiles(string? folderFullPath)
    {
        if (folderFullPath is null)
        {
            return new ApplicationFileSet([]);
        }

        if (!Directory.Exists(folderFullPath))
        {
            return new ApplicationFileSet([]);
        }

        var files = Directory.EnumerateFiles(folderFullPath)
            .Select(static path => Path.GetFileName(path))
            .Where(IsVisibleApplicationFile)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new ApplicationFileSet(files);
    }

    private static bool IsVisibleApplicationFile(string fileName)
    {
        foreach (var suffix in ExcludedFileSuffixes)
        {
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}

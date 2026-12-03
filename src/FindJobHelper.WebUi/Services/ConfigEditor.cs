using System.Globalization;
using FindJobHelper.Configuration;
using FindJobHelper.Configuration.Json;
using FindJobHelper.CVGeneration;
using FindJobHelper.Generation;

namespace FindJobHelper.WebUi;

public sealed record SaveConfigOutcome(
    bool Saved,
    IReadOnlyList<string> Errors);

/// <summary>
/// Serves the config.json schema, loader-grounded in-memory validation,
/// verbatim save-back, and cached tag-name completions from the experience database.
/// </summary>
public sealed class ConfigEditor
{
    private const string ConfigFileName = "config.json";

    private readonly WebUiOptions _options;
    private readonly ILogger<ConfigEditor> _logger;
    private readonly object _tagsSync = new();
    private string? _tagsCacheKey;
    private IReadOnlyList<string>? _tagsCache;

    public ConfigEditor(WebUiOptions options, ILogger<ConfigEditor> logger)
    {
        _options = options;
        _logger = logger;
    }

    public string GetSchemaJson()
    {
        return ConfigSchemaGenerator.GetSchemaJson();
    }

    public Task<IReadOnlyList<string>> ValidateAsync(
        string content,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var errors = Validate(content);
        return Task.FromResult(errors);
    }

    public IReadOnlyList<string> Validate(string content)
    {
        try
        {
            CvSelectionConfigurationLoader.Parse(json: content, sourceName: ConfigFileName);
            return [];
        }
        catch (CvConfigurationException ex)
        {
            return ex.Errors;
        }
    }

    public async Task<SaveConfigOutcome> SaveAsync(
        string folder,
        string content,
        CancellationToken cancellationToken)
    {
        var errors = await ValidateAsync(content, cancellationToken);
        if (errors.Count > 0)
        {
            return new SaveConfigOutcome(Saved: false, Errors: errors);
        }

        var configPath = Path.Combine(folder, ConfigFileName);
        await File.WriteAllTextAsync(
            path: configPath,
            contents: content,
            cancellationToken: cancellationToken);
        return new SaveConfigOutcome(Saved: true, Errors: []);
    }

    public IReadOnlyList<string> GetTagNames()
    {
        var databasePath = _options.DatabasePathOrDefault;
        var stamp = BuildDatabaseStamp(databasePath);
        var key = $"{databasePath}@{stamp}";
        lock (_tagsSync)
        {
            if (IsCacheHit(key))
            {
                return _tagsCache!;
            }
        }

        var names = LoadTagNames(databasePath);
        lock (_tagsSync)
        {
            _tagsCacheKey = key;
            _tagsCache = names;
        }

        return names;
    }

    private bool IsCacheHit(string key)
    {
        if (_tagsCache is null)
        {
            return false;
        }

        if (string.Equals(a: key, b: _tagsCacheKey, comparisonType: StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private IReadOnlyList<string> LoadTagNames(string databasePath)
    {
        if (!File.Exists(databasePath))
        {
            return [];
        }

        try
        {
            var shadowPath = ExperienceDatabaseShadow.Copy(databasePath);
            using var loaded = ExperienceDatabaseProviderLoader.Load(shadowPath);
            return loaded.Result.TagsDatabase.TagsGraph.Keys
                .Select(static tag => tag.Name)
                .Distinct()
                .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static name => name, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is ExperienceDatabaseProviderLoadException
            or CvLayoutException
            or IOException
            or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Tag-name completion fell back to an empty list.");
            return [];
        }
    }

    private static string BuildDatabaseStamp(string databasePath)
    {
        if (!File.Exists(databasePath))
        {
            return "missing";
        }

        var stamp = File.GetLastWriteTimeUtc(databasePath).Ticks;
        return stamp.ToString(CultureInfo.InvariantCulture);
    }
}

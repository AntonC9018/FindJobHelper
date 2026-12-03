using System.Text.Json;
using System.Text.Json.Serialization;
using FindJobHelper.Configuration;

namespace FindJobHelper.Configuration.Json;

public static class CvSelectionConfigurationLoader
{
    public static Task<CvSelectionConfiguration> LoadAsync(
        string filePath,
        CancellationToken cancellationToken)
    {
        return CvConfigurationJsonLoader.LoadAsync<JsonCvSelectionConfiguration, CvSelectionConfiguration>(
            filePath,
            static json => json.ToDomain(),
            cancellationToken);
    }

    public static CvSelectionConfiguration Parse(
        string json,
        string sourceName = "config.json")
    {
        return CvConfigurationJsonLoader.Parse<JsonCvSelectionConfiguration, CvSelectionConfiguration>(
            json: json,
            sourceName: sourceName,
            map: static parsed => parsed.ToDomain());
    }

    public static JsonSerializerOptions CreateSerializerOptions()
    {
        return CvConfigurationJsonLoader.CreateSerializerOptions();
    }
}

internal static class CvConfigurationJsonLoader
{
    public static JsonSerializerOptions CreateSerializerOptions()
    {
        return new JsonSerializerOptions(JsonOptions);
    }

    public static async Task<TDomain> LoadAsync<TJson, TDomain>(
        string filePath,
        Func<TJson, TDomain> map,
        CancellationToken cancellationToken)
        where TJson : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(map);
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            throw CvConfigurationException.FileNotFound(fullPath);
        }

        try
        {
            await using var input = File.OpenRead(fullPath);
            var json = await JsonSerializer.DeserializeAsync<TJson>(
                input,
                JsonOptions,
                cancellationToken);
            return MapDeserialized(json, map);
        }
        catch (JsonException ex)
        {
            throw CvConfigurationException.InvalidContent(
                sourceName: fullPath,
                innerException: ex);
        }
    }

    public static TDomain Parse<TJson, TDomain>(
        string json,
        string sourceName,
        Func<TJson, TDomain> map)
        where TJson : class
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentNullException.ThrowIfNull(map);

        try
        {
            var parsed = JsonSerializer.Deserialize<TJson>(json, JsonOptions);
            return MapDeserialized(parsed, map);
        }
        catch (JsonException ex)
        {
            throw CvConfigurationException.InvalidContent(
                sourceName: sourceName,
                innerException: ex);
        }
    }

    private static TDomain MapDeserialized<TJson, TDomain>(
        TJson? deserialized,
        Func<TJson, TDomain> map)
        where TJson : class
    {
        if (deserialized is null)
        {
            throw new CvConfigurationException("The configuration file must contain a JSON object.");
        }

        return map(deserialized);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new JsonStringEnumConverter<Section>(allowIntegerValues: false),
        },
    };
}

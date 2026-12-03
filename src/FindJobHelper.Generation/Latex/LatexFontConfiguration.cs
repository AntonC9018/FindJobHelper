using System.Globalization;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Generation;

public sealed record LatexFontConfigurationValues(
    LatexFontRoleArray<string?> Families,
    LatexFontRoleArray<string?> Scales);

public sealed record ResolvedLatexFontConfiguration(
    LatexFontOptions Options,
    LatexFontRoleArray<bool> ManuallySpecified);

public sealed class LatexFontConfigurationException : Exception
{
    public LatexFontConfigurationException(
        string message,
        LatexFontRole? role = null,
        string? configurationSource = null,
        string? invalidValue = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Role = role;
        ConfigurationSource = configurationSource;
        InvalidValue = invalidValue;
    }

    public LatexFontRole? Role { get; }

    public string? ConfigurationSource { get; }

    public string? InvalidValue { get; }

    internal static LatexFontConfigurationException BlankValue(
        LatexFontRole role,
        string source)
    {
        var message = $"{source} must not be blank.";
        return new(
            message: message,
            role: role,
            configurationSource: source);
    }

    internal static LatexFontConfigurationException InvalidFamily(
        LatexFontRole role,
        string source,
        string value,
        ArgumentException innerException)
    {
        var message = $"Invalid value for {source}: {innerException.Message}";
        return new(
            message: message,
            role: role,
            configurationSource: source,
            invalidValue: value,
            innerException: innerException);
    }

    internal static LatexFontConfigurationException InvalidScaleFormat(
        LatexFontRole role,
        string source,
        string value)
    {
        var message = $"{source} must be a number using invariant decimal notation.";
        return new(
            message: message,
            role: role,
            configurationSource: source,
            invalidValue: value);
    }

    internal static LatexFontConfigurationException InvalidScaleRange(
        LatexFontRole role,
        string source,
        string value,
        ArgumentOutOfRangeException innerException)
    {
        var message = $"{source} must be positive and finite.";
        return new(
            message: message,
            role: role,
            configurationSource: source,
            invalidValue: value,
            innerException: innerException);
    }
}

public static class LatexFontConfigurationResolver
{
    public static LatexFontRoleArray<LatexFontSetting> FamilySettings { get; } =
        CreateFamilySettings();

    public static LatexFontRoleArray<LatexFontSetting> ScaleSettings { get; } =
        CreateScaleSettings();

    private static LatexFontRoleArray<LatexFontSetting> CreateFamilySettings()
    {
        LatexFontSetting main = new(
            Role: LatexFontRole.Main,
            FlagName: "--main-font",
            EnvironmentVariable: "CV_MAIN_FONT");
        LatexFontSetting sans = new(
            Role: LatexFontRole.Sans,
            FlagName: "--sans-font",
            EnvironmentVariable: "CV_SANS_FONT");
        LatexFontSetting monospace = new(
            Role: LatexFontRole.Mono,
            FlagName: "--mono-font",
            EnvironmentVariable: "CV_MONO_FONT");
        return new(main: main, sans: sans, monospace: monospace);
    }

    private static LatexFontRoleArray<LatexFontSetting> CreateScaleSettings()
    {
        LatexFontSetting main = new(
            Role: LatexFontRole.Main,
            FlagName: "--main-font-size",
            EnvironmentVariable: "CV_MAIN_FONT_SIZE");
        LatexFontSetting sans = new(
            Role: LatexFontRole.Sans,
            FlagName: "--sans-font-size",
            EnvironmentVariable: "CV_SANS_FONT_SIZE");
        LatexFontSetting monospace = new(
            Role: LatexFontRole.Mono,
            FlagName: "--mono-font-size",
            EnvironmentVariable: "CV_MONO_FONT_SIZE");
        return new(main: main, sans: sans, monospace: monospace);
    }

    public static LatexFontConfigurationValues GetEnvironmentValues()
    {
        var families = FamilySettings.Map(
            static setting => Environment.GetEnvironmentVariable(setting.EnvironmentVariable));
        var scales = ScaleSettings.Map(
            static setting => Environment.GetEnvironmentVariable(setting.EnvironmentVariable));
        return new(Families: families, Scales: scales);
    }

    public static ResolvedLatexFontConfiguration Resolve(
        LatexFontConfigurationValues flags,
        LatexFontConfigurationValues environments)
    {
        var resolvedFamilies = ResolveFamilies(
            flags: flags.Families,
            environments: environments.Families);
        var families = resolvedFamilies.Map(static resolved => resolved.Family);
        var scales = ResolveScales(
            flags: flags.Scales,
            environments: environments.Scales);
        var options = new LatexFontOptions(
            families: families,
            scales: scales);
        var manuallySpecified = resolvedFamilies.Map(
            static resolved => resolved.ManuallySpecified);
        return new(Options: options, ManuallySpecified: manuallySpecified);
    }

    private static LatexFontRoleArray<ResolvedFontFamily> ResolveFamilies(
        LatexFontRoleArray<string?> flags,
        LatexFontRoleArray<string?> environments)
    {
        ResolvedFontFamily ResolveRole(LatexFontRole role)
        {
            var flag = flags[role];
            var environment = environments[role];
            var defaultValue = LatexFontOptions.Default.Families[role];
            var setting = FamilySettings[role];
            return ResolveFamilyRole(
                flag: flag,
                environment: environment,
                defaultValue: defaultValue,
                setting: setting);
        }

        return LatexFontRoleArray<ResolvedFontFamily>.Create(ResolveRole);
    }

    private static LatexFontRoleArray<LatexFontScale?> ResolveScales(
        LatexFontRoleArray<string?> flags,
        LatexFontRoleArray<string?> environments)
    {
        LatexFontScale? ResolveRole(LatexFontRole role)
        {
            var flag = flags[role];
            var environment = environments[role];
            var defaultValue = LatexFontOptions.Default.Scales[role];
            var setting = ScaleSettings[role];
            return ResolveScaleRole(
                flag: flag,
                environment: environment,
                defaultValue: defaultValue,
                setting: setting);
        }

        return LatexFontRoleArray<LatexFontScale?>.Create(ResolveRole);
    }

    private static ResolvedFontFamily ResolveFamilyRole(
        string? flag,
        string? environment,
        LatexFontFamilyName defaultValue,
        LatexFontSetting setting)
    {
        var value = flag ?? environment;
        if (value is null)
        {
            return new(
                Family: defaultValue,
                ManuallySpecified: false);
        }
        var source = flag is not null ? setting.FlagName : setting.EnvironmentVariable;
        if (string.IsNullOrWhiteSpace(value))
        {
            throw LatexFontConfigurationException.BlankValue(setting.Role, source);
        }
        try
        {
            var family = new LatexFontFamilyName(value);
            return new(
                Family: family,
                ManuallySpecified: true);
        }
        catch (ArgumentException exception)
        {
            throw LatexFontConfigurationException.InvalidFamily(
                role: setting.Role,
                source: source,
                value: value,
                innerException: exception);
        }
    }

    private static LatexFontScale? ResolveScaleRole(
        string? flag,
        string? environment,
        LatexFontScale? defaultValue,
        LatexFontSetting setting)
    {
        var value = flag ?? environment;
        if (value is null)
        {
            return defaultValue;
        }

        var source = flag is not null ? setting.FlagName : setting.EnvironmentVariable;
        if (string.IsNullOrWhiteSpace(value))
        {
            throw LatexFontConfigurationException.BlankValue(setting.Role, source);
        }

        var parsedSuccessfully = double.TryParse(
            value,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var parsedValue);
        if (!parsedSuccessfully)
        {
            throw LatexFontConfigurationException.InvalidScaleFormat(
                role: setting.Role,
                source: source,
                value: value);
        }

        try
        {
            return new(parsedValue);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw LatexFontConfigurationException.InvalidScaleRange(
                role: setting.Role,
                source: source,
                value: value,
                innerException: exception);
        }
    }

    private sealed record ResolvedFontFamily(
        LatexFontFamilyName Family,
        bool ManuallySpecified);

}

public sealed record LatexFontSetting(
    LatexFontRole Role,
    string FlagName,
    string EnvironmentVariable);

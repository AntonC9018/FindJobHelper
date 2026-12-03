using System.Collections.Immutable;

namespace FindJobHelper.Configuration;

public sealed class CvConfigurationException : Exception
{
    public ImmutableArray<string> Errors { get; }

    public string? SourceName { get; }

    public CvConfigurationException(string message)
        : base(message)
    {
        Errors = [message];
    }

    public CvConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Errors = [message];
    }

    public CvConfigurationException(IEnumerable<string> errors)
        : this([.. errors])
    {
    }

    private CvConfigurationException(
        string message,
        string sourceName)
        : base(message)
    {
        Errors = [message];
        SourceName = sourceName;
    }

    private CvConfigurationException(
        string message,
        Exception innerException,
        string sourceName)
        : base(message, innerException)
    {
        Errors = [message];
        SourceName = sourceName;
    }

    private CvConfigurationException(ImmutableArray<string> errors)
        : base(FormatErrors(errors))
    {
        if (errors.IsEmpty)
        {
            throw new ArgumentException(message: "At least one configuration error is required.", paramName: nameof(errors));
        }

        Errors = errors;
    }

    internal static CvConfigurationException FileNotFound(string filePath)
    {
        var message = $"Configuration file was not found: '{filePath}'.";
        return new CvConfigurationException(message: message, sourceName: filePath);
    }

    internal static CvConfigurationException InvalidContent(
        string sourceName,
        Exception innerException)
    {
        var message = $"Configuration file '{sourceName}' is invalid: {innerException.Message}";
        return new CvConfigurationException(
            message: message,
            innerException: innerException,
            sourceName: sourceName);
    }

    private static string FormatErrors(ImmutableArray<string> errors)
    {
        return string.Join(Environment.NewLine, errors.Select(static error => $"- {error}"));
    }
}

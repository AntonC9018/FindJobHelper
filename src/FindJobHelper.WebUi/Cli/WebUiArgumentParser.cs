namespace FindJobHelper.WebUi;

public static class WebUiArgumentParser
{
    public static WebUiOptions Parse(IReadOnlyList<string> arguments)
    {
        var options = new WebUiOptions();
        for (var index = 0; index < arguments.Count; index++)
        {
            var flag = arguments[index];
            if (string.Equals(a: flag, b: "--no-build", comparisonType: StringComparison.Ordinal))
            {
                options.NoBuild = true;
                continue;
            }

            if (index + 1 >= arguments.Count)
            {
                continue;
            }

            var value = arguments[index + 1];
            if (TryApplyValueOption(options, flag: flag, value: value))
            {
                index++;
            }
        }

        return options;
    }

    private static bool TryApplyValueOption(WebUiOptions options, string flag, string value)
    {
        switch (flag)
        {
            case "--workspace":
                options.WorkspaceRoot = Path.GetFullPath(value);
                return true;
            case "--database":
                options.DatabasePath = Path.GetFullPath(value);
                return true;
            case "--experience-database-project":
                options.ExperienceDatabaseProjectDir = Path.GetFullPath(value);
                return true;
            case "--experience-project":
                options.ExperienceProjectPath = value;
                return true;
            case "--jobs-db":
                options.JobsDbPath = Path.GetFullPath(value);
                return true;
            case "--applications-root":
                options.ApplicationsRoot = value;
                return true;
            default:
                return false;
        }
    }
}

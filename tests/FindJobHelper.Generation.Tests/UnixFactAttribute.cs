namespace FindJobHelper.Generation.Tests;

/// <summary>A fact reported as skipped on Windows, for tests that run shell scripts.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Requires shell scripts, which Windows cannot execute.";
        }
    }
}

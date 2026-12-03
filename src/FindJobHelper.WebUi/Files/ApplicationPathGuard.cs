using System.Diagnostics.CodeAnalysis;

namespace FindJobHelper.WebUi;

/// <summary>
/// Resolves user-supplied file names and relative subdirectories strictly inside
/// an application folder, rejecting path traversal and rooted escapes.
/// </summary>
public static class ApplicationPathGuard
{
    public static bool IsUnsafeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return true;
        }

        if (fileName.Contains('/'))
        {
            return true;
        }

        if (fileName.Contains('\\'))
        {
            return true;
        }

        if (fileName.Contains("..", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    public static bool TryResolveFile(
        string folder,
        string fileName,
        [NotNullWhen(true)] out string? fullPath)
    {
        fullPath = null;
        if (IsUnsafeFileName(fileName))
        {
            return false;
        }

        var resolved = TryCombineContainedPath(
            folder: folder,
            relativePath: fileName,
            allowFolderItself: false);
        if (resolved is null)
        {
            return false;
        }

        fullPath = resolved;
        return true;
    }

    public static bool TryResolveOutputDirectory(
        string folder,
        string? requested,
        [NotNullWhen(true)] out string? fullPath,
        [NotNullWhen(false)] out string? error)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            fullPath = folder;
            error = null;
            return true;
        }

        if (Path.IsPathRooted(requested))
        {
            fullPath = null;
            error = $"Output directory '{requested}' must be inside the application folder.";
            return false;
        }

        var resolved = TryCombineContainedPath(
            folder: folder,
            relativePath: requested,
            allowFolderItself: true);
        if (resolved is null)
        {
            fullPath = null;
            error = $"Output directory '{requested}' must be inside the application folder.";
            return false;
        }

        fullPath = resolved;
        error = null;
        return true;
    }

    public static string ResolveContentType(string filePath)
    {
        var extension = Path.GetExtension(filePath);
        if (string.Equals(a: extension, b: ".pdf", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return "application/pdf";
        }

        if (string.Equals(a: extension, b: ".md", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return "text/markdown; charset=utf-8";
        }

        if (string.Equals(a: extension, b: ".txt", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return "text/plain; charset=utf-8";
        }

        if (string.Equals(a: extension, b: ".json", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return "application/json; charset=utf-8";
        }

        if (string.Equals(a: extension, b: ".tex", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return "text/plain; charset=utf-8";
        }

        return "application/octet-stream";
    }

    private static string? TryCombineContainedPath(
        string folder,
        string relativePath,
        bool allowFolderItself)
    {
        if (!TryGetFullPath(path: folder, fullPath: out var folderFullPath))
        {
            return null;
        }

        string combined;
        try
        {
            combined = Path.Combine(folderFullPath, relativePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }

        if (!TryGetFullPath(path: combined, fullPath: out var fullPath))
        {
            return null;
        }

        var comparison = PathComparison();
        if (string.Equals(a: fullPath, b: folderFullPath, comparisonType: comparison))
        {
            if (allowFolderItself)
            {
                return fullPath;
            }

            return null;
        }

        var trimmedFolder = folderFullPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        var requiredPrefix = $"{trimmedFolder}{Path.DirectorySeparatorChar}";
        if (!fullPath.StartsWith(requiredPrefix, comparison))
        {
            return null;
        }

        return fullPath;
    }

    private static bool TryGetFullPath(string path, [NotNullWhen(true)] out string? fullPath)
    {
        try
        {
            fullPath = Path.GetFullPath(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            fullPath = null;
            return false;
        }
    }

    private static StringComparison PathComparison()
    {
        if (OperatingSystem.IsWindows())
        {
            return StringComparison.OrdinalIgnoreCase;
        }

        return StringComparison.Ordinal;
    }
}

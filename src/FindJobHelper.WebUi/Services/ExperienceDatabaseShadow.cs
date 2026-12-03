using System.Security.Cryptography;
using System.Text;

namespace FindJobHelper.WebUi;

internal sealed class ExperienceDatabaseShadowException : IOException
{
    public ExperienceDatabaseShadowException(string databasePath)
        : base($"Experience database path '{databasePath}' has no directory.")
    {
        DatabasePath = databasePath;
    }

    public string DatabasePath { get; }
}

/// <summary>
/// Copies the experience database directory to a content-hashed shadow path
/// before loading it so rebuilding the original never conflicts with mapped files.
/// </summary>
internal static class ExperienceDatabaseShadow
{
    private const string CompleteMarkerName = ".find-job-webui-complete";
    private const int MaxCopyAttempts = 5;
    private const int RetryDelayMs = 200;
    private const int BufferSize = 64 * 1024;

    private readonly record struct ShadowFileEntry(string RelativePath, string FullPath);

    public static string Copy(string databasePath)
    {
        var fullPath = Path.GetFullPath(databasePath);
        var mainFileName = Path.GetFileName(fullPath);
        var sourceDirectory = Path.GetDirectoryName(fullPath);
        if (sourceDirectory is null)
        {
            throw new ExperienceDatabaseShadowException(databasePath);
        }

        string shadowPath = string.Empty;
        for (var attempt = 1; attempt <= MaxCopyAttempts; attempt++)
        {
            var hashPrefix = HashDirectory(sourceDirectory)[..16];
            var shadowDirectory = Path.Combine(
                Path.GetTempPath(),
                "find-job-webui",
                "experience-database",
                hashPrefix);
            shadowPath = Path.Combine(shadowDirectory, mainFileName);
            if (ShadowIsComplete(shadowDirectory: shadowDirectory, hashPrefix: hashPrefix))
            {
                return shadowPath;
            }

            try
            {
                CopyDirectoryContents(
                    sourceDirectory: sourceDirectory,
                    shadowDirectory: shadowDirectory);
            }
            catch (IOException) when (attempt < MaxCopyAttempts)
            {
                Thread.Sleep(RetryDelayMs);
                continue;
            }

            var hashAfterCopy = HashDirectory(sourceDirectory)[..16];
            if (string.Equals(a: hashAfterCopy, b: hashPrefix, comparisonType: StringComparison.Ordinal))
            {
                WriteCompleteMarker(shadowDirectory: shadowDirectory, hashPrefix: hashPrefix);
                return shadowPath;
            }
        }

        return shadowPath;
    }

    private static bool ShadowIsComplete(string shadowDirectory, string hashPrefix)
    {
        var markerPath = Path.Combine(shadowDirectory, CompleteMarkerName);
        if (!File.Exists(markerPath))
        {
            return false;
        }

        string markerContent;
        try
        {
            markerContent = File.ReadAllText(markerPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (string.Equals(a: markerContent, b: hashPrefix, comparisonType: StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static void WriteCompleteMarker(string shadowDirectory, string hashPrefix)
    {
        var markerPath = Path.Combine(shadowDirectory, CompleteMarkerName);
        File.WriteAllText(path: markerPath, contents: hashPrefix);
    }

    private static string HashDirectory(string directory)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];
        var files = ListFilesOrdered(directory);
        foreach (var entry in files)
        {
            var relativePathBytes = Encoding.UTF8.GetBytes(entry.RelativePath);
            AppendLengthPrefixedBytes(hash, relativePathBytes);
            AppendLengthPrefixedFile(hash, entry.FullPath, buffer);
        }

        var digest = hash.GetHashAndReset();
        return Convert.ToHexString(digest);
    }

    private static void AppendLengthPrefixedBytes(IncrementalHash hash, byte[] data)
    {
        var lengthBytes = BitConverter.GetBytes(data.Length);
        hash.AppendData(lengthBytes);
        hash.AppendData(data);
    }

    private static void AppendLengthPrefixedFile(IncrementalHash hash, string filePath, byte[] buffer)
    {
        using var stream = File.OpenRead(filePath);
        var lengthBytes = BitConverter.GetBytes(stream.Length);
        hash.AppendData(lengthBytes);
        while (true)
        {
            var bytesRead = stream.Read(buffer, offset: 0, count: buffer.Length);
            if (bytesRead == 0)
            {
                break;
            }

            hash.AppendData(buffer, offset: 0, count: bytesRead);
        }
    }

    private static List<ShadowFileEntry> ListFilesOrdered(string directory)
    {
        return Directory.EnumerateFiles(
                path: directory,
                searchPattern: "*",
                searchOption: SearchOption.AllDirectories)
            .Select(fullPath => new ShadowFileEntry(
                RelativePath: Path.GetRelativePath(relativeTo: directory, path: fullPath),
                FullPath: fullPath))
            .OrderBy(static entry => entry.RelativePath, StringComparer.Ordinal)
            .ToList();
    }

    private static void CopyDirectoryContents(string sourceDirectory, string shadowDirectory)
    {
        var files = ListFilesOrdered(sourceDirectory);
        foreach (var entry in files)
        {
            var destinationFile = Path.Combine(shadowDirectory, entry.RelativePath);
            var destinationDirectory = Path.GetDirectoryName(destinationFile)!;
            Directory.CreateDirectory(destinationDirectory);
            if (FilesHaveSameContent(sourceFile: entry.FullPath, destinationFile: destinationFile))
            {
                continue;
            }

            File.Copy(
                sourceFileName: entry.FullPath,
                destFileName: destinationFile,
                overwrite: true);
        }
    }

    private static bool FilesHaveSameContent(string sourceFile, string destinationFile)
    {
        if (!File.Exists(destinationFile))
        {
            return false;
        }

        using var source = File.OpenRead(sourceFile);
        using var destination = File.OpenRead(destinationFile);
        if (source.Length != destination.Length)
        {
            return false;
        }

        var sourceBuffer = new byte[BufferSize];
        var destinationBuffer = new byte[BufferSize];
        while (true)
        {
            var bytesRead = source.ReadAtLeast(
                buffer: sourceBuffer,
                minimumBytes: BufferSize,
                throwOnEndOfStream: false);
            if (bytesRead == 0)
            {
                return true;
            }

            var destinationChunk = destinationBuffer.AsSpan(start: 0, length: bytesRead);
            destination.ReadExactly(destinationChunk);
            var sourceChunk = sourceBuffer.AsSpan(start: 0, length: bytesRead);
            if (!sourceChunk.SequenceEqual(destinationChunk))
            {
                return false;
            }
        }
    }
}

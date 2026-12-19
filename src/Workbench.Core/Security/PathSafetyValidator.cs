namespace Workbench.Core.Security;

/// <summary>
/// Validates local filesystem paths against UNC/device redirection, NTFS Alternate Data Streams,
/// reserved Windows device names, directory traversal outside a required root, and reparse points
/// (symlinks/junctions) to mitigate link-following and path-equivalence attacks (e.g., CVE-2025-60710 / CVE-2026-105519).
/// </summary>
public static class PathSafetyValidator
{
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>
    /// Validates and normalizes <paramref name="path"/>, rejecting unsafe Windows path constructs
    /// and optionally enforcing strict containment within <paramref name="requiredRootDirectory"/>.
    /// </summary>
    /// <returns>The normalized absolute path.</returns>
    public static string EnsureSafeLocalPath(string path, string? requiredRootDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var trimmed = path.Trim();
        if (trimmed.Contains('\0'))
        {
            throw new ArgumentException("Path contains disallowed null character.", nameof(path));
        }

        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ArgumentException($"UNC and Windows device paths are blocked: '{trimmed}'.", nameof(path));
        }

        // Reject NTFS Alternate Data Streams and malformed drive specifiers.
        var firstColon = trimmed.IndexOf(':');
        if (firstColon >= 0)
        {
            var isDrivePrefix = firstColon == 1 && char.IsAsciiLetter(trimmed[0]);
            if (!isDrivePrefix || trimmed.IndexOf(':', 2) >= 0)
            {
                throw new ArgumentException($"NTFS Alternate Data Streams or invalid drive syntax are blocked: '{trimmed}'.", nameof(path));
            }
        }

        var fullPath = Path.GetFullPath(trimmed);
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal) ||
            fullPath.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Resolved UNC or device path is blocked: '{fullPath}'.", nameof(path));
        }

        ValidateNoReservedDeviceSegments(fullPath);

        string? normalizedRoot = null;
        if (!string.IsNullOrWhiteSpace(requiredRootDirectory))
        {
            var rawRoot = Path.GetFullPath(requiredRootDirectory.Trim());
            normalizedRoot = rawRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootWithSeparator = normalizedRoot + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException($"Path '{fullPath}' escapes required root directory '{normalizedRoot}'.");
            }
        }

        ValidateNoReparsePoints(fullPath, normalizedRoot);
        return fullPath;
    }

    private static void ValidateNoReservedDeviceSegments(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath) ?? string.Empty;
        var relative = fullPath.Length > root.Length ? fullPath[root.Length..] : string.Empty;
        var segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

        foreach (var segment in segments)
        {
            var dotIdx = segment.IndexOf('.');
            var stem = (dotIdx >= 0 ? segment[..dotIdx] : segment).TrimEnd(' ');
            if (ReservedDeviceNames.Contains(stem))
            {
                throw new ArgumentException($"Reserved Windows device name '{segment}' is blocked in path '{fullPath}'.", nameof(fullPath));
            }
        }
    }

    private static void ValidateNoReparsePoints(string fullPath, string? stopAtRoot)
    {
        var cursor = fullPath;
        var driveRoot = Path.GetPathRoot(fullPath);

        while (!string.IsNullOrEmpty(cursor))
        {
            if (File.Exists(cursor) || Directory.Exists(cursor))
            {
                var attrs = File.GetAttributes(cursor);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    throw new UnauthorizedAccessException($"Reparse point (symlink or junction) detected and blocked at '{cursor}'.");
                }
            }

            if (stopAtRoot is not null && string.Equals(cursor.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), stopAtRoot, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (driveRoot is not null && string.Equals(cursor, driveRoot, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            var parent = Path.GetDirectoryName(cursor);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, cursor, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            cursor = parent;
        }
    }
}

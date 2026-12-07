using System.Text.RegularExpressions;

namespace Gggs.BuildingBlocks.Files;

/// <summary>
/// Validates storage keys. Both adapters route through here, so a traversal sequence in a
/// caller-supplied name is rejected once, in one place.
/// </summary>
public static partial class StorageKey
{
    /// <summary>
    /// Rejects traversal, absolute paths, alternate data streams and control characters, and keeps
    /// keys to a portable character set that behaves the same on Blob Storage and on NTFS.
    /// </summary>
    public static string Sanitize(string relativeKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativeKey);

        string normalized = relativeKey.Replace('\\', '/').Trim('/');

        if (normalized.Length == 0 || normalized.Length > 900)
        {
            throw new ArgumentException("Storage key length is out of range.", nameof(relativeKey));
        }

        if (normalized.Contains("..", StringComparison.Ordinal)
            || normalized.Contains(':', StringComparison.Ordinal)
            || normalized.Contains("//", StringComparison.Ordinal)
            || normalized.Any(char.IsControl))
        {
            throw new ArgumentException("Storage key contains an unsafe path segment.", nameof(relativeKey));
        }

        if (!SafeKeyPattern().IsMatch(normalized))
        {
            throw new ArgumentException("Storage key contains unsupported characters.", nameof(relativeKey));
        }

        return normalized;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._\-/]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeKeyPattern();
}

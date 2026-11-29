using System.Text;

namespace Vyxum.Platform;

/// <summary>Picks the log files for a support bundle: recent ones, newest first, within a size cap.</summary>
internal static class SupportLogFiles
{
    /// <summary>How old a log file may be.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    /// <summary>The most bytes of log files in a bundle: 20 MB.</summary>
    public const long MaxTotalBytes = 20L * 1024 * 1024;

    /// <summary>
    /// Reads <c>*.log</c> files (also rotated ones such as <c>vyxum.log.1</c> or <c>vyxum-20261101.log</c>) of
    /// <paramref name="directory"/> that were written within <paramref name="maxAge"/>, newest first, until
    /// <paramref name="capBytes"/> is used. The file that does not fit whole is cut to its newest lines; no more files follow.
    /// Text is returned unmasked.
    /// </summary>
    public static IReadOnlyList<(string Name, string Text)> Read(string directory, DateTime nowUtc, TimeSpan maxAge, long capBytes)
    {
        var folder = new DirectoryInfo(directory);
        if (!folder.Exists)
        {
            return [];
        }

        var result = new List<(string, string)>();
        var left = capBytes;
        var files = folder.EnumerateFiles("*.log*", SearchOption.TopDirectoryOnly)
            .Where(f => nowUtc - f.LastWriteTimeUtc <= maxAge)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ThenBy(f => f.Name, StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (left <= 0)
            {
                break;
            }

            try
            {
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var length = stream.Length;
                var take = Math.Min(length, left);
                stream.Seek(length - take, SeekOrigin.Begin);
                var buffer = new byte[take];
                stream.ReadExactly(buffer);
                var text = Encoding.UTF8.GetString(buffer);
                if (take < length)
                {
                    // Start at a line boundary: the first line is cut.
                    var newline = text.IndexOf('\n', StringComparison.Ordinal);
                    text = "[... older lines left out to keep the bundle small ...]\n" + (newline < 0 ? string.Empty : text[(newline + 1)..]);
                }

                result.Add((file.Name, text));
                left -= take;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A file that cannot be read is skipped.
            }
        }

        return result;
    }
}

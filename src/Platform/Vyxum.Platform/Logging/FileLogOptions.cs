using Microsoft.Extensions.Configuration;

namespace Vyxum.Platform;

/// <summary>Settings of the rolling log file, read from <c>Vyxum:Logs</c>.</summary>
/// <param name="Directory">The folder the files are written to.</param>
/// <param name="KeepDays">Files older than this many days are deleted.</param>
/// <param name="MaxFileBytes">A file that reaches this size is closed and the next one (<c>-2</c>, <c>-3</c>) is started.</param>
internal sealed record FileLogOptions(string Directory, int KeepDays = FileLogOptions.DefaultKeepDays, long MaxFileBytes = FileLogOptions.DefaultMaxFileBytes)
{
    /// <summary>Configuration key of the number of days to keep.</summary>
    public const string KeepDaysKey = "Vyxum:Logs:KeepDays";

    /// <summary>Days kept when nothing is configured.</summary>
    public const int DefaultKeepDays = 14;

    /// <summary>About 20 MB.</summary>
    public const long DefaultMaxFileBytes = 20L * 1024 * 1024;

    /// <summary>Reads the options; an invalid or missing value falls back to the default.</summary>
    public static FileLogOptions FromConfiguration(IConfiguration configuration, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var keepDays = int.TryParse(configuration[KeepDaysKey], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : DefaultKeepDays;
        return new FileLogOptions(Path.Combine(dataDirectory, "logs"), keepDays);
    }
}

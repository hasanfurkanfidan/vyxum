using Microsoft.Extensions.Configuration;

namespace Vyxum.Agent.Logging;

/// <summary>Settings of the agent's rolling log file, read from <c>Vyxum:Logs</c> (shared with the web application).</summary>
/// <param name="Directory">The folder the files are written to.</param>
/// <param name="KeepDays">Files older than this many days are deleted.</param>
/// <param name="MaxFileBytes">A file that reaches this size is closed and the next one (<c>-2</c>, <c>-3</c>) is started.</param>
public sealed record FileLogOptions(string Directory, int KeepDays = FileLogOptions.DefaultKeepDays, long MaxFileBytes = FileLogOptions.DefaultMaxFileBytes)
{
    /// <summary>Configuration key of the number of days to keep.</summary>
    public const string KeepDaysKey = "Vyxum:Logs:KeepDays";

    /// <summary>Days kept when nothing is configured.</summary>
    public const int DefaultKeepDays = 14;

    /// <summary>About 20 MB.</summary>
    public const long DefaultMaxFileBytes = 20L * 1024 * 1024;

    /// <summary>The <c>logs</c> folder next to the shared settings file, with the configured keep time.</summary>
    public static FileLogOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var keepDays = int.TryParse(configuration[KeepDaysKey], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : DefaultKeepDays;
        var directory = Path.GetDirectoryName(Configuration.SharedSettingsFile.GetPath(configuration))!;
        return new FileLogOptions(Path.Combine(directory, "logs"), keepDays);
    }
}

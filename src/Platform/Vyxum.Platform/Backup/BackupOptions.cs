using System.Globalization;

namespace Vyxum.Platform;

/// <summary>
/// Settings of the automatic backup, bound from <c>Vyxum:Backup</c> (the shared settings file, appsettings.json,
/// environment variables). Every value has a default, so nothing has to be configured.
/// </summary>
public sealed class BackupOptions
{
    /// <summary>Name of the configuration section.</summary>
    public const string SectionName = "Vyxum:Backup";

    /// <summary>The nightly backup time when none is configured: 02:00.</summary>
    public static readonly TimeOnly DefaultNightlyTime = new(2, 0);

    /// <summary>The number of backups kept when none is configured.</summary>
    public const int DefaultKeepCount = 14;

    /// <summary>Whether a backup is taken every night. Default true.</summary>
    public bool NightlyEnabled { get; set; } = true;

    /// <summary>Local time of day of the nightly backup, <c>HH:mm</c>. Default <c>02:00</c>.</summary>
    public string NightlyTime { get; set; } = "02:00";

    /// <summary>How many backups are kept; older ones are deleted after a new one. Default 14, at least 1.</summary>
    public int KeepCount { get; set; } = DefaultKeepCount;

    /// <summary>
    /// SQL Server only: the folder where SQL Server writes backups, <b>as seen by the SQL Server service</b> (it can be on
    /// another computer). Null uses the default backup folder of the SQL Server instance.
    /// </summary>
    public string? SqlServerDirectory { get; set; }

    /// <summary>The nightly time; an unreadable value falls back to the default.</summary>
    internal TimeOnly GetNightlyTime() =>
        TimeOnly.TryParseExact(NightlyTime?.Trim(), ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : DefaultNightlyTime;

    /// <summary>The number of backups to keep, never below one.</summary>
    internal int GetKeepCount() => Math.Max(1, KeepCount);
}

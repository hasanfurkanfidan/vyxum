using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Vyxum.Platform;

/// <summary>
/// Takes a backup with reason <c>nightly</c> once a day at <see cref="BackupOptions.NightlyTime"/> (local time). A computer
/// that is switched off at that time catches up shortly after the next start, when its newest nightly backup is older than
/// a day. A failure is logged and stored for the screen; it never stops the host.
/// </summary>
internal sealed partial class NightlyBackupService(
    DatabaseBackups backups,
    IOptionsMonitor<BackupOptions> options,
    TimeProvider time,
    ILogger<NightlyBackupService> logger) : BackgroundService
{
    /// <summary>Wait after start-up before a missed backup is made up, so that the application is not busy twice.</summary>
    internal static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(5);

    /// <summary>A nightly backup older than this is overdue.</summary>
    internal static readonly TimeSpan Overdue = TimeSpan.FromHours(24);

    /// <summary>A scheduled run is skipped when a nightly backup is newer than this (a catch-up shortly before the time).</summary>
    internal static readonly TimeSpan MinimumGap = TimeSpan.FromHours(12);

    /// <summary>The longest single wait; waking up often keeps the schedule right across clock changes and sleep.</summary>
    internal static readonly TimeSpan MaximumWait = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, time, stoppingToken);
            await RunLoopAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
        catch (Exception exception)
        {
            // The backup is a safety net; it must never take the application down with it.
            LogServiceStopped(logger, exception);
        }
    }

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        // Made up first, so a computer that is only on during the day still gets backups.
        if (options.CurrentValue.NightlyEnabled && IsOverdue(time.GetUtcNow()))
        {
            await TakeAsync(stoppingToken);
        }

        var next = NextRun(options.CurrentValue);
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = next - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait < MaximumWait ? wait : MaximumWait, time, stoppingToken);
            }

            var current = options.CurrentValue;
            if (time.GetUtcNow() < next)
            {
                // Woke up early (long wait split in parts), or the time setting changed meanwhile.
                next = NextRun(current);
                continue;
            }

            if (current.NightlyEnabled && !HasRecentNightly(time.GetUtcNow()))
            {
                await TakeAsync(stoppingToken);
            }

            next = NextRun(current);
        }
    }

    /// <summary>The first run after now.</summary>
    private DateTimeOffset NextRun(BackupOptions current) =>
        NightlySchedule.Next(time.GetUtcNow(), current.GetNightlyTime(), time.LocalTimeZone);

    private bool IsOverdue(DateTimeOffset now)
    {
        var newest = NewestNightly();
        return newest is null || now.UtcDateTime - newest.Value > Overdue;
    }

    private bool HasRecentNightly(DateTimeOffset now)
    {
        var newest = NewestNightly();
        return newest is not null && now.UtcDateTime - newest.Value < MinimumGap;
    }

    private DateTime? NewestNightly() =>
        backups.List().Where(b => b.Reason == DatabaseBackups.NightlyReason).Select(b => (DateTime?)b.CreatedAtUtc).FirstOrDefault();

    /// <summary>Takes one nightly backup and records the result. Never throws, except for cancellation.</summary>
    internal async Task TakeAsync(CancellationToken cancellationToken)
    {
        var at = time.GetUtcNow().UtcDateTime;
        try
        {
            var backup = await backups.CreateBackupAsync(DatabaseBackups.NightlyReason, [], cancellationToken);
            if (backup is not null)
            {
                backups.RecordNightly(new NightlyBackupStatus(at, true, null));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogNightlyFailed(logger, exception);
            Record(at, exception is BackupException known ? known.Code : BackupStrings.Code("Failed"));
        }
    }

    private void Record(DateTime at, string code)
    {
        try
        {
            backups.RecordNightly(new NightlyBackupStatus(at, false, code));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogStatusNotSaved(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The nightly database backup failed.")]
    private static partial void LogNightlyFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The nightly backup service stopped because of an unexpected error. No more automatic backups are taken until Vyxum restarts.")]
    private static partial void LogServiceStopped(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The result of the nightly backup could not be saved.")]
    private static partial void LogStatusNotSaved(ILogger logger, Exception exception);
}

/// <summary>When the nightly backup runs.</summary>
internal static class NightlySchedule
{
    /// <summary>The first moment after <paramref name="after"/> that is <paramref name="at"/> o'clock on the wall clock of <paramref name="zone"/>.</summary>
    public static DateTimeOffset Next(DateTimeOffset after, TimeOnly at, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(after, zone).DateTime;
        for (var day = 0; day <= 2; day++)
        {
            var wall = local.Date.AddDays(day) + at.ToTimeSpan();
            if (zone.IsInvalidTime(wall))
            {
                // The hour skipped by the start of summer time: run an hour later.
                wall = wall.AddHours(1);
            }

            var candidate = new DateTimeOffset(wall, zone.GetUtcOffset(wall));
            if (candidate > after)
            {
                return candidate;
            }
        }

        return after.AddDays(1);
    }
}

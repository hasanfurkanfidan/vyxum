using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Vyxum.Platform;

/// <summary>A copy of the database taken by the platform.</summary>
/// <param name="Path">Full path of the backup file (for SQL Server: a path on the SQL Server computer).</param>
/// <param name="CreatedAtUtc">UTC time the backup was written.</param>
public sealed record DatabaseBackup(string Path, DateTime CreatedAtUtc);

/// <summary>Backups the platform took of the database, e.g. for an About screen.</summary>
public interface IDatabaseBackups
{
    /// <summary>Folder that holds the backups: <c>backups</c> inside the data directory.</summary>
    string Directory { get; }

    /// <summary>The newest backup, or null when there is none.</summary>
    DatabaseBackup? GetLatest();
}

/// <summary>
/// The platform's backup and restore rules, for either database provider (the provider's own work is in an
/// <see cref="IBackupEngine"/>): naming, retention (newest <see cref="BackupOptions.KeepCount"/>), one operation at a
/// time, verification, the safety backup before a restore, and logging.
/// </summary>
internal sealed partial class DatabaseBackups(
    DatabaseSettings settings,
    string directory,
    TimeProvider time,
    IBackupEngine engine,
    BackupIndex index,
    IOptionsMonitor<BackupOptions> options,
    IServiceProvider services,
    ILogger<DatabaseBackups> logger) : IDatabaseBackups
{
    /// <summary>Reason of the backup taken just before a restore.</summary>
    public const string BeforeRestoreReason = "beforerestore";

    /// <summary>Reason of the automatic nightly backup.</summary>
    public const string NightlyReason = "nightly";

    /// <summary>Reason of a backup the person asked for.</summary>
    public const string ManualReason = "manual";

    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Directory { get; } = directory;

    public DatabaseBackup? GetLatest() =>
        List().Select(b => new DatabaseBackup(b.Path, b.CreatedAtUtc)).FirstOrDefault();

    /// <summary>The backups, newest first.</summary>
    public IReadOnlyList<BackupInfo> List() => engine.List();

    /// <summary>The result of the latest automatic backup, or null.</summary>
    public NightlyBackupStatus? LastNightly() => index.LastNightly();

    /// <summary>Records how an automatic backup went, for the screen.</summary>
    public void RecordNightly(NightlyBackupStatus status) => index.SetLastNightly(status);

    /// <summary>
    /// Backs up the database before a change named by <paramref name="reason"/> (used by the schema migration);
    /// returns null when nothing was copied. SQL Server is not backed up here: a failing backup (rights, folder) must
    /// not stop the application from starting, so only a warning is logged and the database administrator's own backup applies.
    /// </summary>
    public async Task<DatabaseBackup?> CreateAsync(string reason, CancellationToken cancellationToken)
    {
        if (settings.Provider != DatabaseProvider.Sqlite)
        {
            LogSqlServerBackupIsExternal(logger, reason);
            return null;
        }

        var backup = await CreateBackupAsync(reason, protect: [], cancellationToken);
        return backup is null ? null : new DatabaseBackup(backup.Path, backup.CreatedAtUtc);
    }

    /// <summary>
    /// Backs up the database now and applies the retention rule. Returns null when there is no database yet.
    /// </summary>
    /// <param name="reason">Why; letters and digits only, for example <c>manual</c>.</param>
    /// <param name="protect">Ids of backups the rotation must not delete.</param>
    /// <exception cref="BackupException">The backup failed for a reason the person can act on.</exception>
    public async Task<BackupInfo?> CreateBackupAsync(string reason, IReadOnlyCollection<string> protect, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await CreateLockedAsync(reason, protect, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Restores the backup <paramref name="id"/> after verifying it and taking a <c>beforerestore</c> backup of the current
    /// data, then brings the schema up to date (an older backup may need migrations).
    /// </summary>
    /// <exception cref="BackupException">The backup is unknown (<c>NotFound</c>), broken (<c>Invalid</c>), the safety backup failed, or the restore failed.</exception>
    public async Task<BackupInfo> RestoreAsync(string id, CancellationToken cancellationToken)
    {
        BackupInfo backup;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            // Only a backup in the list can be named; an id is never a path.
            backup = List().FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.Ordinal))
                ?? throw new BackupException("NotFound", $"There is no backup named '{id}'.");

            LogRestoreStarted(logger, backup.Id);
            await engine.VerifyAsync(backup, cancellationToken);

            BackupInfo? safety;
            try
            {
                // The rotation this backup triggers must not delete the backup about to be restored.
                safety = await CreateLockedAsync(BeforeRestoreReason, [backup.Id], cancellationToken);
            }
            catch (Exception exception) when (exception is BackupException or IOException or UnauthorizedAccessException)
            {
                LogSafetyBackupFailed(logger, backup.Id, exception);
                throw new BackupException("BeforeRestoreFailed", "The backup of the current data failed, so nothing was restored.", exception);
            }

            if (safety is null)
            {
                // No database file yet: there is nothing to lose and nothing to protect.
                LogNothingToBackUpBeforeRestore(logger);
            }

            try
            {
                await engine.RestoreAsync(backup, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogRestoreFailed(logger, backup.Id, exception);
                throw exception as BackupException
                    ?? new BackupException("RestoreInterrupted", "The restore failed.", exception);
            }
        }
        finally
        {
            _gate.Release();
        }

        // Outside the lock: the initializer may take a backup of its own before migrating an older schema.
        // Resolved here because the initializer depends on this class.
        await services.GetRequiredService<IModuleDatabaseInitializer>().InitializeAsync(cancellationToken);
        services.GetService<LicenseManager>()?.Invalidate();
        LogRestored(logger, backup.Id, backup.CreatedAtUtc);
        return backup;
    }

    private async Task<BackupInfo?> CreateLockedAsync(string reason, IReadOnlyCollection<string> protect, CancellationToken cancellationToken)
    {
        var backup = await engine.CreateAsync(reason, time.GetLocalNow(), cancellationToken);
        if (backup is null)
        {
            return null;
        }

        LogBackupCreated(logger, backup.Path, backup.Reason, backup.SizeBytes);
        DeleteOld(protect.Append(backup.Id).ToHashSet(StringComparer.Ordinal));
        return backup;
    }

    /// <summary>Keeps the newest backups; the ones in <paramref name="protect"/> are never deleted (and still count).</summary>
    private void DeleteOld(HashSet<string> protect)
    {
        var keep = options.CurrentValue.GetKeepCount();
        foreach (var old in List().Skip(keep).Where(b => !protect.Contains(b.Id)))
        {
            if (engine.Delete(old))
            {
                LogBackupDeleted(logger, old.Path);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Backed up the database to {Path} (reason {Reason}, {Size} bytes).")]
    private static partial void LogBackupCreated(ILogger logger, string path, string reason, long size);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted the old database backup {Path}.")]
    private static partial void LogBackupDeleted(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Restore of backup {Id} requested.")]
    private static partial void LogRestoreStarted(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Error, Message = "The backup of the current data failed; backup {Id} was not restored.")]
    private static partial void LogSafetyBackupFailed(ILogger logger, string id, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "There was no database to back up before the restore.")]
    private static partial void LogNothingToBackUpBeforeRestore(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Restoring backup {Id} failed.")]
    private static partial void LogRestoreFailed(ILogger logger, string id, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Restored the database from backup {Id} taken at {CreatedAtUtc:O}.")]
    private static partial void LogRestored(ILogger logger, string id, DateTime createdAtUtc);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "The SQL Server database is about to change ({Reason}) and is not backed up by Vyxum at this point. " +
                  "Backing up SQL Server before a schema change is the database administrator's responsibility.")]
    private static partial void LogSqlServerBackupIsExternal(ILogger logger, string reason);
}

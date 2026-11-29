namespace Vyxum.Platform;

/// <summary>
/// What a database provider needs to back up and restore its database, and where it keeps the backups. The platform's
/// rules (names, retention, order of steps, logging) are in <see cref="DatabaseBackups"/>; this is only the part that
/// differs by provider. The provider-specific SQL of SQL Server lives in <see cref="SqlServerBackupEngine"/> and nowhere else.
/// </summary>
internal interface IBackupEngine
{
    /// <summary>The backups that exist, newest first.</summary>
    IReadOnlyList<BackupInfo> List();

    /// <summary>Writes a backup of the live database; null when there is nothing to back up yet.</summary>
    /// <param name="reason">Letters and digits only; part of the backup's name.</param>
    /// <param name="localNow">The local time used in the name.</param>
    /// <exception cref="BackupException">The backup could not be taken for a reason the person can act on.</exception>
    Task<BackupInfo?> CreateAsync(string reason, DateTimeOffset localNow, CancellationToken cancellationToken);

    /// <summary>Checks that the backup is intact and belongs to this application.</summary>
    /// <exception cref="BackupException">It is broken or foreign (<c>Invalid</c>), or the check could not run.</exception>
    Task VerifyAsync(BackupInfo backup, CancellationToken cancellationToken);

    /// <summary>Replaces the live database with the backup. Callers verify the backup first.</summary>
    Task RestoreAsync(BackupInfo backup, CancellationToken cancellationToken);

    /// <summary>Deletes a backup, as far as that is possible from here; returns whether its file is gone.</summary>
    bool Delete(BackupInfo backup);
}

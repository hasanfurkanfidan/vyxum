using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Vyxum.Platform;

/// <summary>
/// Backs up and restores a SQL Server database with SQL Server's own BACKUP and RESTORE.
/// </summary>
/// <remarks>
/// <para>
/// CLAUDE.md allows no provider-specific SQL, with one approved, narrow exception: backing up and restoring a SQL Server
/// database cannot be done with LINQ or EF Core. All of that SQL is in this class; no module and no other platform class
/// contains any (an architecture test checks it). The database name is bracket-quoted (<see cref="Quote"/>), every
/// path is a parameter.
/// </para>
/// <para>
/// The backup file is written by the SQL Server service, so the folder is the one the SQL Server service sees
/// (<see cref="BackupOptions.SqlServerDirectory"/>, or the instance's default backup folder). The list of backups is kept in
/// <see cref="BackupIndex"/> because that folder may be on another computer.
/// </para>
/// </remarks>
internal sealed partial class SqlServerBackupEngine(
    DatabaseSettings settings,
    BackupIndex index,
    IOptionsMonitor<BackupOptions> options,
    ILogger<SqlServerBackupEngine> logger) : IBackupEngine
{
    private const string FileExtension = ".bak";

    /// <summary>A backup of a big database can take long; the limit only stops a command that hangs.</summary>
    private const int CommandTimeoutSeconds = 3600;

    private string DatabaseName => new SqlConnectionStringBuilder(settings.ConnectionString).InitialCatalog;

    /// <summary>Quotes an identifier: wraps it in brackets and doubles every closing bracket.</summary>
    internal static string Quote(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

    /// <summary>Joins a folder and a file name with the separator the folder itself uses (the SQL Server computer may not run Windows).</summary>
    internal static string Combine(string directory, string fileName)
    {
        var separator = directory.Contains('\\', StringComparison.Ordinal) ? '\\' : '/';
        return directory.EndsWith(separator) ? directory + fileName : directory + separator + fileName;
    }

    public IReadOnlyList<BackupInfo> List() => index.Backups();

    public async Task<BackupInfo?> CreateAsync(string reason, DateTimeOffset localNow, CancellationToken cancellationToken)
    {
        var database = DatabaseName;
        try
        {
            await using var connection = await OpenMasterAsync(cancellationToken);
            var directory = await BackupDirectoryAsync(connection, cancellationToken);
            var id = NewId(reason, localNow);
            var path = Combine(directory, id);

            try
            {
                await using var backup = Command(connection,
                    $"BACKUP DATABASE {Quote(database)} TO DISK = @path WITH COPY_ONLY, INIT, CHECKSUM;", path);
                await backup.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (SqlException exception) when (exception.Errors.Cast<SqlError>().Any(e => e.Number is 3201 or 3202 or 3013 or 5 or 112))
            {
                var account = await TryServiceAccountAsync(connection, cancellationToken);
                var hint = $" Folder: {directory}." + (account is null ? string.Empty : $" SQL Server service account: {account}.")
                    + " Set Vyxum:Backup:SqlServerDirectory in vyxum.json to a folder this account can write.";
                throw new BackupException("SqlServerPathNotWritable", $"SQL Server could not write the backup file: {exception.Message}{hint}", exception);
            }

            var header = await ReadHeaderAsync(connection, path, cancellationToken);
            var info = new BackupInfo(id, localNow.UtcDateTime, ReasonOfId(id), header.SizeBytes, path);
            index.Add(info);
            return info;
        }
        catch (SqlException exception)
        {
            throw Map(exception, "backup");
        }
    }

    public async Task VerifyAsync(BackupInfo backup, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await OpenMasterAsync(cancellationToken);
            await using (var verify = Command(connection, "RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM;", backup.Path))
            {
                await verify.ExecuteNonQueryAsync(cancellationToken);
            }

            var header = await ReadHeaderAsync(connection, backup.Path, cancellationToken);
            if (!string.Equals(header.DatabaseName, DatabaseName, StringComparison.OrdinalIgnoreCase))
            {
                throw new BackupException("Invalid", $"The backup {backup.Id} is of the database '{header.DatabaseName}', not of '{DatabaseName}'.");
            }
        }
        catch (SqlException exception)
        {
            throw Map(exception, "verify");
        }
    }

    public async Task RestoreAsync(BackupInfo backup, CancellationToken cancellationToken)
    {
        var quoted = Quote(DatabaseName);
        try
        {
            await using var connection = await OpenMasterAsync(cancellationToken);
            try
            {
                // One batch: nobody can connect between taking the database single-user and the restore.
                await using var restore = Command(connection,
                    $"ALTER DATABASE {quoted} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
                    $"RESTORE DATABASE {quoted} FROM DISK = @path WITH REPLACE, CHECKSUM; " +
                    $"ALTER DATABASE {quoted} SET MULTI_USER;", backup.Path);
                await restore.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (SqlException)
            {
                await TryMultiUserAsync(connection, quoted);
                throw;
            }
        }
        catch (SqlException exception)
        {
            throw Map(exception, "restore");
        }
        finally
        {
            // Pooled connections were closed by ROLLBACK IMMEDIATE.
            SqlConnection.ClearAllPools();
        }
    }

    public bool Delete(BackupInfo backup)
    {
        index.Remove(backup.Id);
        try
        {
            // Reachable only when the SQL Server folder is on this computer (or a share this account can use).
            if (File.Exists(backup.Path))
            {
                File.Delete(backup.Path);
                return true;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            LogBackupFileNotDeleted(logger, backup.Path, exception);
            return false;
        }

        LogBackupFileNotReachable(logger, backup.Path);
        return false;
    }

    private async Task<SqlConnection> OpenMasterAsync(CancellationToken cancellationToken)
    {
        var builder = new SqlConnectionStringBuilder(settings.ConnectionString) { InitialCatalog = "master", Pooling = false };
        var connection = new SqlConnection(builder.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>The questions the folder search asks SQL Server (each one is a small query in <see cref="RunProbeAsync"/>).</summary>
    internal enum FolderProbe
    {
        /// <summary><c>SERVERPROPERTY('InstanceDefaultBackupPath')</c>: NULL on LocalDB and on older or some Express installs.</summary>
        DefaultBackupPath,

        /// <summary><c>SERVERPROPERTY('InstanceDefaultDataPath')</c>.</summary>
        DefaultDataPath,

        /// <summary>The first data file of the database, seen from inside the database (<c>sys.database_files</c>, needs only the public role).</summary>
        DatabaseFile,

        /// <summary>The first data file of the database from <c>sys.master_files</c> (rows may be hidden without server-level rights).</summary>
        MasterFile,

        /// <summary>The SQL Server service account (<c>sys.dm_server_services</c>, needs VIEW SERVER STATE): only a hint for messages.</summary>
        ServiceAccount,
    }

    /// <summary>Asks SQL Server one <see cref="FolderProbe"/> question; null when it has no answer. Tests replace it.</summary>
    internal delegate Task<string?> ProbeQuery(FolderProbe probe, CancellationToken cancellationToken);

    /// <summary>
    /// The folder the SQL Server service writes backups to: the configured one; else the instance's default backup folder;
    /// else its default data folder; else the folder of the database's own data file (the service account can surely write
    /// there, and LocalDB reports no instance defaults). A probe that fails (for example a missing permission) or returns
    /// nothing is skipped. The chosen folder and the reason are logged.
    /// </summary>
    /// <exception cref="BackupException">Nothing works: <c>SqlServerNoDirectory</c>.</exception>
    internal static async Task<string> ResolveDirectoryAsync(string? configured, ProbeQuery query, ILogger logger, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            LogFolderChosen(logger, configured.Trim(), "it is set in Vyxum:Backup:SqlServerDirectory");
            return configured.Trim();
        }

        foreach (var (probe, reason, isFile) in new[]
        {
            (FolderProbe.DefaultBackupPath, "SQL Server reports it as the instance default backup folder", false),
            (FolderProbe.DefaultDataPath, "SQL Server reports no default backup folder, so the instance default data folder is used", false),
            (FolderProbe.DatabaseFile, "SQL Server reports no default folders, so the folder of the database's data file is used", true),
            (FolderProbe.MasterFile, "SQL Server reports no default folders, so the folder of the database's data file (master_files) is used", true),
        })
        {
            string? value;
            try
            {
                value = await query(probe, cancellationToken);
            }
            catch (SqlException exception)
            {
                LogProbeFailed(logger, probe.ToString(), exception);
                continue;
            }

            var folder = isFile ? DirectoryOf(value) : value?.Trim();
            if (!string.IsNullOrEmpty(folder))
            {
                LogFolderChosen(logger, folder, reason);
                return folder;
            }
        }

        throw new BackupException(
            "SqlServerNoDirectory",
            "SQL Server did not report a folder for backups (no default backup folder, default data folder or data file folder); set Vyxum:Backup:SqlServerDirectory to a folder the SQL Server service account can write.");
    }

    /// <summary>The folder part of a file path, with either separator; null for an empty or folder-less path.</summary>
    internal static string? DirectoryOf(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        var cut = filePath.LastIndexOfAny(['\\', '/']);
        return cut > 0 ? filePath[..cut] : null;
    }

    private Task<string> BackupDirectoryAsync(SqlConnection connection, CancellationToken cancellationToken) =>
        ResolveDirectoryAsync(options.CurrentValue.SqlServerDirectory, (probe, ct) => RunProbeAsync(connection, probe, ct), logger, cancellationToken);

    private async Task<string?> RunProbeAsync(SqlConnection connection, FolderProbe probe, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        switch (probe)
        {
            case FolderProbe.DefaultBackupPath:
                command.CommandText = "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(512));";
                break;
            case FolderProbe.DefaultDataPath:
                command.CommandText = "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(512));";
                break;
            case FolderProbe.DatabaseFile:
                command.CommandText = $"SELECT TOP (1) CAST(physical_name AS nvarchar(512)) FROM {Quote(DatabaseName)}.sys.database_files WHERE type = 0 ORDER BY file_id;";
                break;
            case FolderProbe.MasterFile:
                command.CommandText = "SELECT TOP (1) CAST(physical_name AS nvarchar(512)) FROM sys.master_files WHERE database_id = DB_ID(@name) AND type = 0 ORDER BY file_id;";
                command.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = DatabaseName });
                break;
            default:
                command.CommandText = "SELECT TOP (1) CAST(service_account AS nvarchar(512)) FROM sys.dm_server_services WHERE servicename LIKE N'SQL Server (%';";
                break;
        }

        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    /// <summary>The service account name for a message, or null when SQL Server does not tell (it needs VIEW SERVER STATE).</summary>
    private async Task<string?> TryServiceAccountAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            return await RunProbeAsync(connection, FolderProbe.ServiceAccount, cancellationToken);
        }
        catch (SqlException)
        {
            return null;
        }
    }

    private static SqlCommand Command(SqlConnection connection, string text, string path)
    {
        var command = connection.CreateCommand();
        command.CommandText = text;
        command.CommandTimeout = CommandTimeoutSeconds;
        command.Parameters.Add(new SqlParameter("@path", SqlDbType.NVarChar, 512) { Value = path });
        return command;
    }

    private static async Task<(string DatabaseName, long SizeBytes)> ReadHeaderAsync(
        SqlConnection connection, string path, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, "RESTORE HEADERONLY FROM DISK = @path;", path);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new BackupException("Invalid", $"The backup file {path} has no backup header.");
        }

        var name = reader.GetString(reader.GetOrdinal("DatabaseName"));
        var size = reader.GetValue(reader.GetOrdinal("BackupSize"));
        return (name, Convert.ToInt64(size, CultureInfo.InvariantCulture));
    }

    private async Task TryMultiUserAsync(SqlConnection connection, string quotedDatabase)
    {
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"ALTER DATABASE {quotedDatabase} SET MULTI_USER;";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (SqlException exception)
        {
            LogMultiUserFailed(logger, exception);
        }
    }

    private string NewId(string reason, DateTimeOffset localNow)
    {
        var name = BackupNaming.BaseName(reason, localNow);
        var known = index.Backups().Select(b => b.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var id = name + FileExtension;
        for (var i = 2; known.Contains(id); i++)
        {
            id = $"{name}-{i}{FileExtension}";
        }

        return id;
    }

    private static string ReasonOfId(string id) => SqliteBackupEngine.ReasonOf(id);

    /// <summary>Turns a SQL Server error into a message a person can act on; anything unknown stays a plain failure.</summary>
    private static BackupException Map(SqlException exception, string action)
    {
        var numbers = exception.Errors.Cast<SqlError>().Select(e => e.Number).ToHashSet();

        // 229, 262, 300, 15247: permission denied. 18456, 4060: the login cannot be used.
        if (numbers.Overlaps([229, 262, 300, 297, 15247, 18456, 4060]))
        {
            return new BackupException("SqlServerNoPermission", $"SQL Server refused to {action} the database: {exception.Message}", exception);
        }

        // 3201: the backup device cannot be opened (missing folder or no rights); 3013/3202: write error.
        if (numbers.Overlaps([3201, 3202, 3013]))
        {
            return new BackupException("SqlServerPathNotWritable", $"SQL Server could not use the backup file while trying to {action}: {exception.Message}", exception);
        }

        // 3241-3243, 3203, 3183, 3167, 3189: damaged, incomplete or unreadable backup.
        if (numbers.Overlaps([3241, 3242, 3243, 3203, 3183, 3189, 3267, 3254]))
        {
            return new BackupException("Invalid", $"SQL Server found the backup file unusable while trying to {action}: {exception.Message}", exception);
        }

        return new BackupException("Failed", $"SQL Server could not {action} the database: {exception.Message}", exception);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "SQL Server backups are written to {Folder} because {Reason}.")]
    private static partial void LogFolderChosen(ILogger logger, string folder, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "SQL Server could not tell the backup folder with {Probe}; trying the next way.")]
    private static partial void LogProbeFailed(ILogger logger, string probe, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete the old database backup file {Path}.")]
    private static partial void LogBackupFileNotDeleted(ILogger logger, string path, Exception exception);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "The old SQL Server backup file {Path} is not reachable from Vyxum; it was removed from Vyxum's list only. Delete it on the SQL Server computer when it is no longer needed.")]
    private static partial void LogBackupFileNotReachable(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "The database could not be set back to multi-user mode after a failed restore. Check the database in SQL Server.")]
    private static partial void LogMultiUserFailed(ILogger logger, Exception exception);
}

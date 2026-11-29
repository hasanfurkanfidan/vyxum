using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Vyxum.Platform;

/// <summary>
/// Backs up a SQLite file database with the SQLite online backup API into
/// <c>&lt;DataDirectory&gt;/backups/vyxum-&lt;yyyyMMdd-HHmmss&gt;-&lt;reason&gt;.db</c> (local time). The backup folder is the list.
/// </summary>
internal sealed partial class SqliteBackupEngine(DatabaseSettings settings, string directory, ILogger<SqliteBackupEngine> logger) : IBackupEngine
{
    internal const string FilePrefix = "vyxum-";
    internal const string FileExtension = ".db";

    /// <summary>Table of installed modules; the platform's table that predates the migrations history table.</summary>
    private const string LegacyModulesTable = "__vyxum_modules";

    public IReadOnlyList<BackupInfo> List()
    {
        var folder = new DirectoryInfo(directory);
        if (!folder.Exists)
        {
            return [];
        }

        return folder.GetFiles(FilePrefix + "*" + FileExtension)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ThenByDescending(f => f.Name, StringComparer.Ordinal)
            .Select(f => new BackupInfo(f.Name, f.LastWriteTimeUtc, ReasonOf(f.Name), f.Length, f.FullName))
            .ToList();
    }

    public async Task<BackupInfo?> CreateAsync(string reason, DateTimeOffset localNow, CancellationToken cancellationToken)
    {
        var source = new SqliteConnectionStringBuilder(settings.ConnectionString);
        if (source.Mode == SqliteOpenMode.Memory || string.IsNullOrEmpty(source.DataSource) || source.DataSource == ":memory:" ||
            !File.Exists(source.DataSource))
        {
            return null;
        }

        Directory.CreateDirectory(directory);
        var path = NewFilePath(reason, localNow);
        var temporary = path + ".tmp";
        try
        {
            var destination = new SqliteConnectionStringBuilder { DataSource = temporary, Pooling = false }.ToString();
            await using (var from = new SqliteConnection(settings.ConnectionString))
            await using (var to = new SqliteConnection(destination))
            {
                await from.OpenAsync(cancellationToken);
                await to.OpenAsync(cancellationToken);
                from.BackupDatabase(to);
            }

            // Only a finished copy gets the name the list looks for.
            File.Move(temporary, path);
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            throw new BackupException("Failed", "The SQLite backup could not be written to " + path + ".", exception);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }

        var file = new FileInfo(path);
        return new BackupInfo(file.Name, file.LastWriteTimeUtc, ReasonOf(file.Name), file.Length, file.FullName);
    }

    public Task VerifyAsync(BackupInfo backup, CancellationToken cancellationToken)
    {
        try
        {
            var readOnly = new SqliteConnectionStringBuilder { DataSource = backup.Path, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            using var connection = new SqliteConnection(readOnly.ToString());
            connection.Open();

            using (var check = connection.CreateCommand())
            {
                check.CommandText = "PRAGMA integrity_check;";
                var results = new List<string>();
                using var reader = check.ExecuteReader();
                while (reader.Read())
                {
                    results.Add(reader.GetString(0));
                }

                if (results.Count != 1 || !string.Equals(results[0], "ok", StringComparison.OrdinalIgnoreCase))
                {
                    throw new BackupException("Invalid", $"The backup {backup.Id} failed the SQLite integrity check: {string.Join("; ", results.Take(3))}");
                }
            }

            using var history = connection.CreateCommand();
            // The migrations history table, or the module table of a database created before migrations existed
            // (its backups, taken before the first migration, have no history table yet).
            history.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN (@history, @legacy);";
            history.Parameters.AddWithValue("@history", PlatformDbContext.MigrationsHistoryTable);
            history.Parameters.AddWithValue("@legacy", LegacyModulesTable);
            if (Convert.ToInt64(history.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
            {
                throw new BackupException("Invalid", $"The backup {backup.Id} has no {PlatformDbContext.MigrationsHistoryTable} table, so it is not a Vyxum database.");
            }
        }
        catch (SqliteException exception)
        {
            throw new BackupException("Invalid", $"The backup {backup.Id} is not a readable SQLite database.", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new BackupException("Invalid", $"The backup {backup.Id} could not be read.", exception);
        }

        return Task.CompletedTask;
    }

    public Task RestoreAsync(BackupInfo backup, CancellationToken cancellationToken)
    {
        try
        {
            var readOnly = new SqliteConnectionStringBuilder { DataSource = backup.Path, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            var live = new SqliteConnectionStringBuilder(settings.ConnectionString) { Pooling = false };
            using var from = new SqliteConnection(readOnly.ToString());
            using var to = new SqliteConnection(live.ToString());
            from.Open();
            to.Open();
            from.BackupDatabase(to);
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            throw new BackupException("Failed", $"The backup {backup.Id} could not be copied into the database.", exception);
        }
        finally
        {
            // Connections of the pool still hold pages of the replaced data.
            SqliteConnection.ClearAllPools();
        }

        return Task.CompletedTask;
    }

    public bool Delete(BackupInfo backup)
    {
        try
        {
            File.Delete(backup.Path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogBackupNotDeleted(logger, backup.Path, exception);
            return false;
        }
    }

    /// <summary>
    /// The reason in a name like <c>vyxum-20261121-100000-nightly.db</c> or <c>...-nightly-2.db</c>; the installer's copies
    /// (<c>vyxum-20261121-100000-before-setup-0.1.0.db</c>) are <c>beforesetup</c>.
    /// </summary>
    internal static string ReasonOf(string fileName)
    {
        var parts = Path.GetFileNameWithoutExtension(fileName).Split('-');
        if (parts.Length >= 5 && parts[3] == "before" && parts[4] == "setup")
        {
            return "beforesetup";
        }

        return parts.Length >= 4 ? parts[3] : string.Empty;
    }

    private string NewFilePath(string reason, DateTimeOffset localNow)
    {
        var name = BackupNaming.BaseName(reason, localNow);
        var path = Path.Combine(directory, name + FileExtension);
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(directory, $"{name}-{i}{FileExtension}");
        }

        return path;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file is not listed and is harmless.
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete the old database backup {Path}.")]
    private static partial void LogBackupNotDeleted(ILogger logger, string path, Exception exception);
}

/// <summary>The common part of the backup file names, <c>vyxum-yyyyMMdd-HHmmss-reason</c>.</summary>
internal static class BackupNaming
{
    /// <summary>The name without extension; the reason keeps only ASCII letters and digits.</summary>
    public static string BaseName(string reason, DateTimeOffset localNow)
    {
        var safeReason = new string(reason.Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();
        if (safeReason.Length == 0)
        {
            safeReason = "backup";
        }

        return SqliteBackupEngine.FilePrefix + localNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + safeReason;
    }
}

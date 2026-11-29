using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Vyxum.Platform;

/// <summary>
/// A small JSON file, <c>&lt;DataDirectory&gt;/backups/index.json</c>, that Vyxum owns. It records the result of the latest
/// automatic backup (both providers) and, for SQL Server, each backup Vyxum made (path, time, reason, size): the backup
/// files are written by the SQL Server service, possibly on another computer, so listing a folder would not work.
/// A plain file keeps the platform database-agnostic and works while the database itself is being restored.
/// </summary>
/// <remarks>Writes go to a temporary file that replaces the index, so a crash never leaves half a file. A damaged index is treated as empty.</remarks>
internal sealed partial class BackupIndex(string path, ILogger<BackupIndex> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly Lock _lock = new();

    /// <summary>Full path of the index file.</summary>
    public string Path { get; } = path;

    /// <summary>The recorded SQL Server backups, newest first.</summary>
    public IReadOnlyList<BackupInfo> Backups()
    {
        lock (_lock)
        {
            return Read().Backups
                .Select(b => new BackupInfo(b.Id, DateTime.SpecifyKind(b.CreatedAtUtc, DateTimeKind.Utc), b.Reason, b.SizeBytes, b.Path))
                .OrderByDescending(b => b.CreatedAtUtc)
                .ThenByDescending(b => b.Id, StringComparer.Ordinal)
                .ToList();
        }
    }

    /// <summary>The result of the latest automatic backup, or null.</summary>
    public NightlyBackupStatus? LastNightly()
    {
        lock (_lock)
        {
            var last = Read().LastNightly;
            return last is null ? null : new NightlyBackupStatus(DateTime.SpecifyKind(last.AtUtc, DateTimeKind.Utc), last.Succeeded, last.ErrorCode);
        }
    }

    /// <summary>Records a backup.</summary>
    public void Add(BackupInfo backup)
    {
        lock (_lock)
        {
            var model = Read();
            model.Backups.RemoveAll(b => b.Id == backup.Id);
            model.Backups.Add(new Entry(backup.Id, backup.Path, backup.CreatedAtUtc, backup.Reason, backup.SizeBytes));
            Write(model);
        }
    }

    /// <summary>Forgets a backup.</summary>
    public void Remove(string id)
    {
        lock (_lock)
        {
            var model = Read();
            if (model.Backups.RemoveAll(b => b.Id == id) > 0)
            {
                Write(model);
            }
        }
    }

    /// <summary>Records the result of an automatic backup.</summary>
    public void SetLastNightly(NightlyBackupStatus status)
    {
        lock (_lock)
        {
            var model = Read();
            model.LastNightly = new Status(status.AtUtc, status.Succeeded, status.ErrorCode);
            Write(model);
        }
    }

    private Model Read()
    {
        try
        {
            if (!File.Exists(Path))
            {
                return new Model();
            }

            return JsonSerializer.Deserialize<Model>(File.ReadAllText(Path), Json) ?? new Model();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            LogIndexUnreadable(logger, Path, exception);
            return new Model();
        }
    }

    private void Write(Model model)
    {
        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = Path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(model, Json));
        File.Move(temporary, Path, overwrite: true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The backup index {Path} could not be read; it is treated as empty.")]
    private static partial void LogIndexUnreadable(ILogger logger, string path, Exception exception);

    private sealed class Model
    {
        public int Version { get; set; } = 1;

        public List<Entry> Backups { get; set; } = [];

        public Status? LastNightly { get; set; }
    }

    private sealed record Entry(string Id, string Path, DateTime CreatedAtUtc, string Reason, long SizeBytes);

    private sealed record Status(DateTime AtUtc, bool Succeeded, string? ErrorCode);
}

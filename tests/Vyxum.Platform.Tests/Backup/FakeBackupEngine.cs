namespace Vyxum.Platform.Tests.Backup;

/// <summary>An in-memory backup engine: lists what it "wrote" and can be told to fail.</summary>
internal sealed class FakeBackupEngine : IBackupEngine
{
    private readonly List<BackupInfo> _backups = [];
    private int _counter;

    public Exception? CreateFails { get; set; }

    public Exception? VerifyFails { get; set; }

    /// <summary>Fail only the backups with this reason.</summary>
    public string? CreateFailsForReason { get; set; }

    public List<string> Restored { get; } = [];

    public List<string> Deleted { get; } = [];

    public List<string> Log { get; } = [];

    public IReadOnlyList<BackupInfo> List() =>
        [.. _backups.OrderByDescending(b => b.CreatedAtUtc).ThenByDescending(b => b.Id, StringComparer.Ordinal)];

    public void Seed(string reason, DateTime createdAtUtc)
    {
        var id = $"vyxum-{++_counter:0000}-{reason}.db";
        _backups.Add(new BackupInfo(id, createdAtUtc, reason, 10, "/fake/" + id));
    }

    public Task<BackupInfo?> CreateAsync(string reason, DateTimeOffset localNow, CancellationToken cancellationToken)
    {
        Log.Add("create " + reason);
        if (CreateFails is not null && (CreateFailsForReason is null || CreateFailsForReason == reason))
        {
            throw CreateFails;
        }

        var id = $"vyxum-{++_counter:0000}-{reason}.db";
        var info = new BackupInfo(id, localNow.UtcDateTime, reason, 10, "/fake/" + id);
        _backups.Add(info);
        return Task.FromResult<BackupInfo?>(info);
    }

    public Task VerifyAsync(BackupInfo backup, CancellationToken cancellationToken)
    {
        Log.Add("verify " + backup.Id);
        return VerifyFails is null ? Task.CompletedTask : throw VerifyFails;
    }

    public Task RestoreAsync(BackupInfo backup, CancellationToken cancellationToken)
    {
        Log.Add("restore " + backup.Id);
        Restored.Add(backup.Id);
        return Task.CompletedTask;
    }

    public bool Delete(BackupInfo backup)
    {
        Deleted.Add(backup.Id);
        _backups.RemoveAll(b => b.Id == backup.Id);
        return true;
    }
}

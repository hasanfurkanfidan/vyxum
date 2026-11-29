using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Vyxum.Platform.Tests.Backup;

/// <summary>A <see cref="DatabaseBackups"/> over a <see cref="FakeBackupEngine"/> and a manual clock.</summary>
internal sealed class BackupHarness : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vyxum-backup-tests", Guid.NewGuid().ToString("N"));

    public BackupHarness(BackupOptions? options = null, DateTimeOffset? start = null)
    {
        Options = new FixedOptions(options ?? new BackupOptions());
        Time = new ManualTimeProvider(start ?? new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        Initializer = new CountingInitializer();
        Index = new BackupIndex(Path.Combine(_directory, "index.json"), NullLogger<BackupIndex>.Instance);
        var services = new ServiceCollection().AddSingleton<IModuleDatabaseInitializer>(Initializer).BuildServiceProvider();
        Backups = new DatabaseBackups(
            DatabaseSettings.DefaultSqlite(_directory), _directory, Time, Engine, Index, Options, services, NullLogger<DatabaseBackups>.Instance);
    }

    public FakeBackupEngine Engine { get; } = new();

    public ManualTimeProvider Time { get; }

    public FixedOptions Options { get; }

    public BackupIndex Index { get; }

    public CountingInitializer Initializer { get; }

    public DatabaseBackups Backups { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Nothing was written, or the folder is already gone.
        }
    }

    internal sealed class FixedOptions(BackupOptions value) : IOptionsMonitor<BackupOptions>
    {
        public BackupOptions CurrentValue { get; } = value;

        public BackupOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<BackupOptions, string?> listener) => null;
    }

    internal sealed class CountingInitializer : IModuleDatabaseInitializer
    {
        public int Runs { get; private set; }

        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            Runs++;
            return Task.CompletedTask;
        }
    }
}

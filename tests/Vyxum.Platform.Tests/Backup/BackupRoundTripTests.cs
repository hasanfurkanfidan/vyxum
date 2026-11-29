using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.Platform.Tests.Backup;

/// <summary>Real backups and restores against a real database: SQLite files, and SQL Server when VYXUM_TEST_SQLSERVER is set.</summary>
public class BackupRoundTripTests
{
    private const string Key = "test.backup.value";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TestDatabase CreateOrSkip(DatabaseProvider provider)
    {
        var reason = TestDatabase.GetUnavailableReason(provider);
        if (reason is not null)
        {
            Assert.Skip(reason);
        }

        return TestDatabase.Create(provider);
    }

    private static async Task SetAsync(TestModuleHost host, string? value)
    {
        await using var scope = host.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IPlatformSettings>().SetAsync(Key, value, Ct);
    }

    private static async Task<string?> GetAsync(TestModuleHost host)
    {
        await using var scope = host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IPlatformSettings>().GetAsync(Key, Ct);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task A_restore_brings_back_the_data_of_the_backup_and_can_itself_be_undone(DatabaseProvider provider)
    {
        await using var database = CreateOrSkip(provider);
        await using var host = await TestModuleHost.StartAsync(database);
        var backups = host.Services.GetRequiredService<DatabaseBackups>();
        try
        {
            await SetAsync(host, "before");
            var backup = await backups.CreateBackupAsync("manual", [], Ct);
            backup.ShouldNotBeNull();
            backup.Reason.ShouldBe("manual");
            backup.SizeBytes.ShouldBeGreaterThan(0);
            backups.List().Select(b => b.Id).ShouldContain(backup.Id);

            await SetAsync(host, "after");
            (await GetAsync(host)).ShouldBe("after");

            await backups.RestoreAsync(backup.Id, Ct);

            (await GetAsync(host)).ShouldBe("before");
            var safety = backups.List().Single(b => b.Reason == "beforerestore");

            // The backup taken before the restore holds what was lost, so the restore can be undone.
            await backups.RestoreAsync(safety.Id, Ct);
            (await GetAsync(host)).ShouldBe("after");
            backups.List().Count(b => b.Reason == "beforerestore").ShouldBe(2);
            backups.List().Select(b => b.Id).ShouldContain(backup.Id);
        }
        finally
        {
            // SQL Server writes .bak files next to its own data; remove them when that folder is reachable.
            foreach (var written in backups.List().Where(b => b.Path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    File.Delete(written.Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Not reachable from here.
                }
            }
        }
    }

    [Fact]
    public async Task A_sqlite_backup_is_a_complete_copy_taken_with_a_name_the_list_understands()
    {
        await using var database = CreateOrSkip(DatabaseProvider.Sqlite);
        await using var host = await TestModuleHost.StartAsync(database);
        var backups = host.Services.GetRequiredService<DatabaseBackups>();
        await SetAsync(host, "kept");

        var backup = await backups.CreateBackupAsync("nightly", [], Ct);

        backup.ShouldNotBeNull();
        Path.GetFileName(backup.Path).ShouldBe(backup.Id);
        backup.Id.ShouldMatch(@"^vyxum-\d{8}-\d{6}-nightly\.db$");
        Directory.GetFiles(backups.Directory).ShouldNotContain(f => f.EndsWith(".tmp", StringComparison.Ordinal));
        var connection = new SqliteConnectionStringBuilder { DataSource = backup.Path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        await using var copy = new SqliteConnection(connection);
        await copy.OpenAsync(Ct);
        await using var command = copy.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM plt_Settings WHERE \"Key\" = 'test.backup.value' AND Value = 'kept'";
        Convert.ToInt32(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture).ShouldBe(1);
    }

    [Fact]
    public async Task An_older_backup_is_brought_up_to_the_current_schema_after_the_restore()
    {
        await using var database = CreateOrSkip(DatabaseProvider.Sqlite);
        await using var host = await TestModuleHost.StartAsync(database);
        var backups = host.Services.GetRequiredService<DatabaseBackups>();
        await SetAsync(host, "old");
        var backup = (await backups.CreateBackupAsync("manual", [], Ct))!;

        // Turn the backup into one made by an older version: the last platform migration was not applied yet.
        await using (var scope = host.CreateScope())
        {
            var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var last = platform.Database.GetMigrations().Last();
            var older = new SqliteConnectionStringBuilder { DataSource = backup.Path, Pooling = false }.ToString();
            await using var connection = new SqliteConnection(older);
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE plt_Devices; DELETE FROM __plt_migrations WHERE MigrationId = @id;";
            command.Parameters.AddWithValue("@id", last);
            await command.ExecuteNonQueryAsync(Ct);
            last.ShouldEndWith("AddDevices");
        }

        await SetAsync(host, "new");
        await backups.RestoreAsync(backup.Id, Ct);

        (await GetAsync(host)).ShouldBe("old");
        await using var check = host.CreateScope();
        var context = check.ServiceProvider.GetRequiredService<PlatformDbContext>();
        (await context.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        (await context.Set<DeviceConfig>().CountAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task A_damaged_file_and_a_foreign_database_are_refused_and_nothing_changes()
    {
        await using var database = CreateOrSkip(DatabaseProvider.Sqlite);
        await using var host = await TestModuleHost.StartAsync(database);
        var backups = host.Services.GetRequiredService<DatabaseBackups>();
        await SetAsync(host, "keep me");

        Directory.CreateDirectory(backups.Directory);
        var damaged = Path.Combine(backups.Directory, "vyxum-20200101-100000-manual.db");
        await File.WriteAllTextAsync(damaged, "this is not a database", Ct);
        var foreign = Path.Combine(backups.Directory, "vyxum-20200102-100000-manual.db");
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = foreign, Pooling = false }.ToString()))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE somebody_elses_data (id INTEGER); INSERT INTO somebody_elses_data VALUES (1);";
            await command.ExecuteNonQueryAsync(Ct);
        }

        foreach (var name in new[] { "vyxum-20200101-100000-manual.db", "vyxum-20200102-100000-manual.db" })
        {
            var failure = await Should.ThrowAsync<BackupException>(() => backups.RestoreAsync(name, Ct));
            failure.Code.ShouldBe("backup.Invalid");
        }

        (await GetAsync(host)).ShouldBe("keep me");
        backups.List().ShouldNotContain(b => b.Reason == "beforerestore");
    }

    [Fact]
    public async Task A_backup_of_an_empty_directory_has_nothing_to_back_up()
    {
        await using var database = CreateOrSkip(DatabaseProvider.Sqlite);
        var settings = DatabaseSettings.DefaultSqlite(Path.Combine(database.DataDirectory, "elsewhere"));
        var engine = new SqliteBackupEngine(settings, Path.Combine(database.DataDirectory, "backups"),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SqliteBackupEngine>.Instance);

        (await engine.CreateAsync("manual", DateTimeOffset.Now, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task A_missing_sql_server_backup_file_is_refused_with_a_message_not_a_crash()
    {
        await using var database = CreateOrSkip(DatabaseProvider.SqlServer);
        await using var host = await TestModuleHost.StartAsync(database);
        var backups = host.Services.GetRequiredService<DatabaseBackups>();
        host.Services.GetRequiredService<BackupIndex>().Add(
            new BackupInfo("vyxum-20200101-100000-manual.bak", DateTime.UtcNow, "manual", 1, "/definitely/not/there/vyxum-20200101-100000-manual.bak"));

        var failure = await Should.ThrowAsync<BackupException>(() => backups.RestoreAsync("vyxum-20200101-100000-manual.bak", Ct));

        failure.Code.ShouldBeOneOf("backup.SqlServerPathNotWritable", "backup.Invalid", "backup.SqlServerNoPermission");
    }
}

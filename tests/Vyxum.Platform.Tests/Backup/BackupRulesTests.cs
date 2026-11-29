using Microsoft.Extensions.Configuration;
using Shouldly;
using Xunit;

namespace Vyxum.Platform.Tests.Backup;

public class BackupRulesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Options_have_the_documented_defaults_and_bind_from_configuration()
    {
        var defaults = new BackupOptions();
        defaults.NightlyEnabled.ShouldBeTrue();
        defaults.GetNightlyTime().ShouldBe(new TimeOnly(2, 0));
        defaults.GetKeepCount().ShouldBe(14);
        defaults.SqlServerDirectory.ShouldBeNull();

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Vyxum:Backup:NightlyEnabled"] = "false",
            ["Vyxum:Backup:NightlyTime"] = "23:30",
            ["Vyxum:Backup:KeepCount"] = "3",
            ["Vyxum:Backup:SqlServerDirectory"] = @"D:\Backups",
        }).Build();
        var bound = configuration.GetSection(BackupOptions.SectionName).Get<BackupOptions>()!;
        bound.NightlyEnabled.ShouldBeFalse();
        bound.GetNightlyTime().ShouldBe(new TimeOnly(23, 30));
        bound.GetKeepCount().ShouldBe(3);
        bound.SqlServerDirectory.ShouldBe(@"D:\Backups");
    }

    [Theory]
    [InlineData("25:99")]
    [InlineData("")]
    [InlineData("night")]
    public void An_unreadable_time_falls_back_to_two_in_the_morning(string text)
    {
        new BackupOptions { NightlyTime = text }.GetNightlyTime().ShouldBe(new TimeOnly(2, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void At_least_one_backup_is_always_kept(int keep)
    {
        new BackupOptions { KeepCount = keep }.GetKeepCount().ShouldBe(1);
    }

    [Fact]
    public async Task Only_the_newest_keep_count_backups_remain()
    {
        using var harness = new BackupHarness(new BackupOptions { KeepCount = 3 });
        for (var i = 0; i < 5; i++)
        {
            harness.Time.Advance(TimeSpan.FromMinutes(1));
            await harness.Backups.CreateBackupAsync("manual", [], Ct);
        }

        var left = harness.Backups.List();
        left.Count.ShouldBe(3);
        harness.Engine.Deleted.Count.ShouldBe(2);
        left.Select(b => b.Id).ShouldBe(["vyxum-0005-manual.db", "vyxum-0004-manual.db", "vyxum-0003-manual.db"]);
    }

    [Fact]
    public async Task A_protected_backup_survives_the_rotation_even_when_it_is_old()
    {
        using var harness = new BackupHarness(new BackupOptions { KeepCount = 2 });
        harness.Engine.Seed("manual", harness.Time.GetUtcNow().UtcDateTime.AddDays(-9));
        harness.Engine.Seed("manual", harness.Time.GetUtcNow().UtcDateTime.AddDays(-2));
        harness.Engine.Seed("manual", harness.Time.GetUtcNow().UtcDateTime.AddDays(-1));

        await harness.Backups.CreateBackupAsync("manual", ["vyxum-0001-manual.db"], Ct);

        harness.Backups.List().Select(b => b.Id).ShouldContain("vyxum-0001-manual.db");
        harness.Engine.Deleted.ShouldBe(["vyxum-0002-manual.db"]);
    }

    [Fact]
    public async Task Restoring_the_oldest_backup_does_not_rotate_it_away_and_keeps_the_safety_backup()
    {
        using var harness = new BackupHarness(new BackupOptions { KeepCount = 3 });
        var now = harness.Time.GetUtcNow().UtcDateTime;
        harness.Engine.Seed("nightly", now.AddDays(-3));
        harness.Engine.Seed("nightly", now.AddDays(-2));
        harness.Engine.Seed("nightly", now.AddDays(-1));

        await harness.Backups.RestoreAsync("vyxum-0001-nightly.db", Ct);

        harness.Engine.Restored.ShouldBe(["vyxum-0001-nightly.db"]);
        var ids = harness.Backups.List().Select(b => b.Id).ToList();
        ids.ShouldContain("vyxum-0001-nightly.db");
        harness.Backups.List().ShouldContain(b => b.Reason == "beforerestore");
        // One more than KeepCount remains until the next backup; the protected one is what rotation would have deleted.
        harness.Engine.Deleted.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_restore_verifies_then_backs_up_the_current_data_then_restores_then_updates_the_schema()
    {
        using var harness = new BackupHarness();
        harness.Engine.Seed("manual", harness.Time.GetUtcNow().UtcDateTime.AddHours(-1));

        var restored = await harness.Backups.RestoreAsync("vyxum-0001-manual.db", Ct);

        restored.Id.ShouldBe("vyxum-0001-manual.db");
        harness.Engine.Log.ShouldBe(["verify vyxum-0001-manual.db", "create beforerestore", "restore vyxum-0001-manual.db"]);
        harness.Initializer.Runs.ShouldBe(1);
    }

    [Fact]
    public async Task A_broken_or_foreign_backup_is_refused_before_anything_changes()
    {
        using var harness = new BackupHarness();
        harness.Engine.Seed("manual", harness.Time.GetUtcNow().UtcDateTime.AddHours(-1));
        harness.Engine.VerifyFails = new BackupException("Invalid", "broken");

        var failure = await Should.ThrowAsync<BackupException>(() => harness.Backups.RestoreAsync("vyxum-0001-manual.db", Ct));

        failure.Code.ShouldBe("backup.Invalid");
        harness.Engine.Log.ShouldBe(["verify vyxum-0001-manual.db"]);
        harness.Engine.Restored.ShouldBeEmpty();
        harness.Initializer.Runs.ShouldBe(0);
    }

    [Fact]
    public async Task Nothing_is_restored_when_the_backup_of_the_current_data_fails()
    {
        using var harness = new BackupHarness();
        harness.Engine.Seed("manual", harness.Time.GetUtcNow().UtcDateTime.AddHours(-1));
        harness.Engine.CreateFails = new BackupException("SqlServerNoPermission", "no rights");
        harness.Engine.CreateFailsForReason = "beforerestore";

        var failure = await Should.ThrowAsync<BackupException>(() => harness.Backups.RestoreAsync("vyxum-0001-manual.db", Ct));

        failure.Code.ShouldBe("backup.BeforeRestoreFailed");
        harness.Engine.Restored.ShouldBeEmpty();
        harness.Initializer.Runs.ShouldBe(0);
    }

    [Theory]
    [InlineData("does-not-exist.db")]
    [InlineData("../../etc/passwd")]
    [InlineData("/etc/passwd")]
    [InlineData(@"C:\Windows\system.ini")]
    [InlineData("")]
    public async Task A_restore_names_a_listed_backup_only_never_a_path(string id)
    {
        using var harness = new BackupHarness();
        harness.Engine.Seed("manual", harness.Time.GetUtcNow().UtcDateTime);

        var failure = await Should.ThrowAsync<BackupException>(() => harness.Backups.RestoreAsync(id, Ct));

        failure.Code.ShouldBe("backup.NotFound");
        harness.Engine.Log.ShouldBeEmpty();
    }

    [Fact]
    public void The_index_keeps_backups_and_the_nightly_result_and_survives_a_damaged_file()
    {
        using var harness = new BackupHarness();
        harness.Index.LastNightly().ShouldBeNull();
        var at = new DateTime(2026, 11, 29, 2, 0, 0, DateTimeKind.Utc);
        harness.Index.Add(new BackupInfo("a.bak", at, "nightly", 5, @"D:\b\a.bak"));
        harness.Index.Add(new BackupInfo("b.bak", at.AddDays(1), "manual", 6, @"D:\b\b.bak"));
        harness.Index.SetLastNightly(new NightlyBackupStatus(at, false, "backup.Failed"));

        harness.Index.Backups().Select(b => b.Id).ShouldBe(["b.bak", "a.bak"]);
        harness.Index.Backups()[1].ShouldBe(new BackupInfo("a.bak", at, "nightly", 5, @"D:\b\a.bak"));
        harness.Index.LastNightly().ShouldBe(new NightlyBackupStatus(at, false, "backup.Failed"));
        harness.Index.Remove("a.bak");
        harness.Index.Backups().Count.ShouldBe(1);

        File.WriteAllText(harness.Index.Path, "{ not json");
        harness.Index.Backups().ShouldBeEmpty();
        harness.Index.LastNightly().ShouldBeNull();
    }

    [Theory]
    [InlineData("vyxum-20261121-100000-nightly.db", "nightly")]
    [InlineData("vyxum-20261121-100000-nightly-2.db", "nightly")]
    [InlineData("vyxum-20261121-100000-beforerestore.db", "beforerestore")]
    [InlineData("vyxum-20261121-100000-before-setup-0.1.0.db", "beforesetup")]
    [InlineData("vyxum.db", "")]
    public void The_reason_is_read_from_the_file_name(string name, string reason)
    {
        SqliteBackupEngine.ReasonOf(name).ShouldBe(reason);
    }

    [Theory]
    [InlineData("Vyxum", "[Vyxum]")]
    [InlineData("My]DB", "[My]]DB]")]
    [InlineData("a]];DROP DATABASE x;--", "[a]]]];DROP DATABASE x;--]")]
    public void A_database_name_is_quoted_safely(string name, string expected)
    {
        SqlServerBackupEngine.Quote(name).ShouldBe(expected);
    }

    [Theory]
    [InlineData(@"D:\Backups", "a.bak", @"D:\Backups\a.bak")]
    [InlineData(@"D:\Backups\", "a.bak", @"D:\Backups\a.bak")]
    [InlineData("/var/opt/mssql/backup", "a.bak", "/var/opt/mssql/backup/a.bak")]
    public void A_backup_path_uses_the_separator_of_the_sql_server_folder(string folder, string name, string expected)
    {
        SqlServerBackupEngine.Combine(folder, name).ShouldBe(expected);
    }
}

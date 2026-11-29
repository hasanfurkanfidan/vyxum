using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using static Vyxum.Platform.SqlServerBackupEngine;

namespace Vyxum.Platform.Tests.Backup;

/// <summary>The search for a folder SQL Server can write backups to, with the queries replaced by a fake.</summary>
public class SqlServerFolderResolutionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<string> Resolve(string? configured, Dictionary<FolderProbe, string?> answers, List<FolderProbe>? asked = null) =>
        ResolveDirectoryAsync(
            configured,
            (probe, _) =>
            {
                asked?.Add(probe);
                return Task.FromResult(answers.GetValueOrDefault(probe));
            },
            NullLogger.Instance,
            Ct);

    [Fact]
    public async Task A_configured_folder_wins_and_nothing_is_asked()
    {
        var asked = new List<FolderProbe>();
        (await Resolve(@" D:\Backups ", new() { [FolderProbe.DefaultBackupPath] = @"C:\x" }, asked)).ShouldBe(@"D:\Backups");
        asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_default_backup_folder_is_used_when_reported()
    {
        (await Resolve(null, new() { [FolderProbe.DefaultBackupPath] = @"C:\SQL\Backup", [FolderProbe.DefaultDataPath] = @"C:\SQL\Data" })).ShouldBe(@"C:\SQL\Backup");
    }

    [Fact]
    public async Task A_null_backup_folder_falls_back_to_the_default_data_folder()
    {
        (await Resolve(null, new() { [FolderProbe.DefaultDataPath] = @"C:\SQL\Data\" })).ShouldBe(@"C:\SQL\Data\");
    }

    [Fact]
    public async Task With_no_defaults_the_folder_of_the_data_file_is_used_as_on_LocalDB()
    {
        (await Resolve(null, new() { [FolderProbe.DatabaseFile] = @"C:\Users\Ali\VyxumDb\vyxum.mdf" })).ShouldBe(@"C:\Users\Ali\VyxumDb");
        (await Resolve(null, new() { [FolderProbe.MasterFile] = "/var/opt/mssql/data/vyxum.mdf" })).ShouldBe("/var/opt/mssql/data");
    }

    [Fact]
    public async Task A_probe_that_throws_is_skipped()
    {
        var asked = new List<FolderProbe>();
        var folder = await ResolveDirectoryAsync(
            null,
            (probe, _) =>
            {
                asked.Add(probe);
                return probe == FolderProbe.DatabaseFile ? throw SqlExceptionFactory.Create() : Task.FromResult<string?>(probe == FolderProbe.MasterFile ? @"E:\Data\v.mdf" : null);
            },
            NullLogger.Instance,
            Ct);
        folder.ShouldBe(@"E:\Data");
        asked.ShouldBe([FolderProbe.DefaultBackupPath, FolderProbe.DefaultDataPath, FolderProbe.DatabaseFile, FolderProbe.MasterFile]);
    }

    [Fact]
    public async Task When_nothing_answers_the_error_names_the_setting()
    {
        var ex = await Should.ThrowAsync<BackupException>(() => Resolve(null, []));
        ex.Key.ShouldBe("SqlServerNoDirectory");
        ex.Message.ShouldContain("Vyxum:Backup:SqlServerDirectory");
    }

    [Theory]
    [InlineData(@"C:\a\b.mdf", @"C:\a")]
    [InlineData("/var/x/b.mdf", "/var/x")]
    [InlineData("b.mdf", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_directory_part_of_a_path(string? path, string? expected) => DirectoryOf(path).ShouldBe(expected);
}

internal static class SqlExceptionFactory
{
    /// <summary>A <see cref="SqlException"/> (its constructor is not public).</summary>
    public static SqlException Create() =>
        (SqlException)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SqlException));
}

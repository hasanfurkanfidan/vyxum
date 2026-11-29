using Shouldly;
using Xunit;

namespace Vyxum.ArchitectureTests;

/// <summary>
/// CLAUDE.md forbids provider-specific SQL, with one approved, narrow exception: SQL Server's own BACKUP and RESTORE
/// statements, kept in one platform class behind <c>IBackupEngine</c>.
/// </summary>
public class BackupSqlRuleTests
{
    private const string EngineFile = "SqlServerBackupEngine.cs";

    // Test infrastructure only (never shipped): drops throw-away SQL Server test databases, which needs SINGLE_USER.
    private const string TestServerFile = "SqlServerTestServer.cs";

    private static readonly string[] IgnoredDirectories = ["bin", "obj", "node_modules", ".git", "dist", "TestResults"];

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Packages.props")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static IEnumerable<string> SourceFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.cs"))
        {
            yield return file;
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (!IgnoredDirectories.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
            {
                foreach (var file in SourceFiles(child))
                {
                    yield return file;
                }
            }
        }
    }

    [Fact]
    public void Sql_server_backup_and_restore_statements_exist_only_in_the_sql_server_backup_engine()
    {
        string[] statements = ["BACKUP " + "DATABASE", "RESTORE " + "DATABASE", "RESTORE " + "VERIFYONLY", "RESTORE " + "HEADERONLY", "SINGLE" + "_USER"];
        var source = Path.Combine(RepositoryRoot(), "src");

        var engine = SourceFiles(source).Where(f => Path.GetFileName(f) == EngineFile).ToList();
        engine.Count.ShouldBe(1);
        engine[0].ShouldContain(Path.Combine("Vyxum.Platform", "Backup"));
        File.ReadAllText(engine[0]).ShouldContain(statements[0]);

        var elsewhere = SourceFiles(source)
            .Where(f => Path.GetFileName(f) != EngineFile && Path.GetFileName(f) != TestServerFile)
            .Where(f => statements.Any(s => File.ReadAllText(f).Contains(s, StringComparison.OrdinalIgnoreCase)))
            .Select(f => Path.GetRelativePath(source, f))
            .ToList();
        elsewhere.ShouldBeEmpty("Backup and restore SQL belongs only in " + EngineFile + ".");
    }
}

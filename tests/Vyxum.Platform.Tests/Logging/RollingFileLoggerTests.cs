using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Shouldly;
using Vyxum.Platform.Tests.Backup;
using Xunit;

namespace Vyxum.Platform.Tests.Logging;

public sealed class RollingFileLoggerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vyxum-log-" + Guid.NewGuid().ToString("N"), "logs");
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 3, 10, 8, 30, 0, TimeSpan.Zero));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path.GetDirectoryName(_directory)!, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private void Run(Action<ILogger> act, FileLogOptions? options = null, LogLevel minimum = LogLevel.Information)
    {
        using var provider = new RollingFileLoggerProvider(options ?? new FileLogOptions(_directory), _time);
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider).SetMinimumLevel(minimum));
        act(factory.CreateLogger("Sample.Category"));
        factory.Dispose();
        provider.Dispose();
    }

    [Fact]
    public void WritesOneLinePerEntryToTheDailyFile()
    {
        Run(logger =>
        {
            logger.LogInformation("Started {Name}", "scale");
            logger.LogDebug("hidden");
            logger.LogError(new InvalidOperationException("boom"), "Failed");
        });

        var lines = File.ReadAllLines(Path.Combine(_directory, "vyxum-20260310.log"));
        lines[0].ShouldBe("2026-03-10 08:30:00.000Z INFORMATION Sample.Category: Started scale");
        lines[1].ShouldStartWith("2026-03-10 08:30:00.000Z ERROR Sample.Category: Failed");
        lines.ShouldContain(l => l.Contains("InvalidOperationException: boom", StringComparison.Ordinal));
        lines.ShouldNotContain(l => l.Contains("hidden", StringComparison.Ordinal));
    }

    [Fact]
    public void LevelComesFromTheLoggingConfiguration()
    {
        Run(
            logger =>
            {
                logger.LogInformation("info");
                logger.LogWarning("warn");
            },
            minimum: LogLevel.Warning);

        var text = File.ReadAllText(Path.Combine(_directory, "vyxum-20260310.log"));
        text.ShouldContain("warn");
        text.ShouldNotContain("info");
    }

    [Fact]
    public void RollsToTheNextFileWhenOneIsFull()
    {
        Run(
            logger =>
            {
                for (var i = 0; i < 10; i++)
                {
                    logger.LogInformation("entry number {Number} with some padding text", i);
                }
            },
            new FileLogOptions(_directory, 14, MaxFileBytes: 200));

        var names = Directory.GetFiles(_directory).Select(Path.GetFileName).Order().ToList();
        names.ShouldContain("vyxum-20260310.log");
        names.ShouldContain("vyxum-20260310-2.log");
        Directory.GetFiles(_directory).Sum(f => File.ReadAllLines(f).Length).ShouldBe(10);
    }

    [Fact]
    public void AppendsToTheFileOfTheDayAfterARestart()
    {
        Run(logger => logger.LogInformation("one"));
        Run(logger => logger.LogInformation("two"));

        File.ReadAllLines(Path.Combine(_directory, "vyxum-20260310.log")).Length.ShouldBe(2);
    }

    [Fact]
    public void DeletesFilesOlderThanKeepDays()
    {
        Directory.CreateDirectory(_directory);
        var old = Path.Combine(_directory, "vyxum-20260220.log");
        var recent = Path.Combine(_directory, "vyxum-20260306.log");
        var other = Path.Combine(_directory, "notes.txt");
        File.WriteAllText(old, "x");
        File.WriteAllText(recent, "x");
        File.WriteAllText(other, "x");

        Run(logger => logger.LogInformation("now"), new FileLogOptions(_directory, KeepDays: 7));

        File.Exists(old).ShouldBeFalse();
        File.Exists(recent).ShouldBeTrue();
        File.Exists(other).ShouldBeTrue();
    }

    [Fact]
    public void NeverThrowsWhenTheFolderCannotBeUsed()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "vyxum-log-file-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "a file where a folder is needed");
        try
        {
            Should.NotThrow(() => Run(
                logger => logger.LogError(new InvalidOperationException("x"), "still fine"),
                new FileLogOptions(Path.Combine(blocker, "logs"))));
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [Fact]
    public void FileNamesMatchTheSupportBundlePattern()
    {
        RollingFileLoggerProvider.NameFor(new DateTime(2026, 3, 10), 1).ShouldMatch(@"^vyxum-\d{8}\.log$");
        RollingFileLoggerProvider.NameFor(new DateTime(2026, 3, 10), 2).ShouldBe("vyxum-20260310-2.log");
        System.IO.Enumeration.FileSystemName.MatchesSimpleExpression("*.log*", "vyxum-20260310-2.log").ShouldBeTrue();
    }

    [Fact]
    public void KeepDaysComesFromConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [FileLogOptions.KeepDaysKey] = "30" }).Build();
        FileLogOptions.FromConfiguration(configuration, "/d").KeepDays.ShouldBe(30);
        FileLogOptions.FromConfiguration(new ConfigurationBuilder().Build(), "/d").KeepDays.ShouldBe(14);
        FileLogOptions.FromConfiguration(new ConfigurationBuilder().Build(), "/d").Directory.ShouldEndWith("logs");
    }
}

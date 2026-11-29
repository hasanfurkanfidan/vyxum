using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Shouldly;
using Vyxum.Agent.Logging;
using Xunit;

namespace Vyxum.IntegrationTests;

public sealed class AgentFileLogTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "vyxum-agentlog-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void LogsGoToAgentFilesInTheDataDirectory()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Vyxum:DataDirectory"] = _dataDirectory, [FileLogOptions.KeepDaysKey] = "3" })
            .Build();
        var options = FileLogOptions.FromConfiguration(configuration);
        options.Directory.ShouldBe(Path.Combine(_dataDirectory, "logs"));
        options.KeepDays.ShouldBe(3);

        var time = new FixedTime(new DateTimeOffset(2026, 5, 4, 1, 2, 3, TimeSpan.Zero));
        using (var provider = new RollingFileLoggerProvider(options, time))
        using (var factory = LoggerFactory.Create(builder => builder.AddProvider(provider)))
        {
            factory.CreateLogger("Vyxum.Agent").LogInformation("Connected to {Server}", "web");
            factory.Dispose();
            provider.Dispose();
        }

        var text = File.ReadAllText(Path.Combine(_dataDirectory, "logs", "agent-20260504.log"));
        text.ShouldContain("2026-05-04 01:02:03.000Z INFORMATION Vyxum.Agent: Connected to web");
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Vyxum.Platform.Abstractions;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.Platform.Tests.Support;

public class SupportBundleTests
{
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

    private static Dictionary<string, string> Unzip(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        });
    }

    private static async Task<byte[]> BuildAsync(TestModuleHost host)
    {
        using var output = new MemoryStream();
        await host.Services.GetRequiredService<SupportBundleBuilder>().WriteAsync(output, Ct);
        return output.ToArray();
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task The_bundle_has_the_facts_masked_settings_and_logs_but_no_database_or_business_data(DatabaseProvider provider)
    {
        await using var database = CreateOrSkip(provider);
        await File.WriteAllTextAsync(
            Path.Combine(database.DataDirectory, "vyxum.json"),
            """{ "Vyxum": { "Agents": { "Key": "topsecretkey" }, "Reports": { "Smtp": { "Password": "smtppw" } } } }""", Ct);
        Directory.CreateDirectory(Path.Combine(database.DataDirectory, "logs"));
        await File.WriteAllTextAsync(Path.Combine(database.DataDirectory, "logs", "vyxum.log"), "line one\nConnect Password=logpw;x\n", Ct);
        await using var host = await TestModuleHost.StartAsync(database, new ContributingModule());

        var files = Unzip(await BuildAsync(host));

        files.Keys.ShouldContain("info.txt");
        files.Keys.ShouldContain("info.json");
        files.Keys.ShouldContain("config/vyxum.json");
        files.Keys.ShouldContain("config/effective-configuration.json");
        files.Keys.ShouldContain("logs/recent-warnings-and-errors.log");
        files.Keys.ShouldContain("logs/vyxum.log");
        files.Keys.ShouldNotContain(k => k.EndsWith(".db", StringComparison.OrdinalIgnoreCase) || k.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));

        var info = JsonNode.Parse(files["info.json"])!;
        info["product"]!["version"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        info["system"]!["dotNetRuntime"]!.GetValue<string>().ShouldContain(".NET");
        info["database"]!["provider"]!.GetValue<string>().ShouldBe(provider.ToString());
        if (provider == DatabaseProvider.Sqlite)
        {
            info["database"]!["fileSizeBytes"]!.GetValue<long>().ShouldBeGreaterThan(0);
        }
        else
        {
            info["database"]!["database"].ShouldNotBeNull();
            info["database"]!["server"].ShouldNotBeNull();
        }

        info["license"]!["state"].ShouldNotBeNull();
        info["bundle"]!["madeAtUtc"].ShouldNotBeNull();
        info["bundle"]!["madeAtLocal"].ShouldNotBeNull();
        info["backups"]!["count"].ShouldNotBeNull();
        info["devices"]!.AsArray().ShouldNotBeNull();
        files["info.txt"].ShouldContain("dataDirectory: ");
        files["info.txt"].ShouldContain("provider: " + provider);

        var everything = string.Join('\n', files.Values);
        foreach (var secret in new[] { "topsecretkey", "smtppw", "logpw", "contributorpw" })
        {
            everything.ShouldNotContain(secret);
        }

        files["config/vyxum.json"].ShouldContain("\"Key\": \"***\"");
    }

    [Fact]
    public async Task A_module_can_add_its_own_entries_and_its_failure_does_not_stop_the_bundle()
    {
        await using var database = CreateOrSkip(DatabaseProvider.Sqlite);
        await using var host = await TestModuleHost.StartAsync(database, new ContributingModule(), new FailingModule());

        var files = Unzip(await BuildAsync(host));

        files["modules/labels/status.txt"].ShouldContain("printer ok");
        files["modules/labels/status.txt"].ShouldContain("Password=***");
        JsonNode.Parse(files["modules/labels/settings.json"])!["ApiKey"]!.GetValue<string>().ShouldBe("***");
        JsonNode.Parse(files["modules/labels/settings.json"])!["Copies"]!.GetValue<int>().ShouldBe(2);
        files["modules/broken/error.txt"].ShouldContain("InvalidOperationException");
        files["modules/broken/error.txt"].ShouldNotContain("secret reason");
        files.Keys.ShouldContain("info.json");

        // A contributor cannot escape its folder with the names it gives.
        files.Keys.ShouldContain("modules/labels/evil.txt");
        files.Keys.ShouldAllBe(k => !k.Contains("..", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Recent_warnings_and_errors_are_included_and_masked()
    {
        await using var database = CreateOrSkip(DatabaseProvider.Sqlite);
        await using var host = await TestModuleHost.StartAsync(database);
        var logger = host.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().CreateLogger("Test.Category");
        logger.LogWarning("Could not connect with Password=hunter2;");
        logger.LogInformation("an information line is not kept");

        var files = Unzip(await BuildAsync(host));

        var log = files["logs/recent-warnings-and-errors.log"];
        log.ShouldContain("WARNING Test.Category: Could not connect with Password=***;");
        log.ShouldNotContain("hunter2");
        log.ShouldNotContain("an information line");
    }

    [Fact]
    public void Log_files_are_recent_newest_first_and_within_the_cap()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vyxum-support-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
            Write("new.log", new string('n', 600), now.AddHours(-1));
            Write("middle.log.1", new string('m', 600), now.AddDays(-3));
            Write("old.log", new string('o', 600), now.AddDays(-8));
            Write("notes.txt", "not a log", now);

            var all = SupportLogFiles.Read(directory, now, TimeSpan.FromDays(7), 10_000);
            all.Select(f => f.Name).ShouldBe(["new.log", "middle.log.1"]);

            var capped = SupportLogFiles.Read(directory, now, TimeSpan.FromDays(7), 1000);
            capped.Select(f => f.Name).ShouldBe(["new.log", "middle.log.1"]);
            capped.Sum(f => Encoding.UTF8.GetByteCount(f.Text)).ShouldBeLessThan(1200);
            capped[1].Text.ShouldContain("older lines left out");

            SupportLogFiles.Read(directory, now, TimeSpan.FromDays(7), 600).Select(f => f.Name).ShouldBe(["new.log"]);
            SupportLogFiles.Read(Path.Combine(directory, "missing"), now, TimeSpan.FromDays(7), 1000).ShouldBeEmpty();
            SupportLogFiles.MaxTotalBytes.ShouldBe(20L * 1024 * 1024);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        void Write(string name, string text, DateTime at)
        {
            var path = Path.Combine(directory, name);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, at);
        }
    }

    [Theory]
    [InlineData("labels", "labels")]
    [InlineData("My Module/../x", "my-module-x")]
    [InlineData("..", "module")]
    [InlineData("", "module")]
    public void A_module_folder_name_is_made_safe(string name, string expected)
    {
        SupportBundleBuilder.FolderName(name).ShouldBe(expected);
        SupportBundleBuilder.SafeFileName("../../evil.txt").ShouldBe("evil.txt");
        SupportBundleBuilder.SafeFileName("..").ShouldBe("entry.txt");
    }

    private sealed class ContributingModule : IModule
    {
        public ModuleManifest Manifest { get; } = new() { Id = "test.labels", Version = new Version(1, 0, 0) };

        public void ConfigureServices(IServiceCollection services, ModuleContext context) =>
            services.AddSingleton<ISupportBundleContributor, LabelsContributor>();
    }

    private sealed class FailingModule : IModule
    {
        public ModuleManifest Manifest { get; } = new() { Id = "test.broken", Version = new Version(1, 0, 0) };

        public void ConfigureServices(IServiceCollection services, ModuleContext context) =>
            services.AddSingleton<ISupportBundleContributor, BrokenContributor>();
    }

    private sealed class LabelsContributor : ISupportBundleContributor
    {
        public string Name => "labels";

        public async Task WriteAsync(ISupportBundleWriter writer, CancellationToken cancellationToken)
        {
            await writer.AddTextAsync("status.txt", "printer ok; Password=contributorpw", cancellationToken);
            await writer.AddJsonAsync("settings.json", new { ApiKey = "contributorpw", Copies = 2 }, cancellationToken);
            await writer.AddTextAsync("../../evil.txt", "x", cancellationToken);
        }
    }

    private sealed class BrokenContributor : ISupportBundleContributor
    {
        public string Name => "broken";

        public Task WriteAsync(ISupportBundleWriter writer, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("secret reason");
    }
}

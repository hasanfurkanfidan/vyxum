using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Vyxum.Platform;
using Vyxum.Platform.Abstractions;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.IntegrationTests;

public sealed class SupportApiTests : IDisposable
{
    private static readonly IPAddress RemoteAddress = IPAddress.Parse("192.168.1.50");

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "vyxum-support-api-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // The temp folder is disposable anyway.
        }
    }

    private WebApplicationFactory<Program> CreateFactory(TestDatabase? database = null, IPAddress? remoteAddress = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting(DatabaseSettings.DataDirectoryKey, _dataDirectory);
            if (database is not null)
            {
                builder.UseSetting(DatabaseSettings.ProviderKey, database.Provider.ToString());
                builder.UseSetting(DatabaseSettings.ConnectionStringKey, database.ConnectionString);
            }

            builder.UseSetting("Vyxum:Agents:Key", "agent-secret-key-value");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ISupportBundleContributor, SampleContributor>();
                if (remoteAddress is not null)
                {
                    services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(remoteAddress));
                }
            });
        });

    private static HttpRequestMessage Post(bool withHeader = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, SupportEndpointExtensions.BundlePath);
        if (withHeader)
        {
            request.Headers.Add("X-Vyxum-Request", "1");
        }

        return request;
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task The_bundle_downloads_as_a_zip_with_the_facts_and_without_secrets_or_the_database(DatabaseProvider provider)
    {
        await using var database = provider == DatabaseProvider.SqlServer ? Databases.CreateOrSkip(provider) : null;
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Post(), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/zip");
        Regex.IsMatch(response.Content.Headers.ContentDisposition!.FileName!, @"^vyxum-support-\d{8}-\d{4}\.zip$").ShouldBeTrue();
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync(Ct), ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        names.ShouldContain("info.txt");
        names.ShouldContain("info.json");
        names.ShouldContain("config/effective-configuration.json");
        names.ShouldContain("logs/recent-warnings-and-errors.log");
        names.ShouldContain("modules/sample/hello.txt");
        names.ShouldNotContain(n => n.EndsWith(".db", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));

        var all = string.Join('\n', zip.Entries.Select(e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        }));
        all.ShouldNotContain("agent-secret-key-value");
        all.ShouldNotContain(database?.ConnectionString ?? "no-connection-string");

        using var info = JsonDocument.Parse(new StreamReader(zip.GetEntry("info.json")!.Open()).ReadToEnd());
        info.RootElement.GetProperty("database").GetProperty("provider").GetString().ShouldBe(provider.ToString());
        info.RootElement.GetProperty("modules").GetArrayLength().ShouldBeGreaterThan(0);
        info.RootElement.GetProperty("queues").GetArrayLength().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Another_computer_gets_403_with_a_translated_code_and_no_bundle()
    {
        await using var factory = CreateFactory(remoteAddress: RemoteAddress);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Post(), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("code").GetString().ShouldBe("support.LocalOnly");

        using var status = await client.GetAsync(SupportEndpointExtensions.SupportPath, Ct);
        using var statusJson = JsonDocument.Parse(await status.Content.ReadAsStringAsync(Ct));
        statusJson.RootElement.GetProperty("canCreate").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task This_computer_may_create_a_bundle()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var status = await client.GetAsync(SupportEndpointExtensions.SupportPath, Ct);

        using var json = JsonDocument.Parse(await status.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("canCreate").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Without_the_permission_the_bundle_is_refused()
    {
        await using var factory = CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddScoped<IAuthorization, DenyAll>()));
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(Post(), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("code").GetString().ShouldBe("support.NotAllowed");
    }

    [Fact]
    public async Task A_request_without_the_same_origin_header_or_from_a_foreign_page_is_refused()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var noHeader = await client.SendAsync(Post(withHeader: false), Ct);
        noHeader.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using var foreign = Post();
        foreign.Headers.Add("Origin", "https://evil.example");
        using var foreignResponse = await client.SendAsync(foreign, Ct);
        foreignResponse.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private sealed class SampleContributor : ISupportBundleContributor
    {
        public string Name => "sample";

        public Task WriteAsync(ISupportBundleWriter writer, CancellationToken cancellationToken) =>
            writer.AddTextAsync("hello.txt", "hello from a module", cancellationToken);
    }

    private sealed class DenyAll : IAuthorization
    {
        public bool IsAllowed(Permission permission) => false;
    }

    private sealed class RemoteAddressStartupFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}

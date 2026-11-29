using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Vyxum.Platform;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.IntegrationTests;

public sealed class BackupApiTests : IDisposable
{
    private const string Key = "test.backup.value";

    private static readonly IPAddress RemoteAddress = IPAddress.Parse("192.168.1.50");

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "vyxum-backup-api-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly List<DatabaseBackups> _trackedBackups = [];

    /// <summary>Remembers the backups of this test so the .bak files SQL Server wrote are deleted afterwards when the folder is reachable.</summary>
    private void Track(WebApplicationFactory<Program> factory) => _trackedBackups.Add(factory.Services.GetRequiredService<DatabaseBackups>());

    private void DeleteBackupFiles()
    {
        foreach (var backups in _trackedBackups)
        {
            try
            {
                foreach (var backup in backups.List())
                {
                    File.Delete(backup.Path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // The SQL Server folder is on another computer or not ours to clean.
            }
        }
    }

    public void Dispose()
    {
        DeleteBackupFiles();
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

            if (remoteAddress is not null)
            {
                builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(remoteAddress)));
            }
        });

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Vyxum-Request", "1");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var json = JsonDocument.Parse(text.Length == 0 ? "null" : text);
        return (response.StatusCode, json.RootElement.Clone());
    }

    private static async Task SetAsync(WebApplicationFactory<Program> factory, string value)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPlatformSettings>().SetAsync(Key, value, Ct);
    }

    private static async Task<string?> GetAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPlatformSettings>().GetAsync(Key, Ct);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task A_backup_can_be_taken_listed_and_restored_from_this_computer(DatabaseProvider provider)
    {
        await using var database = provider == DatabaseProvider.SqlServer ? Databases.CreateOrSkip(provider) : null;
        await using var factory = CreateFactory(database);
        Track(factory);
        using var client = factory.CreateClient();
        await SetAsync(factory, "before");

        var (listStatus, list) = await SendAsync(client, HttpMethod.Get, BackupEndpointExtensions.BackupsPath);
        listStatus.ShouldBe(HttpStatusCode.OK);
        list.GetProperty("canManage").GetBoolean().ShouldBeTrue();
        list.GetProperty("provider").GetString().ShouldBe(provider.ToString());
        list.GetProperty("directory").GetString().ShouldBe(Path.Combine(Path.GetFullPath(_dataDirectory), "backups"));
        list.GetProperty("nightly").GetProperty("enabled").GetBoolean().ShouldBeTrue();
        list.GetProperty("nightly").GetProperty("time").GetString().ShouldBe("02:00");
        list.GetProperty("nightly").GetProperty("keepCount").GetInt32().ShouldBe(14);
        list.GetProperty("lastNightly").ValueKind.ShouldBe(JsonValueKind.Null);
        list.GetProperty("backups").GetArrayLength().ShouldBe(0);

        var (createStatus, created) = await SendAsync(client, HttpMethod.Post, BackupEndpointExtensions.BackupsPath);
        createStatus.ShouldBe(HttpStatusCode.OK);
        created.GetProperty("reason").GetString().ShouldBe("manual");
        created.GetProperty("sizeBytes").GetInt64().ShouldBeGreaterThan(0);
        var id = created.GetProperty("id").GetString()!;

        (_, list) = await SendAsync(client, HttpMethod.Get, BackupEndpointExtensions.BackupsPath);
        list.GetProperty("backups").EnumerateArray().Select(b => b.GetProperty("id").GetString()).ShouldBe([id]);

        await SetAsync(factory, "after");
        var (restoreStatus, restored) = await SendAsync(client, HttpMethod.Post, $"{BackupEndpointExtensions.BackupsPath}/{id}/restore", new { confirm = true });

        restoreStatus.ShouldBe(HttpStatusCode.OK);
        restored.GetProperty("id").GetString().ShouldBe(id);
        (await GetAsync(factory)).ShouldBe("before");
        (_, list) = await SendAsync(client, HttpMethod.Get, BackupEndpointExtensions.BackupsPath);
        list.GetProperty("backups").EnumerateArray().Select(b => b.GetProperty("reason").GetString())
            .ShouldBe(["beforerestore", "manual"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("""{ }""")]
    [InlineData("""{ "confirm": false }""")]
    [InlineData("""{ "confirm": "yes" }""")]
    [InlineData("""not json""")]
    public async Task A_restore_without_an_explicit_confirmation_is_refused_and_changes_nothing(string body)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        await SetAsync(factory, "before");
        var (_, created) = await SendAsync(client, HttpMethod.Post, BackupEndpointExtensions.BackupsPath);
        var id = created.GetProperty("id").GetString()!;
        await SetAsync(factory, "after");

        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"{BackupEndpointExtensions.BackupsPath}/{id}/restore", content, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("code").GetString().ShouldBe("backup.ConfirmationRequired");
        (await GetAsync(factory)).ShouldBe("after");
    }

    [Fact]
    public async Task A_restore_without_a_body_is_refused_too()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var (_, created) = await SendAsync(client, HttpMethod.Post, BackupEndpointExtensions.BackupsPath);

        var (status, body) = await SendAsync(client, HttpMethod.Post, $"{BackupEndpointExtensions.BackupsPath}/{created.GetProperty("id").GetString()}/restore");

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.GetProperty("code").GetString().ShouldBe("backup.ConfirmationRequired");
    }

    [Theory]
    [InlineData("vyxum-20200101-100000-manual.db")]
    [InlineData("..%2F..%2Fetc%2Fpasswd")]
    public async Task An_unknown_backup_is_not_found_and_an_id_is_never_a_path(string id)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        await SetAsync(factory, "before");

        var (status, body) = await SendAsync(client, HttpMethod.Post, $"{BackupEndpointExtensions.BackupsPath}/{id}/restore", new { confirm = true });

        status.ShouldBe(HttpStatusCode.NotFound);
        body.GetProperty("code").GetString().ShouldBe("backup.NotFound");
    }

    [Fact]
    public async Task A_broken_backup_is_refused_with_a_translated_code()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        await SetAsync(factory, "before");
        var backups = Path.Combine(_dataDirectory, "backups");
        Directory.CreateDirectory(backups);
        await File.WriteAllTextAsync(Path.Combine(backups, "vyxum-20200101-100000-manual.db"), "garbage", Ct);

        var (status, body) = await SendAsync(client, HttpMethod.Post,
            $"{BackupEndpointExtensions.BackupsPath}/vyxum-20200101-100000-manual.db/restore", new { confirm = true });

        status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        body.GetProperty("code").GetString().ShouldBe("backup.Invalid");
        (await GetAsync(factory)).ShouldBe("before");
    }

    [Fact]
    public async Task Other_computers_may_see_the_list_but_not_take_or_restore_backups()
    {
        await using (var local = CreateFactory())
        {
            using var localClient = local.CreateClient();
            await SetAsync(local, "before");
            await SendAsync(localClient, HttpMethod.Post, BackupEndpointExtensions.BackupsPath);
        }

        await using var remote = CreateFactory(remoteAddress: RemoteAddress);
        using var client = remote.CreateClient();
        var (listStatus, list) = await SendAsync(client, HttpMethod.Get, BackupEndpointExtensions.BackupsPath);
        listStatus.ShouldBe(HttpStatusCode.OK);
        list.GetProperty("canManage").GetBoolean().ShouldBeFalse();
        list.GetProperty("directory").ValueKind.ShouldBe(JsonValueKind.Null);
        var id = list.GetProperty("backups")[0].GetProperty("id").GetString()!;
        list.GetProperty("backups")[0].TryGetProperty("path", out _).ShouldBeFalse();

        var (createStatus, create) = await SendAsync(client, HttpMethod.Post, BackupEndpointExtensions.BackupsPath);
        createStatus.ShouldBe(HttpStatusCode.Forbidden);
        create.GetProperty("code").GetString().ShouldBe("backup.LocalOnly");

        await SetAsync(remote, "after");
        var (restoreStatus, restore) = await SendAsync(client, HttpMethod.Post, $"{BackupEndpointExtensions.BackupsPath}/{id}/restore", new { confirm = true });
        restoreStatus.ShouldBe(HttpStatusCode.Forbidden);
        restore.GetProperty("code").GetString().ShouldBe("backup.LocalOnly");
        (await GetAsync(remote)).ShouldBe("after");
    }

    [Fact]
    public async Task A_post_from_a_foreign_page_is_refused()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, BackupEndpointExtensions.BackupsPath);
        request.Headers.Add("Origin", "https://evil.example");

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        Directory.Exists(Path.Combine(_dataDirectory, "backups")).ShouldBeFalse();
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

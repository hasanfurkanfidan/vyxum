using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Vyxum.Licensing;
using Vyxum.Platform;
using Vyxum.Platform.Abstractions;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.IntegrationTests;

public sealed class UpdateApiTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "vyxum-update-api-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly RecordingLauncher _launcher = new();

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
        _key.Dispose();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private WebApplicationFactory<Program> CreateFactory(TestDatabase? database = null, IPAddress? remote = null, bool allowed = true, long? max = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting(DatabaseSettings.DataDirectoryKey, _dataDirectory);
            builder.UseSetting("Vyxum:Logs:Enabled", "false");
            if (max is not null)
            {
                builder.UseSetting("Vyxum:Update:MaxPackageBytes", max.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (database is not null)
            {
                builder.UseSetting(DatabaseSettings.ProviderKey, database.Provider.ToString());
                builder.UseSetting(DatabaseSettings.ConnectionStringKey, database.ConnectionString);
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IUpdateKeyRing>(new UpdateKeyRing([KeyValuePair.Create("vxu-test", _key.ExportSubjectPublicKeyInfo())]));
                services.AddSingleton<IUpdateLauncher>(_launcher);
                if (!allowed)
                {
                    services.AddSingleton<IAuthorization>(new DenyAll());
                }

                if (remote is not null)
                {
                    services.AddSingleton<IStartupFilter>(new RemoteAddressFilter(remote));
                }
            });
        });

    private byte[] Package(string version = "99.0.0", string keyId = "vxu-test")
    {
        var setup = Path.Combine(Path.GetTempPath(), "vyxum-update-api-setup-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllBytes(setup, RandomNumberGenerator.GetBytes(4000));
        try
        {
            using var output = new MemoryStream();
            UpdatePackage.Create(setup, version, null, keyId, _key, DateTimeOffset.UtcNow, output);
            return output.ToArray();
        }
        finally
        {
            File.Delete(setup);
        }
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpClient client, HttpMethod method, string path, byte[]? raw = null, object? json = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Vyxum-Request", "1");
        if (raw is not null)
        {
            request.Content = new ByteArrayContent(raw);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }
        else if (json is not null)
        {
            request.Content = System.Net.Http.Json.JsonContent.Create(json);
        }

        using var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(text.Length == 0 ? "null" : text);
        return (response.StatusCode, doc.RootElement.Clone());
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task A_signed_package_is_verified_and_installed_after_a_backup(DatabaseProvider provider)
    {
        await using var database = provider == DatabaseProvider.SqlServer ? Databases.CreateOrSkip(provider) : null;
        await using var factory = CreateFactory(database);
        Track(factory);
        using var client = factory.CreateClient();

        var (_, status) = await SendAsync(client, HttpMethod.Get, "/api/update");
        status.GetProperty("staged").ValueKind.ShouldBe(JsonValueKind.Null);
        status.GetProperty("canInstall").GetBoolean().ShouldBeTrue();
        status.GetProperty("maxPackageBytes").GetInt64().ShouldBe(300L * 1024 * 1024);

        var (uploadStatus, staged) = await SendAsync(client, HttpMethod.Post, "/api/update/package", Package());
        uploadStatus.ShouldBe(HttpStatusCode.OK);
        staged.GetProperty("version").GetString().ShouldBe("99.0.0");
        staged.GetProperty("sizeBytes").GetInt64().ShouldBe(4000);

        var (noConfirm, noConfirmBody) = await SendAsync(client, HttpMethod.Post, "/api/update/install", json: new { });
        noConfirm.ShouldBe(HttpStatusCode.BadRequest);
        noConfirmBody.GetProperty("code").GetString().ShouldBe("update.ConfirmationRequired");
        _launcher.Requests.ShouldBeEmpty();

        var (installStatus, last) = await SendAsync(client, HttpMethod.Post, "/api/update/install", json: new { confirm = true });
        installStatus.ShouldBe(HttpStatusCode.Accepted);
        last.GetProperty("toVersion").GetString().ShouldBe("99.0.0");
        _launcher.Requests.ShouldHaveSingleItem().ToVersion.ShouldBe("99.0.0");

        var (_, backups) = await SendAsync(client, HttpMethod.Get, "/api/backups");
        backups.GetProperty("backups").EnumerateArray().Select(b => b.GetProperty("reason").GetString()).ShouldContain("beforeupdate");
    }

    [Fact]
    public async Task Tampered_unknown_and_older_packages_are_refused()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var tampered = Package();
        tampered[tampered.Length / 2] ^= 0xFF;
        var (s1, b1) = await SendAsync(client, HttpMethod.Post, "/api/update/package", tampered);
        s1.ShouldBe(HttpStatusCode.UnprocessableEntity);
        b1.GetProperty("code").GetString().ShouldBeOneOf("update.Damaged", "update.NotAPackage", "update.NotTrusted");

        var (s2, b2) = await SendAsync(client, HttpMethod.Post, "/api/update/package", Package(keyId: "unknown"));
        s2.ShouldBe(HttpStatusCode.UnprocessableEntity);
        b2.GetProperty("code").GetString().ShouldBe("update.NotTrusted");

        var (s3, b3) = await SendAsync(client, HttpMethod.Post, "/api/update/package", Package("0.0.1"));
        s3.ShouldBe(HttpStatusCode.UnprocessableEntity);
        b3.GetProperty("code").GetString().ShouldBe("update.Older");

        var (_, status) = await SendAsync(client, HttpMethod.Get, "/api/update");
        status.GetProperty("staged").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_package_over_the_limit_is_refused_with_413()
    {
        await using var factory = CreateFactory(max: 1000);
        using var client = factory.CreateClient();
        var (status, body) = await SendAsync(client, HttpMethod.Post, "/api/update/package", Package());
        status.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        body.GetProperty("code").GetString().ShouldBe("update.TooLarge");
    }

    [Fact]
    public async Task Other_computers_and_people_without_the_permission_are_refused()
    {
        await using var remote = CreateFactory(remote: IPAddress.Parse("192.168.1.50"));
        using var remoteClient = remote.CreateClient();
        var (s1, b1) = await SendAsync(remoteClient, HttpMethod.Post, "/api/update/package", Package());
        s1.ShouldBe(HttpStatusCode.Forbidden);
        b1.GetProperty("code").GetString().ShouldBe("update.LocalOnly");
        (await SendAsync(remoteClient, HttpMethod.Post, "/api/update/install", json: new { confirm = true })).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(remoteClient, HttpMethod.Get, "/api/update")).Status.ShouldBe(HttpStatusCode.OK);

        await using var denied = CreateFactory(allowed: false);
        using var deniedClient = denied.CreateClient();
        var (s2, b2) = await SendAsync(deniedClient, HttpMethod.Post, "/api/update/install", json: new { confirm = true });
        s2.ShouldBe(HttpStatusCode.Forbidden);
        b2.GetProperty("code").GetString().ShouldBe("update.NotAllowed");
        _launcher.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_post_from_a_foreign_page_is_refused()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/update/install");
        request.Headers.Add("Origin", "https://evil.example");
        using var response = await client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private sealed class DenyAll : IAuthorization
    {
        public bool IsAllowed(Permission permission) => false;
    }

    private sealed class RecordingLauncher : IUpdateLauncher
    {
        public List<UpdateLaunchRequest> Requests { get; } = [];

        public bool IsSupported => true;

        public Task LaunchAsync(UpdateLaunchRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.CompletedTask;
        }
    }

    private sealed class RemoteAddressFilter(IPAddress address) : IStartupFilter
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

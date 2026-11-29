using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Vyxum.Platform;
using Vyxum.Platform.Abstractions;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.IntegrationTests;

/// <summary>The operator sound API, <c>/api/sound</c>, on both providers.</summary>
public sealed class SoundApiTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "vyxum-sound-" + Guid.NewGuid().ToString("N"));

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
            // SQLite may still hold the file briefly; the temp folder is disposable anyway.
        }
    }

    private WebApplicationFactory<Program> CreateFactory(TestDatabase? database, bool allowAll = true) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting(DatabaseSettings.DataDirectoryKey, _dataDirectory);
            if (database is not null)
            {
                builder.UseSetting(DatabaseSettings.ProviderKey, database.Provider.ToString());
                builder.UseSetting(DatabaseSettings.ConnectionStringKey, database.ConnectionString);
            }

            if (!allowAll)
            {
                builder.ConfigureServices(services => services.AddScoped<IAuthorization, DenyAll>());
            }
        });

    private static TestDatabase? Database(DatabaseProvider provider) =>
        provider == DatabaseProvider.SqlServer ? Databases.CreateOrSkip(provider) : null;

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.Clone();
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task The_setting_defaults_is_saved_and_read_back_over_http(DatabaseProvider provider)
    {
        await using var database = Database(provider);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();

        var first = await ReadAsync(await client.GetAsync("/api/sound?station=scale-1", Ct));
        first.GetProperty("station").GetString().ShouldBe("scale-1");
        first.GetProperty("enabled").GetBoolean().ShouldBeTrue();
        first.GetProperty("level").GetString().ShouldBe("medium");

        using (var put = await client.PutAsync("/api/sound", Body("""{ "station": "scale-1", "enabled": false, "level": "high" }"""), Ct))
        {
            put.StatusCode.ShouldBe(HttpStatusCode.OK);
            var saved = await ReadAsync(put);
            saved.GetProperty("enabled").GetBoolean().ShouldBeFalse();
            saved.GetProperty("level").GetString().ShouldBe("high");
        }

        var read = await ReadAsync(await client.GetAsync("/api/sound?station=scale-1", Ct));
        read.GetProperty("enabled").GetBoolean().ShouldBeFalse();
        read.GetProperty("level").GetString().ShouldBe("high");

        // Another station is untouched.
        (await ReadAsync(await client.GetAsync("/api/sound?station=scale-2", Ct))).GetProperty("enabled").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task An_invalid_station_or_level_is_a_validation_problem()
    {
        await using var factory = CreateFactory(null);
        using var client = factory.CreateClient();

        using var noStation = await client.GetAsync("/api/sound", Ct);
        noStation.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(noStation)).GetProperty("errors").GetProperty("station")[0].GetString().ShouldBe("sound.StationInvalid");

        using var reserved = await client.PutAsync("/api/sound", Body("""{ "station": "config", "enabled": true, "level": "low" }"""), Ct);
        reserved.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var badLevel = await client.PutAsync("/api/sound", Body("""{ "station": "scale-1", "enabled": true, "level": "loud" }"""), Ct);
        badLevel.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(badLevel)).GetProperty("errors").GetProperty("level")[0].GetString().ShouldBe("sound.LevelInvalid");

        using var noBody = await client.PutAsync("/api/sound", Body("null"), Ct);
        noBody.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Changing_the_setting_needs_the_manage_permission_but_reading_does_not()
    {
        await using var factory = CreateFactory(null, allowAll: false);
        using var client = factory.CreateClient();

        using var put = await client.PutAsync("/api/sound", Body("""{ "station": "scale-1", "enabled": false, "level": "low" }"""), Ct);
        put.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadAsync(put)).GetProperty("code").GetString().ShouldBe("sound.NotAllowed");

        using var get = await client.GetAsync("/api/sound?station=scale-1", Ct);
        get.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_write_from_a_form_without_the_request_header_is_rejected()
    {
        await using var factory = CreateFactory(null);
        using var client = factory.CreateClient();

        using var content = new StringContent("station=scale-1", Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await client.PutAsync("/api/sound", content, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_ui_strings_are_served_in_both_languages()
    {
        await using var factory = CreateFactory(null);
        using var client = factory.CreateClient();

        foreach (var (language, title) in new[] { ("en", "Sound"), ("tr", "Ses") })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/ui/strings");
            request.Headers.AcceptLanguage.ParseAdd(language);
            using var response = await client.SendAsync(request, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync(Ct)).ShouldContain($"\"sound.Title\":\"{title}\"");
        }
    }

    private sealed class DenyAll : IAuthorization
    {
        public bool IsAllowed(Permission permission) => false;
    }
}

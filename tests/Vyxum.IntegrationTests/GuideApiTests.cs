using System.Net;
using System.Net.Http.Json;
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

/// <summary>The guide API, <c>/api/guide</c>, on both providers.</summary>
public sealed class GuideApiTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "vyxum-guide-" + Guid.NewGuid().ToString("N"));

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
    public async Task The_guide_fades_turns_off_and_is_reset_over_http(DatabaseProvider provider)
    {
        await using var database = Database(provider);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();

        var settings = await ReadAsync(await client.GetAsync("/api/guide/settings", Ct));
        settings.GetProperty("enabled").GetBoolean().ShouldBeTrue();
        settings.GetProperty("fadeAfter").GetInt32().ShouldBe(5);
        settings.GetProperty("stuckSeconds").GetInt32().ShouldBe(20);
        settings.GetProperty("practiceEnabled").GetBoolean().ShouldBeTrue();
        settings.GetProperty("practiceScaleEnabled").GetBoolean().ShouldBeTrue();

        var first = await ReadAsync(await client.GetAsync("/api/guide/weighing?station=scale-1", Ct));
        first.GetProperty("flow").GetString().ShouldBe("weighing");
        first.GetProperty("level").GetString().ShouldBe("full");
        first.GetProperty("completed").GetInt32().ShouldBe(0);
        first.GetProperty("stuckSeconds").GetInt32().ShouldBe(20);

        JsonElement last = default;
        for (var i = 0; i < 2; i++)
        {
            using var done = await client.PostAsync("/api/guide/weighing/completed", Body("""{ "station": "scale-1" }"""), Ct);
            done.StatusCode.ShouldBe(HttpStatusCode.OK);
            last = await ReadAsync(done);
        }

        last.GetProperty("level").GetString().ShouldBe("light");
        last.GetProperty("completed").GetInt32().ShouldBe(2);

        using (var off = await client.PostAsync("/api/guide/weighing/turn-off", Body("""{ "station": "scale-1" }"""), Ct))
        {
            (await ReadAsync(off)).GetProperty("level").GetString().ShouldBe("off");
        }

        // Another station is untouched.
        (await ReadAsync(await client.GetAsync("/api/guide/weighing?station=scale-2", Ct))).GetProperty("level").GetString().ShouldBe("full");

        using (var reset = await client.PostAsync("/api/guide/reset", Body("""{ "station": "scale-1" }"""), Ct))
        {
            reset.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var again = await ReadAsync(await client.GetAsync("/api/guide/weighing?station=scale-1", Ct));
        again.GetProperty("level").GetString().ShouldBe("full");
        again.GetProperty("completed").GetInt32().ShouldBe(0);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task Settings_are_saved_validated_and_drive_the_response(DatabaseProvider provider)
    {
        await using var database = Database(provider);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();

        using (var bad = await client.PutAsync("/api/guide/settings",
            Body("""{ "enabled": true, "fadeAfter": 4, "stuckSeconds": 15, "practiceEnabled": true, "practiceScaleEnabled": true }"""), Ct))
        {
            bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var problem = await ReadAsync(bad);
            problem.GetProperty("errors").GetProperty("fadeAfter")[0].GetString().ShouldBe("guide.FadeAfterInvalid");
            problem.GetProperty("errors").GetProperty("stuckSeconds")[0].GetString().ShouldBe("guide.StuckSecondsInvalid");
        }

        using (var ok = await client.PutAsync("/api/guide/settings",
            Body("""{ "enabled": true, "fadeAfter": 3, "stuckSeconds": 0, "practiceEnabled": false, "practiceScaleEnabled": false }"""), Ct))
        {
            ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var read = await ReadAsync(await client.GetAsync("/api/guide/weighing?station=scale-1", Ct));
        read.GetProperty("stuckSeconds").GetInt32().ShouldBe(0);
        read.GetProperty("practiceEnabled").GetBoolean().ShouldBeFalse();
        read.GetProperty("practiceScaleEnabled").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_flow_or_station_is_a_validation_problem()
    {
        await using var factory = CreateFactory(null);
        using var client = factory.CreateClient();

        using var noStation = await client.GetAsync("/api/guide/weighing", Ct);
        noStation.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(noStation)).GetProperty("errors").GetProperty("station")[0].GetString().ShouldBe("guide.StationInvalid");

        using var badFlow = await client.PostAsync("/api/guide/Weighing/completed", Body("""{ "station": "scale-1" }"""), Ct);
        badFlow.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(badFlow)).GetProperty("errors").GetProperty("flow")[0].GetString().ShouldBe("guide.FlowInvalid");

        using var reserved = await client.PostAsync("/api/guide/reset", Body("""{ "station": "config" }"""), Ct);
        reserved.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Changing_settings_and_reset_need_the_manage_permission()
    {
        await using var factory = CreateFactory(null, allowAll: false);
        using var client = factory.CreateClient();

        using var put = await client.PutAsync("/api/guide/settings",
            Body("""{ "enabled": true, "fadeAfter": 5, "stuckSeconds": 20, "practiceEnabled": true, "practiceScaleEnabled": true }"""), Ct);
        put.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadAsync(put)).GetProperty("code").GetString().ShouldBe("guide.NotAllowed");

        using var reset = await client.PostAsync("/api/guide/reset", Body("""{ "station": "scale-1" }"""), Ct);
        reset.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Reading and the operator's own turn-off stay open.
        using var get = await client.GetAsync("/api/guide/weighing?station=scale-1", Ct);
        get.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var off = await client.PostAsync("/api/guide/weighing/turn-off", Body("""{ "station": "scale-1" }"""), Ct);
        off.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Writes_from_a_form_without_the_request_header_are_rejected()
    {
        await using var factory = CreateFactory(null);
        using var client = factory.CreateClient();

        using var content = new StringContent("station=scale-1", Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await client.PostAsync("/api/guide/weighing/completed", content, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_ui_strings_are_served_in_both_languages()
    {
        await using var factory = CreateFactory(null);
        using var client = factory.CreateClient();

        foreach (var (language, showMe) in new[] { ("en", "Show me"), ("tr", "Göster") })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/ui/strings");
            request.Headers.AcceptLanguage.ParseAdd(language);
            using var response = await client.SendAsync(request, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync(Ct)).ShouldContain($"\"guide.ShowMe\":\"{showMe}\"".Replace("ö", "\\u00F6"), Case.Insensitive);
        }
    }

    private sealed class DenyAll : IAuthorization
    {
        public bool IsAllowed(Permission permission) => false;
    }
}

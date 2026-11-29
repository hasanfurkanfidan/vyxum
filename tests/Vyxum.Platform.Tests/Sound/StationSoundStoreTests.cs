using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Vyxum.Platform.Abstractions;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.Platform.Tests.Sound;

/// <summary>The per-station operator sound setting (both providers).</summary>
public class StationSoundStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("scale-1", true)]
    [InlineData("config", false)]
    [InlineData("discover", false)]
    [InlineData("Scale 1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Station_ids_follow_the_device_id_rules(string? station, bool valid) =>
        StationSoundStore.IsValidStation(station).ShouldBe(valid);

    [Theory]
    [InlineData("low", true)]
    [InlineData("medium", true)]
    [InlineData("high", true)]
    [InlineData("Medium", false)]
    [InlineData("loud", false)]
    [InlineData(null, false)]
    public void Only_the_three_levels_are_allowed(string? level, bool valid) =>
        StationSoundStore.IsValidLevel(level).ShouldBe(valid);

    [Fact]
    public void The_default_is_on_at_medium() =>
        StationSoundSettings.Default.ShouldBe(new StationSoundSettings(true, "medium"));

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task A_setting_defaults_saves_and_reads_back_per_station(DatabaseProvider provider)
    {
        var reason = TestDatabase.GetUnavailableReason(provider);
        if (reason is not null)
        {
            Assert.Skip(reason);
        }

        await using var database = TestDatabase.Create(provider);
        await using var host = await TestModuleHost.StartAsync(database);

        async Task<T> InScopeAsync<T>(Func<StationSoundStore, Task<T>> action)
        {
            await using var scope = host.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<StationSoundStore>());
        }

        (await InScopeAsync(s => s.GetAsync("scale-1", Ct))).ShouldBe(StationSoundSettings.Default);

        (await InScopeAsync(s => s.SetAsync("scale-1", new StationSoundSettings(false, "high"), Ct))).ShouldBeEmpty();
        (await InScopeAsync(s => s.GetAsync("scale-1", Ct))).ShouldBe(new StationSoundSettings(false, "high"));

        // Another station is untouched.
        (await InScopeAsync(s => s.GetAsync("scale-2", Ct))).ShouldBe(StationSoundSettings.Default);

        // The setting is a platform setting under the sound prefix, with no table of its own.
        await using var scope = host.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<IPlatformSettings>().GetAsync(PlatformSettingKeys.SoundStationPrefix + "scale-1", Ct))
            .ShouldNotBeNull();
    }

    [Fact]
    public async Task An_invalid_station_or_level_is_refused_and_nothing_is_saved()
    {
        await using var database = TestDatabase.Create(DatabaseProvider.Sqlite);
        await using var host = await TestModuleHost.StartAsync(database);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<StationSoundStore>();

        var badLevel = await store.SetAsync("scale-1", new StationSoundSettings(true, "loud"), Ct);
        badLevel.Keys.ShouldBe(["level"]);
        badLevel["level"].ShouldBe(["sound.LevelInvalid"]);

        var badStation = await store.SetAsync("config", new StationSoundSettings(true, "low"), Ct);
        badStation["station"].ShouldBe(["sound.StationInvalid"]);

        (await store.GetAsync("scale-1", Ct)).ShouldBe(StationSoundSettings.Default);
        await Should.ThrowAsync<ArgumentException>(() => store.GetAsync("Bad Id", Ct));
    }

    [Fact]
    public async Task Unusable_stored_text_counts_as_the_default()
    {
        await using var database = TestDatabase.Create(DatabaseProvider.Sqlite);
        await using var host = await TestModuleHost.StartAsync(database);
        await using var scope = host.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IPlatformSettings>();
        var store = scope.ServiceProvider.GetRequiredService<StationSoundStore>();

        await settings.SetAsync(PlatformSettingKeys.SoundStationPrefix + "scale-1", "not json", Ct);
        (await store.GetAsync("scale-1", Ct)).ShouldBe(StationSoundSettings.Default);

        await settings.SetAsync(PlatformSettingKeys.SoundStationPrefix + "scale-1", """{ "enabled": false, "level": "loud" }""", Ct);
        (await store.GetAsync("scale-1", Ct)).ShouldBe(StationSoundSettings.Default);
    }
}

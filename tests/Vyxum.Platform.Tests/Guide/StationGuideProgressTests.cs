using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Vyxum.Platform.Abstractions;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.Platform.Tests.Guide;

/// <summary>The station guide: level computation, fading, turn-off, reset and the settings (both providers).</summary>
public class StationGuideProgressTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true, 5, 0, false, GuideLevel.Full)]
    [InlineData(true, 5, 1, false, GuideLevel.Full)]
    [InlineData(true, 5, 2, false, GuideLevel.Light)]
    [InlineData(true, 5, 4, false, GuideLevel.Light)]
    [InlineData(true, 5, 5, false, GuideLevel.Off)]
    [InlineData(true, 3, 3, false, GuideLevel.Off)]
    [InlineData(true, 10, 9, false, GuideLevel.Light)]
    [InlineData(true, 5, 0, true, GuideLevel.Off)]
    [InlineData(false, 5, 0, false, GuideLevel.Off)]
    public void The_level_follows_the_fading_rule(bool enabled, int fadeAfter, int completed, bool turnedOff, GuideLevel expected)
    {
        var settings = (GuideSettings.Default with { Enabled = enabled, FadeAfter = fadeAfter }).ToView();

        GuideLevels.Compute(completed, turnedOff, settings).ShouldBe(expected);
    }

    [Theory]
    [InlineData("weighing", true)]
    [InlineData("a-1", true)]
    [InlineData("Weighing", false)]
    [InlineData("a_b", false)]
    [InlineData("", false)]
    [InlineData("config", true)]
    public void Flow_names_are_lowercase_kebab_case(string flow, bool valid) =>
        GuideLevels.IsValidFlow(flow).ShouldBe(valid);

    [Fact]
    public void The_full_period_is_two_jobs() => GuideLevels.FullFor.ShouldBe(2);

    [Fact]
    public void A_null_flow_is_not_valid() => GuideLevels.IsValidFlow(null).ShouldBeFalse();

    [Theory]
    [InlineData("scale-1", true)]
    [InlineData("config", false)]
    [InlineData("discover", false)]
    [InlineData("Scale 1", false)]
    [InlineData(null, false)]
    public void Station_ids_follow_the_device_id_rules(string? station, bool valid) =>
        StationGuideProgress.IsValidStation(station).ShouldBe(valid);

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task Jobs_fade_the_guide_per_station_and_flow_until_it_is_reset(DatabaseProvider provider)
    {
        var reason = TestDatabase.GetUnavailableReason(provider);
        if (reason is not null)
        {
            Assert.Skip(reason);
        }

        await using var database = TestDatabase.Create(provider);
        await using var host = await TestModuleHost.StartAsync(database);

        async Task<GuideProgress> StepAsync(Func<IGuideProgress, Task<GuideProgress>> action)
        {
            await using var scope = host.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<IGuideProgress>());
        }

        (await StepAsync(g => g.GetAsync("weighing", "scale-1", Ct))).ShouldBe(new GuideProgress("weighing", GuideLevel.Full, 0));
        (await StepAsync(g => g.RecordCompletedAsync("weighing", "scale-1", Ct))).Level.ShouldBe(GuideLevel.Full);
        (await StepAsync(g => g.RecordCompletedAsync("weighing", "scale-1", Ct))).ShouldBe(new GuideProgress("weighing", GuideLevel.Light, 2));
        for (var i = 0; i < 2; i++)
        {
            await StepAsync(g => g.RecordCompletedAsync("weighing", "scale-1", Ct));
        }

        (await StepAsync(g => g.GetAsync("weighing", "scale-1", Ct))).Level.ShouldBe(GuideLevel.Light);
        (await StepAsync(g => g.RecordCompletedAsync("weighing", "scale-1", Ct))).ShouldBe(new GuideProgress("weighing", GuideLevel.Off, 5));

        // Another station and another flow are not touched.
        (await StepAsync(g => g.GetAsync("weighing", "scale-2", Ct))).Level.ShouldBe(GuideLevel.Full);
        (await StepAsync(g => g.GetAsync("recipe", "scale-1", Ct))).Level.ShouldBe(GuideLevel.Full);

        await using (var scope = host.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuideProgress>().TurnOffAsync("recipe", "scale-1", Ct);
        }

        (await StepAsync(g => g.GetAsync("recipe", "scale-1", Ct))).Level.ShouldBe(GuideLevel.Off);

        await using (var scope = host.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuideProgress>().ResetAsync("scale-1", Ct);
        }

        (await StepAsync(g => g.GetAsync("weighing", "scale-1", Ct))).ShouldBe(new GuideProgress("weighing", GuideLevel.Full, 0));
        (await StepAsync(g => g.GetAsync("recipe", "scale-1", Ct))).Level.ShouldBe(GuideLevel.Full);
    }

    [Theory]
    [InlineData(DatabaseProvider.Sqlite)]
    [InlineData(DatabaseProvider.SqlServer)]
    public async Task Settings_default_validate_and_change_the_fading(DatabaseProvider provider)
    {
        var reason = TestDatabase.GetUnavailableReason(provider);
        if (reason is not null)
        {
            Assert.Skip(reason);
        }

        await using var database = TestDatabase.Create(provider);
        await using var host = await TestModuleHost.StartAsync(database);

        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<GuideSettingsStore>();
        var progress = scope.ServiceProvider.GetRequiredService<IGuideProgress>();

        (await store.GetAsync(Ct)).ShouldBe(GuideSettings.Default);

        var bad = await store.SetAsync(GuideSettings.Default with { FadeAfter = 4, StuckSeconds = 15 }, Ct);
        bad.Keys.ShouldBe(["fadeAfter", "stuckSeconds"], ignoreOrder: true);
        bad["fadeAfter"].ShouldBe(["guide.FadeAfterInvalid"]);
        (await store.GetAsync(Ct)).ShouldBe(GuideSettings.Default);

        (await store.SetAsync(new GuideSettings(true, 3, 0, false, false), Ct)).ShouldBeEmpty();
        (await store.GetAsync(Ct)).ShouldBe(new GuideSettings(true, 3, 0, false, false));
        (await scope.ServiceProvider.GetRequiredService<IGuideSettings>().GetAsync(Ct))
            .ShouldBe(new GuideSettingsView(true, 3, 0, false, false));

        for (var i = 0; i < 3; i++)
        {
            await progress.RecordCompletedAsync("weighing", "scale-1", Ct);
        }

        (await progress.GetAsync("weighing", "scale-1", Ct)).Level.ShouldBe(GuideLevel.Off);

        await store.SetAsync(GuideSettings.Default with { Enabled = false }, Ct);
        (await progress.GetAsync("weighing", "scale-2", Ct)).Level.ShouldBe(GuideLevel.Off);
    }

    [Fact]
    public async Task An_invalid_flow_or_station_is_refused()
    {
        await using var database = TestDatabase.Create(DatabaseProvider.Sqlite);
        await using var host = await TestModuleHost.StartAsync(database);
        await using var scope = host.CreateScope();
        var progress = scope.ServiceProvider.GetRequiredService<IGuideProgress>();

        await Should.ThrowAsync<ArgumentException>(() => progress.GetAsync("Weighing", "scale-1", Ct));
        await Should.ThrowAsync<ArgumentException>(() => progress.GetAsync("weighing", "Bad Id", Ct));
        await Should.ThrowAsync<ArgumentException>(() => progress.ResetAsync("config", Ct));
    }
}

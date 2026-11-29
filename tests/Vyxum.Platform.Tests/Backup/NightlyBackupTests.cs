using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace Vyxum.Platform.Tests.Backup;

public class NightlyBackupTests
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.CreateCustomTimeZone("test+3", TimeSpan.FromHours(3), "test", "test");

    [Theory]
    [InlineData("2026-11-29T00:30:00+03:00", "2026-11-29T02:00:00+03:00")]
    [InlineData("2026-11-29T01:59:59+03:00", "2026-11-29T02:00:00+03:00")]
    [InlineData("2026-11-29T02:00:00+03:00", "2026-11-30T02:00:00+03:00")]
    [InlineData("2026-11-29T12:00:00+03:00", "2026-11-30T02:00:00+03:00")]
    [InlineData("2026-12-31T23:59:00+03:00", "2027-01-01T02:00:00+03:00")]
    public void The_next_run_is_the_next_time_of_day_on_the_local_clock(string after, string expected)
    {
        NightlySchedule.Next(DateTimeOffset.Parse(after), new TimeOnly(2, 0), Istanbul).ShouldBe(DateTimeOffset.Parse(expected));
    }

    [Fact]
    public void The_hour_skipped_by_summer_time_runs_an_hour_later()
    {
        var rule = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        var adjustment = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1), rule, end);
        var zone = TimeZoneInfo.CreateCustomTimeZone("dst", TimeSpan.Zero, "dst", "std", "dst", [adjustment]);

        // On 29 March 02:00 does not exist (clocks go from 02:00 to 03:00).
        var next = NightlySchedule.Next(new DateTimeOffset(2027, 3, 29, 0, 0, 0, TimeSpan.Zero), new TimeOnly(2, 30), zone);

        TimeZoneInfo.ConvertTime(next, zone).DateTime.ShouldBe(new DateTime(2027, 3, 29, 3, 30, 0));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        condition().ShouldBeTrue();
    }

    /// <summary>Moves the clock once the service is waiting on it (it may start on another thread).</summary>
    private static async Task AdvanceAsync(BackupHarness harness, TimeSpan by)
    {
        await WaitUntilAsync(() => harness.Time.PendingTimers > 0);
        harness.Time.Advance(by);
    }

    private static (NightlyBackupService Service, BackupHarness Harness) Create(BackupOptions? options = null, DateTimeOffset? start = null)
    {
        var harness = new BackupHarness(options, start);
        var service = new NightlyBackupService(harness.Backups, harness.Options, harness.Time, NullLogger<NightlyBackupService>.Instance);
        return (service, harness);
    }

    private static int Nightlies(BackupHarness harness) => harness.Backups.List().Count(b => b.Reason == "nightly");

    [Fact]
    public async Task A_missed_backup_is_made_up_shortly_after_start_when_the_newest_nightly_is_older_than_a_day()
    {
        var (service, harness) = Create(start: new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));
        using var _ = harness;
        harness.Engine.Seed("nightly", harness.Time.GetUtcNow().UtcDateTime.AddHours(-30));
        await service.StartAsync(TestContext.Current.CancellationToken);

        Nightlies(harness).ShouldBe(1);
        await AdvanceAsync(harness, NightlyBackupService.StartupDelay);
        await WaitUntilAsync(() => Nightlies(harness) == 2);

        harness.Backups.LastNightly()!.Succeeded.ShouldBeTrue();
        await service.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_computer_that_never_had_a_nightly_backup_gets_one_after_start()
    {
        var (service, harness) = Create(start: new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));
        using var _ = harness;
        await service.StartAsync(TestContext.Current.CancellationToken);

        await AdvanceAsync(harness, NightlyBackupService.StartupDelay);
        await WaitUntilAsync(() => Nightlies(harness) == 1);
        await service.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_recent_nightly_backup_is_not_repeated_at_start_and_the_next_one_is_taken_at_the_set_time()
    {
        var (service, harness) = Create(
            new BackupOptions { NightlyTime = "02:00" }, new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));
        using var _ = harness;
        harness.Engine.Seed("nightly", harness.Time.GetUtcNow().UtcDateTime.AddHours(-7));
        await service.StartAsync(TestContext.Current.CancellationToken);

        await AdvanceAsync(harness, NightlyBackupService.StartupDelay + TimeSpan.FromMinutes(1));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Nightlies(harness).ShouldBe(1);

        // 09:06 -> 01:59 the next day: still nothing.
        for (var i = 0; i < 17; i++)
        {
            await AdvanceAsync(harness, TimeSpan.FromMinutes(30));
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        Nightlies(harness).ShouldBe(1);
        harness.Time.GetUtcNow().ToString("HH:mm").ShouldBe("17:36");

        // Run on to 02:00 the next day.
        await AdvanceAsync(harness, TimeSpan.FromMinutes(24 * 60 - (17 * 60 + 36) + 2 * 60 - 1));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Nightlies(harness).ShouldBe(1);
        await AdvanceAsync(harness, TimeSpan.FromMinutes(1));
        await WaitUntilAsync(() => Nightlies(harness) == 2);

        harness.Backups.List()[0].CreatedAtUtc.Hour.ShouldBe(2);
        await service.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_failed_backup_is_recorded_for_the_screen_and_the_service_keeps_going()
    {
        var (service, harness) = Create(start: new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));
        using var _ = harness;
        harness.Engine.CreateFails = new BackupException("SqlServerNoPermission", "no rights");
        await service.StartAsync(TestContext.Current.CancellationToken);

        await AdvanceAsync(harness, NightlyBackupService.StartupDelay);
        await WaitUntilAsync(() => harness.Backups.LastNightly() is { Succeeded: false });

        harness.Backups.LastNightly()!.ErrorCode.ShouldBe("backup.SqlServerNoPermission");
        Nightlies(harness).ShouldBe(0);

        // The next night works again and the result is replaced.
        harness.Engine.CreateFails = null;
        await AdvanceAsync(harness, TimeSpan.FromHours(20));
        await WaitUntilAsync(() => harness.Backups.LastNightly() is { Succeeded: true });
        Nightlies(harness).ShouldBe(1);
        await service.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_unexpected_error_is_recorded_and_never_escapes()
    {
        var (service, harness) = Create(start: new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));
        using var _ = harness;
        harness.Engine.CreateFails = new InvalidOperationException("boom");

        await service.TakeAsync(TestContext.Current.CancellationToken);

        harness.Backups.LastNightly()!.ErrorCode.ShouldBe("backup.Failed");
    }

    [Fact]
    public async Task Nothing_is_taken_when_the_nightly_backup_is_turned_off()
    {
        var (service, harness) = Create(new BackupOptions { NightlyEnabled = false }, new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));
        using var _ = harness;
        await service.StartAsync(TestContext.Current.CancellationToken);

        await AdvanceAsync(harness, NightlyBackupService.StartupDelay);
        for (var i = 0; i < 50; i++)
        {
            await AdvanceAsync(harness, TimeSpan.FromHours(1));
            await Task.Delay(2, TestContext.Current.CancellationToken);
        }

        Nightlies(harness).ShouldBe(0);
        await service.StopAsync(TestContext.Current.CancellationToken);
    }
}

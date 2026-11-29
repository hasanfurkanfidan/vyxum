using Shouldly;
using Vyxum.Platform.Testing;
using Xunit;

namespace Vyxum.Platform.Tests.Testing;

/// <summary>The slot logic and the orphan filter of the SQL Server test helpers, without a server.</summary>
public class SqlServerTestLimitsTests
{
    private sealed class FakeLock(params string[] heldByOthers) : IServerLock
    {
        public List<string> Tried { get; } = [];

        public HashSet<string> Others { get; } = [.. heldByOthers];

        public Action? OnTry { get; set; }

        public bool TryAcquire(string resource, int timeoutMilliseconds)
        {
            timeoutMilliseconds.ShouldBe(0);
            Tried.Add(resource);
            OnTry?.Invoke();
            return !Others.Contains(resource);
        }

        public void Release()
        {
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void The_first_free_slot_is_taken()
    {
        var locks = new FakeLock("vyxum_test_slot_0", "vyxum_test_slot_1");
        TestSlots.Acquire(locks, 4, TimeSpan.FromMinutes(1), TimeSpan.FromMilliseconds(1), _ => { }, () => TimeSpan.Zero).ShouldBe(2);
        locks.Tried.ShouldBe(["vyxum_test_slot_0", "vyxum_test_slot_1", "vyxum_test_slot_2"]);
    }

    [Fact]
    public void It_waits_and_tries_again_until_a_slot_is_freed()
    {
        var locks = new FakeLock("vyxum_test_slot_0", "vyxum_test_slot_1");
        var sleeps = 0;
        var slot = TestSlots.Acquire(locks, 2, TimeSpan.FromMinutes(1), TimeSpan.FromMilliseconds(5), _ =>
        {
            if (++sleeps == 3)
            {
                locks.Others.Remove("vyxum_test_slot_1");
            }
        }, () => TimeSpan.Zero);
        slot.ShouldBe(1);
        sleeps.ShouldBe(3);
    }

    [Fact]
    public void It_gives_up_with_a_message_that_names_the_variable()
    {
        var locks = new FakeLock("vyxum_test_slot_0");
        var now = TimeSpan.Zero;
        var ex = Should.Throw<TimeoutException>(() =>
            TestSlots.Acquire(locks, 1, TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(1), _ => { }, () => now += TimeSpan.FromMinutes(10)));
        ex.Message.ShouldContain("VYXUM_TEST_SQLSERVER_PARALLEL");
    }

    [Fact]
    public void Only_old_test_databases_are_orphans()
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0);
        TestOrphans.IsOrphanDatabase("vyxum_test_2026_abc", now.AddHours(-4), now).ShouldBeTrue();
        TestOrphans.IsOrphanDatabase("vyxum_test_2026_abc", now.AddHours(-1), now).ShouldBeFalse();
        TestOrphans.IsOrphanDatabase("vyxum_production", now.AddDays(-30), now).ShouldBeFalse();
        TestOrphans.IsOrphanDatabase("master", now.AddDays(-300), now).ShouldBeFalse();
    }

    [Fact]
    public void Only_old_unattached_test_files_are_orphans()
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        var attached = new HashSet<string>([@"C:\u\vyxum_test_live.mdf"], StringComparer.OrdinalIgnoreCase);
        var old = now.AddHours(-5);
        TestOrphans.IsOrphanFile(@"C:\u\vyxum_test_dead.mdf", attached, old, now).ShouldBeTrue();
        TestOrphans.IsOrphanFile(@"C:\u\vyxum_test_dead_log.ldf", attached, old, now).ShouldBeTrue();
        TestOrphans.IsOrphanFile(@"C:\u\vyxum_test_live.mdf", attached, old, now).ShouldBeFalse();
        TestOrphans.IsOrphanFile(@"C:\u\vyxum_test_new.mdf", attached, now.AddMinutes(-10), now).ShouldBeFalse();
        TestOrphans.IsOrphanFile(@"C:\u\customer.mdf", attached, old, now).ShouldBeFalse();
        TestOrphans.IsOrphanFile(@"C:\u\vyxum_test_dead.bak", attached, old, now).ShouldBeFalse();
    }
}

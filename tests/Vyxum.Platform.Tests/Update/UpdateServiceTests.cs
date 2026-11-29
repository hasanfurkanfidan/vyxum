using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;
using Vyxum.Licensing;
using Vyxum.Platform.Tests.Backup;
using Xunit;

namespace Vyxum.Platform.Tests.Update;

public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vyxum-update-tests", Guid.NewGuid().ToString("N"));
    private readonly BackupHarness _backups = new();
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly FakeLauncher _launcher;
    private readonly UpdateKeyRing _ring;

    public UpdateServiceTests()
    {
        Directory.CreateDirectory(_folder);
        _launcher = new FakeLauncher(_backups.Engine);
        _ring = new UpdateKeyRing([KeyValuePair.Create("vxu-test", _key.ExportSubjectPublicKeyInfo())]);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _key.Dispose();
        _backups.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private UpdateService Service(string version = "1.0.0", long max = 10_000_000, bool supported = true, TimeProvider? time = null)
    {
        _launcher.Supported = supported;
        return new UpdateService(
            new SetupState(Path.Combine(_folder, "data"), version), _backups.Backups, _ring, _launcher, time ?? _backups.Time,
            Options.Create(new UpdateOptions { MaxPackageBytes = max }), NullLogger<UpdateService>.Instance);
    }

    private MemoryStream Package(string version = "1.1.0", string? min = null, string keyId = "vxu-test", int size = 3000)
    {
        var setup = Path.Combine(_folder, "VyxumSetup.exe");
        File.WriteAllBytes(setup, RandomNumberGenerator.GetBytes(size));
        var output = new MemoryStream();
        UpdatePackage.Create(setup, version, min, keyId, _key, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), output);
        output.Position = 0;
        return output;
    }

    [Fact]
    public async Task A_good_package_is_staged_and_shown()
    {
        var service = Service();
        var staged = await service.StageAsync(Package(min: "0.9.0"), Ct);
        staged.Version.ShouldBe("1.1.0");
        staged.MinimumVersion.ShouldBe("0.9.0");
        service.GetStatus().Staged.ShouldBe(staged);
        Directory.GetFiles(service.UpdatesDirectory, "*.part").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("1.1.0", "1.1.0", "SameVersion")]
    [InlineData("1.2.0", "1.1.0", "Older")]
    [InlineData("1.0.0", "1.1.0", "BelowMinimum")]
    public async Task Same_older_and_too_new_for_minimum_are_refused(string current, string offered, string key)
    {
        var service = Service(current);
        var ex = await Should.ThrowAsync<UpdateException>(() => service.StageAsync(Package(offered, key == "BelowMinimum" ? "1.0.5" : null), Ct));
        ex.Key.ShouldBe(key);
        service.GetStatus().Staged.ShouldBeNull();
    }

    [Fact]
    public async Task An_unknown_key_and_a_non_package_are_refused()
    {
        var service = Service();
        (await Should.ThrowAsync<UpdateException>(() => service.StageAsync(Package(keyId: "other"), Ct))).Key.ShouldBe("NotTrusted");
        (await Should.ThrowAsync<UpdateException>(() => service.StageAsync(new MemoryStream([1, 2, 3]), Ct))).Key.ShouldBe("NotAPackage");
    }

    [Fact]
    public async Task A_package_over_the_limit_is_refused_and_leaves_nothing()
    {
        var service = Service(max: 1000);
        (await Should.ThrowAsync<UpdateException>(() => service.StageAsync(Package(), Ct))).Key.ShouldBe("TooLarge");
        Directory.GetFiles(service.UpdatesDirectory).ShouldBeEmpty();
    }

    [Fact]
    public async Task Install_takes_the_backup_before_it_launches()
    {
        var service = Service();
        await service.StageAsync(Package(), Ct);
        var last = await service.InstallAsync(Ct);

        _launcher.Calls.ShouldBe(["create beforeupdate", "launch 1.0.0>1.1.0"]);
        last.Status.ShouldBe("started");
        last.BackupId.ShouldNotBeNull();
        _launcher.Request!.LogPath.ShouldContain("update-20261129-120000.log");
        _backups.Backups.List().ShouldContain(b => b.Reason == "beforeupdate");
    }

    [Fact]
    public async Task Install_does_not_launch_when_the_backup_fails()
    {
        var service = Service();
        await service.StageAsync(Package(), Ct);
        _backups.Engine.CreateFails = new BackupException("Failed", "disk full");

        var ex = await Should.ThrowAsync<UpdateException>(() => service.InstallAsync(Ct));
        ex.Key.ShouldBe("BackupFailed");
        _launcher.Calls.ShouldNotContain(c => c.StartsWith("launch", StringComparison.Ordinal));
        service.GetStatus().Last.ShouldBeNull();
    }

    [Fact]
    public async Task Install_verifies_the_staged_file_again()
    {
        var service = Service();
        await service.StageAsync(Package(), Ct);
        var path = Path.Combine(service.UpdatesDirectory, UpdateService.StagedPackageName);
        var bytes = File.ReadAllBytes(path);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        await Should.ThrowAsync<UpdateException>(() => service.InstallAsync(Ct));
        _launcher.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Install_without_a_package_or_on_an_unsupported_system_is_refused()
    {
        (await Should.ThrowAsync<UpdateException>(() => Service().InstallAsync(Ct))).Key.ShouldBe("NothingStaged");
        var unsupported = Service(supported: false);
        (await Should.ThrowAsync<UpdateException>(() => unsupported.InstallAsync(Ct))).Key.ShouldBe("Unsupported");
        unsupported.GetStatus().CanInstall.ShouldBeFalse();
    }

    [Fact]
    public async Task A_failed_launch_leaves_no_started_update()
    {
        var service = Service();
        await service.StageAsync(Package(), Ct);
        _launcher.Fail = true;
        (await Should.ThrowAsync<UpdateException>(() => service.InstallAsync(Ct))).Key.ShouldBe("LaunchFailed");
        service.GetStatus().Last.ShouldBeNull();
    }

    [Fact]
    public async Task After_the_restart_the_status_says_updated_and_stays_so()
    {
        var before = Service("1.0.0");
        await before.StageAsync(Package(), Ct);
        await before.InstallAsync(Ct);
        before.GetStatus().Last!.Status.ShouldBe("started");

        var after = Service("1.1.0");
        var last = after.GetStatus().Last!;
        last.Status.ShouldBe("completed");
        last.FromVersion.ShouldBe("1.0.0");
        last.ToVersion.ShouldBe("1.1.0");
        last.CompletedUtc.ShouldNotBeNull();
        Service("1.1.0").GetStatus().Last!.CompletedUtc.ShouldBe(last.CompletedUtc);
    }

    [Fact]
    public async Task An_update_that_never_arrives_is_reported_as_not_finished()
    {
        var service = Service("1.0.0");
        await service.StageAsync(Package(), Ct);
        await service.InstallAsync(Ct);
        _backups.Time.Advance(TimeSpan.FromHours(1));
        service.GetStatus().Last!.Status.ShouldBe("notfinished");
    }

    private sealed class FakeLauncher(FakeBackupEngine engine) : IUpdateLauncher
    {
        public bool Supported { get; set; } = true;

        public bool Fail { get; set; }

        public UpdateLaunchRequest? Request { get; private set; }

        public List<string> Calls => [.. engine.Log.Where(l => l.StartsWith("create", StringComparison.Ordinal)), .. _launches];

        private readonly List<string> _launches = [];

        public bool IsSupported => Supported;

        public Task LaunchAsync(UpdateLaunchRequest request, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new UpdateException("LaunchFailed", "no");
            }

            Request = request;
            _launches.Add($"launch {request.FromVersion}>{request.ToVersion}");
            return Task.CompletedTask;
        }
    }
}

using System.Security.Cryptography;
using Shouldly;
using Vyxum.Licensing;
using Xunit;

namespace Vyxum.Platform.Tests.Update;

public sealed class UpdateApplierTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "vyxum-apply-tests", Guid.NewGuid().ToString("N"));
    private readonly string _protected;
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly UpdateKeyRing _ring;
    private readonly Starter _starter = new();
    private readonly DateTimeOffset _now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    public UpdateApplierTests()
    {
        _protected = Path.Combine(_data, "protected");
        Directory.CreateDirectory(Path.Combine(_data, "updates"));
        Directory.CreateDirectory(_protected);
        _ring = new UpdateKeyRing([KeyValuePair.Create("vxu-test", _key.ExportSubjectPublicKeyInfo())]);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_data, recursive: true);
    }

    private void Stage(string version = "1.1.0", Func<byte[], byte[]>? tamper = null)
    {
        var setup = Path.Combine(_data, "VyxumSetup.exe");
        File.WriteAllBytes(setup, RandomNumberGenerator.GetBytes(2000));
        using var output = new MemoryStream();
        UpdatePackage.Create(setup, version, null, "vxu-test", _key, _now, output);
        var bytes = output.ToArray();
        File.WriteAllBytes(Path.Combine(_data, "updates", UpdateService.StagedPackageName), tamper is null ? bytes : tamper(bytes));
    }

    private Task Request(DateTimeOffset? at = null) => UpdateApplier.WritePendingAsync(_data, "1.0.0", "1.1.0", at ?? _now, Ct);

    private Task<int> Run(string running = "1.0.0") =>
        UpdateApplier.RunAsync(_data, running, _ring, _starter, _protected, new FixedTime(_now), TextWriter.Null, Ct);

    [Fact]
    public async Task A_valid_request_starts_the_extracted_setup_with_silent_switches()
    {
        Stage();
        await Request();
        (await Run()).ShouldBe(0);

        _starter.Started.ShouldHaveSingleItem();
        _starter.Started[0].Exe.ShouldStartWith(_protected);
        _starter.Started[0].Arguments.ShouldContain("/VERYSILENT");
        _starter.Started[0].Arguments.ShouldContain("/SUPPRESSMSGBOXES");
        _starter.Started[0].Arguments.ShouldContain("/NORESTART");
        _starter.Started[0].Arguments.ShouldContain("update-20261129-120000.log");
        UpdateApplier.IsConsumed(_data).ShouldBeTrue();
    }

    [Fact]
    public async Task Nothing_starts_without_a_request()
    {
        Stage();
        (await Run()).ShouldBe(0);
        _starter.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_tampered_package_is_not_started()
    {
        Stage(tamper: b => { b[^200] ^= 0xFF; return b; });
        await Request();
        (await Run()).ShouldNotBe(0);
        _starter.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_old_request_a_downgrade_and_a_replay_are_not_started()
    {
        Stage();
        await Request(_now.AddHours(-1));
        (await Run()).ShouldNotBe(0);

        await Request();
        (await Run("1.1.0")).ShouldNotBe(0);

        await Request();
        (await Run()).ShouldBe(0);
        (await Run()).ShouldBe(0); // the request was consumed: no second start
        _starter.Started.Count.ShouldBe(1);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Starter : IUpdateProcessStarter
    {
        public List<(string Exe, string Arguments)> Started { get; } = [];

        public void StartDetached(string executable, string arguments) => Started.Add((executable, arguments));
    }
}

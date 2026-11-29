using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Shouldly;
using Xunit;

namespace Vyxum.Licensing.Tests;

public sealed class UpdatePackageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vyxum-upd-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _setup;

    public UpdatePackageTests()
    {
        Directory.CreateDirectory(_folder);
        _setup = Path.Combine(_folder, "VyxumSetup-1.2.0.exe");
        File.WriteAllBytes(_setup, RandomNumberGenerator.GetBytes(5000));
    }

    private UpdateKeyRing Ring(string id = "vxu-test") => new([KeyValuePair.Create(id, _key.ExportSubjectPublicKeyInfo())]);

    private byte[] Make(string version = "1.2.0", string? min = null, string keyId = "vxu-test", ECDsa? signer = null)
    {
        using var output = new MemoryStream();
        UpdatePackage.Create(_setup, version, min, keyId, signer ?? _key, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), output);
        return output.ToArray();
    }

    private static Task<UpdatePackageResult> Read(byte[] bytes, IUpdateKeyRing ring, string? to = null) =>
        UpdatePackage.ReadAsync(new MemoryStream(bytes), ring, to, TestContext.Current.CancellationToken);

    private static byte[] Rewrite(byte[] package, string entryName, Func<byte[], byte[]> change)
    {
        using var input = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries)
            {
                using var ms = new MemoryStream();
                using (var s = entry.Open())
                {
                    s.CopyTo(ms);
                }

                var bytes = entry.FullName == entryName ? change(ms.ToArray()) : ms.ToArray();
                using var w = zip.CreateEntry(entry.FullName).Open();
                w.Write(bytes);
            }
        }

        return output.ToArray();
    }

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task A_good_package_is_accepted_and_extracts_the_setup()
    {
        var target = Path.Combine(_folder, "out.exe");
        var result = await Read(Make(), Ring(), target);
        result.IsValid.ShouldBeTrue();
        result.Manifest!.Version.ShouldBe("1.2.0");
        result.Manifest.Product.ShouldBe("Vyxum");
        File.ReadAllBytes(target).ShouldBe(File.ReadAllBytes(_setup));
    }

    [Fact]
    public async Task A_tampered_setup_file_is_refused_and_not_left_behind()
    {
        var bad = Rewrite(Make(), "VyxumSetup-1.2.0.exe", b => { b[10] ^= 1; return b; });
        var target = Path.Combine(_folder, "out.exe");
        (await Read(bad, Ring(), target)).Error.ShouldBe(UpdatePackageError.FileMismatch);
        File.Exists(target).ShouldBeFalse();
    }

    [Fact]
    public async Task A_tampered_manifest_is_refused()
    {
        var bad = Rewrite(Make(), "manifest.json", b => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(b).Replace("1.2.0", "9.9.9", StringComparison.Ordinal)));
        (await Read(bad, Ring())).Error.ShouldBe(UpdatePackageError.BadSignature);
    }

    [Fact]
    public async Task An_unknown_key_is_refused()
    {
        (await Read(Make(keyId: "other"), Ring())).Error.ShouldBe(UpdatePackageError.UnknownKey);
    }

    [Fact]
    public async Task A_signature_from_another_key_is_refused()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        (await Read(Make(signer: other), Ring())).Error.ShouldBe(UpdatePackageError.BadSignature);
    }

    [Fact]
    public async Task A_license_key_cannot_sign_updates()
    {
        // The license ring and the update ring are separate: the same key under the license ring is unknown to updates.
        var licenseOnly = new UpdateKeyRing([]);
        (await Read(Make(), licenseOnly)).Error.ShouldBe(UpdatePackageError.UnknownKey);

        // And a license signature (no label) is not valid as a manifest signature even with the same key.
        var package = Make();
        var manifest = ReadEntry(package, "manifest.json");
        var licenseSignature = _key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var swapped = Rewrite(package, "manifest.sig", _ => Encoding.ASCII.GetBytes(Convert.ToBase64String(licenseSignature)));
        (await Read(swapped, Ring())).Error.ShouldBe(UpdatePackageError.BadSignature);
    }

    [Fact]
    public void Production_trusts_no_license_key_for_updates()
    {
        foreach (var id in TrustedKeys.PublicKeys.Keys)
        {
            UpdateKeyRing.Trusted.TryGetPublicKey(id, out _).ShouldBeFalse();
        }
    }

    [Fact]
    public void The_compiled_in_update_keys_and_license_keys_do_not_overlap()
    {
        TrustedUpdateKeys.PublicKeys.Values.Intersect(TrustedKeys.PublicKeys.Values).ShouldBeEmpty();
        TrustedUpdateKeys.PublicKeys.Keys.Intersect(TrustedKeys.PublicKeys.Keys).ShouldBeEmpty();
    }

    [Fact]
    public async Task Missing_or_extra_files_are_refused()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("manifest.json");
        }

        (await Read(stream.ToArray(), Ring())).Error.ShouldBe(UpdatePackageError.Incomplete);
        (await Read([1, 2, 3], Ring())).Error.ShouldBe(UpdatePackageError.NotAPackage);
    }

    [Theory]
    [InlineData("1.1.0", "1.2.0", null, UpdateEligibility.Allowed)]
    [InlineData("1.2.0", "1.2.0", null, UpdateEligibility.SameVersion)]
    [InlineData("1.3.0", "1.2.0", null, UpdateEligibility.Downgrade)]
    [InlineData("1.2.0-beta", "1.2.0", null, UpdateEligibility.Allowed)]
    [InlineData("1.0.0", "1.2.0", "1.1.0", UpdateEligibility.BelowMinimum)]
    [InlineData("1.1.0", "1.2.0", "1.1.0", UpdateEligibility.Allowed)]
    [InlineData("junk", "1.2.0", null, UpdateEligibility.UnknownCurrentVersion)]
    public void Version_rules(string current, string next, string? min, UpdateEligibility expected)
    {
        UpdateRules.Check(current, new UpdateManifest { Version = next, MinimumVersion = min }).ShouldBe(expected);
    }

    private static byte[] ReadEntry(byte[] package, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        using var ms = new MemoryStream();
        using var s = zip.GetEntry(name)!.Open();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}

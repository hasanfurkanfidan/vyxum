using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vyxum.Licensing;

/// <summary>The signed description of an update, <c>manifest.json</c> in a <c>.vxupdate</c> package.</summary>
public sealed class UpdateManifest
{
    /// <summary>The only product name.</summary>
    public const string ProductName = "Vyxum";

    /// <summary>The product, always <c>Vyxum</c>.</summary>
    public string Product { get; set; } = string.Empty;

    /// <summary>The version the setup installs.</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>The oldest installed version this update may be applied to, or <see langword="null"/> for any.</summary>
    public string? MinimumVersion { get; set; }

    /// <summary>When the package was made (UTC).</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>The setup file inside the package.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>The size of the setup file in bytes.</summary>
    public long Size { get; set; }

    /// <summary>The SHA-256 of the setup file, lower-case hex.</summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>The id of the update key that signed it.</summary>
    public string KeyId { get; set; } = string.Empty;
}

/// <summary>Why a package was refused.</summary>
public enum UpdatePackageError
{
    /// <summary>Not a zip file, or damaged.</summary>
    NotAPackage,

    /// <summary>manifest.json, manifest.sig or the setup file is missing, or the package holds other files.</summary>
    Incomplete,

    /// <summary>The manifest is not valid.</summary>
    InvalidManifest,

    /// <summary>The key id is not an update key this build trusts.</summary>
    UnknownKey,

    /// <summary>The signature does not match the manifest.</summary>
    BadSignature,

    /// <summary>The product is not Vyxum.</summary>
    WrongProduct,

    /// <summary>The setup file differs from the manifest (size or hash).</summary>
    FileMismatch,
}

/// <summary>The result of reading a package: the manifest, or the reason it is refused.</summary>
public sealed class UpdatePackageResult
{
    private UpdatePackageResult()
    {
    }

    /// <summary>The verified manifest, when <see cref="Error"/> is null.</summary>
    public UpdateManifest? Manifest { get; private init; }

    /// <summary>Why the package is refused.</summary>
    public UpdatePackageError? Error { get; private init; }

    /// <summary>True when the package is trusted.</summary>
    public bool IsValid => Error is null;

    internal static UpdatePackageResult Ok(UpdateManifest manifest) => new() { Manifest = manifest };

    internal static UpdatePackageResult Fail(UpdatePackageError error) => new() { Error = error };
}

/// <summary>
/// The <c>.vxupdate</c> format: a zip with <c>manifest.json</c>, <c>manifest.sig</c> (base64 ECDSA P-256 / SHA-256 signature,
/// IEEE P1363) and the setup exe. The signature covers a fixed label followed by the exact manifest bytes, so a license
/// signature is never valid for a manifest even under the same key.
/// </summary>
public static partial class UpdatePackage
{
    /// <summary>File extension of a package.</summary>
    public const string Extension = ".vxupdate";

    /// <summary>Name of the manifest entry.</summary>
    public const string ManifestEntry = "manifest.json";

    /// <summary>Name of the signature entry.</summary>
    public const string SignatureEntry = "manifest.sig";

    private const int MaxSmallEntry = 64 * 1024;
    private static readonly byte[] Label = Encoding.UTF8.GetBytes("vyxum-update/1\n");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        WriteIndented = true,
    };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,100}\.exe$", RegexOptions.CultureInvariant)]
    private static partial Regex SetupName();

    /// <summary>Writes a signed package for <paramref name="setupPath"/>.</summary>
    /// <exception cref="ArgumentException">An argument is invalid.</exception>
    public static void Create(string setupPath, string version, string? minimumVersion, string keyId, ECDsa privateKey, DateTimeOffset createdUtc, Stream output)
    {
        ArgumentNullException.ThrowIfNull(privateKey);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        if (!UpdateVersion.TryParse(version, out _))
            throw new ArgumentException($"'{version}' is not a valid version.", nameof(version));
        if (minimumVersion is not null && !UpdateVersion.TryParse(minimumVersion, out _))
            throw new ArgumentException($"'{minimumVersion}' is not a valid version.", nameof(minimumVersion));
        var fileName = Path.GetFileName(setupPath);
        if (!SetupName().IsMatch(fileName))
            throw new ArgumentException($"The setup file name '{fileName}' must be letters, digits, '.', '_' or '-' and end with .exe.", nameof(setupPath));

        string hash;
        long size;
        using (var input = File.OpenRead(setupPath))
        {
            size = input.Length;
            hash = Convert.ToHexStringLower(SHA256.HashData(input));
        }

        var manifest = new UpdateManifest
        {
            Product = UpdateManifest.ProductName,
            Version = version,
            MinimumVersion = minimumVersion,
            CreatedUtc = createdUtc.ToUniversalTime(),
            FileName = fileName,
            Size = size,
            Sha256 = hash,
            KeyId = keyId,
        };
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, Json);
        var signature = privateKey.SignData(Concat(manifestBytes), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        EcdsaSignatures.NormalizeLowS(signature);

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        WriteEntry(zip, ManifestEntry, manifestBytes);
        WriteEntry(zip, SignatureEntry, Encoding.ASCII.GetBytes(Convert.ToBase64String(signature)));
        var entry = zip.CreateEntry(fileName, CompressionLevel.NoCompression);
        using var target = entry.Open();
        using var source = File.OpenRead(setupPath);
        source.CopyTo(target);
    }

    /// <summary>
    /// Checks a package: structure, signature, product, and the size and SHA-256 of the setup file. When
    /// <paramref name="extractTo"/> is given, the setup file is written there while it is hashed, and removed again on a mismatch.
    /// </summary>
    public static async Task<UpdatePackageResult> ReadAsync(Stream package, IUpdateKeyRing keys, string? extractTo = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(keys);
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            return UpdatePackageResult.Fail(UpdatePackageError.NotAPackage);
        }

        using (zip)
        {
            try
            {
                return await ReadCoreAsync(zip, keys, extractTo, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or FormatException or IOException)
            {
                return UpdatePackageResult.Fail(UpdatePackageError.NotAPackage);
            }
        }
    }

    private static async Task<UpdatePackageResult> ReadCoreAsync(ZipArchive zip, IUpdateKeyRing keys, string? extractTo, CancellationToken ct)
    {
        if (zip.Entries.Count != 3 || zip.GetEntry(ManifestEntry) is not { } manifestEntry || zip.GetEntry(SignatureEntry) is not { } sigEntry)
            return UpdatePackageResult.Fail(UpdatePackageError.Incomplete);
        if (manifestEntry.Length > MaxSmallEntry || sigEntry.Length > MaxSmallEntry)
            return UpdatePackageResult.Fail(UpdatePackageError.InvalidManifest);

        var manifestBytes = await ReadAllAsync(manifestEntry, ct).ConfigureAwait(false);
        var signatureText = Encoding.ASCII.GetString(await ReadAllAsync(sigEntry, ct).ConfigureAwait(false)).Trim();

        UpdateManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<UpdateManifest>(manifestBytes, Json);
        }
        catch (JsonException)
        {
            return UpdatePackageResult.Fail(UpdatePackageError.InvalidManifest);
        }

        if (manifest is null || string.IsNullOrWhiteSpace(manifest.KeyId))
            return UpdatePackageResult.Fail(UpdatePackageError.InvalidManifest);
        if (!keys.TryGetPublicKey(manifest.KeyId, out var spki))
            return UpdatePackageResult.Fail(UpdatePackageError.UnknownKey);

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(signatureText);
        }
        catch (FormatException)
        {
            return UpdatePackageResult.Fail(UpdatePackageError.BadSignature);
        }

        if (!VerifySignature(spki.Span, Concat(manifestBytes), signature))
            return UpdatePackageResult.Fail(UpdatePackageError.BadSignature);

        // From here the manifest is trusted.
        if (manifest.Product != UpdateManifest.ProductName)
            return UpdatePackageResult.Fail(UpdatePackageError.WrongProduct);
        if (!UpdateVersion.TryParse(manifest.Version, out _)
            || (manifest.MinimumVersion is not null && !UpdateVersion.TryParse(manifest.MinimumVersion, out _))
            || !SetupName().IsMatch(manifest.FileName)
            || manifest.Size <= 0
            || manifest.Sha256.Length != 64)
            return UpdatePackageResult.Fail(UpdatePackageError.InvalidManifest);

        if (zip.GetEntry(manifest.FileName) is not { } setup)
            return UpdatePackageResult.Fail(UpdatePackageError.Incomplete);
        if (setup.Length != manifest.Size)
            return UpdatePackageResult.Fail(UpdatePackageError.FileMismatch);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        FileStream? target = null;
        try
        {
            if (extractTo is not null)
            {
                target = new FileStream(extractTo, FileMode.Create, FileAccess.Write, FileShare.None);
            }

            await using var source = await setup.OpenAsync(ct).ConfigureAwait(false);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > manifest.Size)
                    break;
                hash.AppendData(buffer, 0, read);
                if (target is not null)
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }

            var ok = total == manifest.Size && string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), manifest.Sha256, StringComparison.OrdinalIgnoreCase);
            if (!ok)
            {
                if (target is not null)
                {
                    await target.DisposeAsync().ConfigureAwait(false);
                    target = null;
                    File.Delete(extractTo!);
                }

                return UpdatePackageResult.Fail(UpdatePackageError.FileMismatch);
            }
        }
        finally
        {
            if (target is not null)
                await target.DisposeAsync().ConfigureAwait(false);
        }

        return UpdatePackageResult.Ok(manifest);
    }

    private static bool VerifySignature(ReadOnlySpan<byte> spki, byte[] data, byte[] signature)
    {
        if (signature.Length != EcdsaSignatures.P256Length)
            return false;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static byte[] Concat(byte[] manifestBytes) => [.. Label, .. manifestBytes];

    private static async Task<byte[]> ReadAllAsync(ZipArchiveEntry entry, CancellationToken ct)
    {
        await using var stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, ct).ConfigureAwait(false);
        return memory.ToArray();
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(content);
    }
}

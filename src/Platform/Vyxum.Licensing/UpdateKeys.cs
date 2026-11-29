namespace Vyxum.Licensing;

/// <summary>
/// The public keys that production builds trust for signed update packages (<c>.vxupdate</c>), as key id →
/// SubjectPublicKeyInfo (base64 DER, ECDSA P-256). These are not the license keys: a license key does not appear here and
/// an update key does not appear in <see cref="TrustedKeys"/>, so neither can sign the other's files.
/// The list is compiled in on purpose. It is empty until the release key is created (see docs/RELEASE.md); a build
/// without an update key refuses every package.
/// </summary>
public static class TrustedUpdateKeys
{
    /// <summary>The trusted public keys by key id.</summary>
    public static IReadOnlyDictionary<string, string> PublicKeys { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Add the public half of the release key here: ["vxu-2026-1"] = "<base64 SubjectPublicKeyInfo>",
        // Only public keys belong in this file. Never add a private key, here or anywhere in this repository.
    };
}

/// <summary>Looks up the public key an update manifest names in its <c>keyId</c>.</summary>
public interface IUpdateKeyRing
{
    /// <summary>Returns the SubjectPublicKeyInfo (DER) of <paramref name="keyId"/>, if the key is trusted for updates.</summary>
    bool TryGetPublicKey(string keyId, out ReadOnlyMemory<byte> subjectPublicKeyInfo);
}

/// <summary>An immutable set of ECDSA P-256 public keys trusted to sign updates.</summary>
public sealed class UpdateKeyRing : IUpdateKeyRing
{
    private readonly LicenseKeyRing _keys;

    /// <summary>Creates a ring from key id → SubjectPublicKeyInfo (DER) pairs.</summary>
    public UpdateKeyRing(IEnumerable<KeyValuePair<string, byte[]>> publicKeys) => _keys = new LicenseKeyRing(publicKeys);

    /// <summary>The keys that production builds trust (<see cref="TrustedUpdateKeys"/>).</summary>
    public static UpdateKeyRing Trusted { get; } = new(TrustedUpdateKeys.PublicKeys.Select(p => KeyValuePair.Create(p.Key, Convert.FromBase64String(p.Value))));

    /// <inheritdoc />
    public bool TryGetPublicKey(string keyId, out ReadOnlyMemory<byte> subjectPublicKeyInfo) => _keys.TryGetPublicKey(keyId, out subjectPublicKeyInfo);
}

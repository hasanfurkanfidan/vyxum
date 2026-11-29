using System.Resources;

namespace Vyxum.Platform;

/// <summary>
/// UI strings of the operator sounds (<c>Sound/Resources/Strings.resx</c> and <c>Strings.tr.resx</c>), served under
/// the <see cref="KeyPrefix"/> prefix. Validation errors of <c>/api/sound</c> are keys of this table.
/// </summary>
public static class SoundStrings
{
    /// <summary>Prefix of the sound strings in <c>GET /api/ui/strings</c>.</summary>
    public const string KeyPrefix = "sound";

    /// <summary>Resource manager of the sound strings.</summary>
    public static ResourceManager ResourceManager { get; } =
        new("Vyxum.Platform.Sound.Resources.Strings", typeof(SoundStrings).Assembly);

    /// <summary>The full UI key of <paramref name="key"/>, for example <c>sound.LevelInvalid</c>.</summary>
    internal static string Code(string key) => KeyPrefix + "." + key;
}

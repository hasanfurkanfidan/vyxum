using System.Resources;

namespace Vyxum.Platform;

/// <summary>
/// UI strings of the backup screen and the messages of the backup API (<c>Backup/Resources/Strings.resx</c> and
/// <c>Strings.tr.resx</c>), served under the <see cref="KeyPrefix"/> prefix. Error codes of <c>/api/backups</c> are keys
/// of this table (<c>backup.Invalid</c>).
/// </summary>
public static class BackupStrings
{
    /// <summary>Prefix of the backup strings in <c>GET /api/ui/strings</c>.</summary>
    public const string KeyPrefix = "backup";

    /// <summary>Resource manager of the backup strings.</summary>
    public static ResourceManager ResourceManager { get; } =
        new("Vyxum.Platform.Backup.Resources.Strings", typeof(BackupStrings).Assembly);

    /// <summary>The full UI key of <paramref name="key"/>, for example <c>backup.Invalid</c>.</summary>
    internal static string Code(string key) => KeyPrefix + "." + key;
}

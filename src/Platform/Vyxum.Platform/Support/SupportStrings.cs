using System.Resources;

namespace Vyxum.Platform;

/// <summary>
/// UI strings of the support bundle section and the messages of its API (<c>Support/Resources/Strings.resx</c> and
/// <c>Strings.tr.resx</c>), served under the <see cref="KeyPrefix"/> prefix.
/// </summary>
public static class SupportStrings
{
    /// <summary>Prefix of the support strings in <c>GET /api/ui/strings</c>.</summary>
    public const string KeyPrefix = "support";

    /// <summary>Resource manager of the support strings.</summary>
    public static ResourceManager ResourceManager { get; } =
        new("Vyxum.Platform.Support.Resources.Strings", typeof(SupportStrings).Assembly);

    /// <summary>The full UI key of <paramref name="key"/>, for example <c>support.LocalOnly</c>.</summary>
    internal static string Code(string key) => KeyPrefix + "." + key;
}

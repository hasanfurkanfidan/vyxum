using System.Resources;

namespace Vyxum.Platform;

/// <summary>
/// UI strings of the guide and practice (<c>Guide/Resources/Strings.resx</c> and <c>Strings.tr.resx</c>), served under
/// the <see cref="KeyPrefix"/> prefix. Validation errors of <c>/api/guide</c> are keys of this table.
/// </summary>
public static class GuideStrings
{
    /// <summary>Prefix of the guide strings in <c>GET /api/ui/strings</c>.</summary>
    public const string KeyPrefix = "guide";

    /// <summary>Resource manager of the guide strings.</summary>
    public static ResourceManager ResourceManager { get; } =
        new("Vyxum.Platform.Guide.Resources.Strings", typeof(GuideStrings).Assembly);

    /// <summary>The full UI key of <paramref name="key"/>, for example <c>guide.FlowInvalid</c>.</summary>
    internal static string Code(string key) => KeyPrefix + "." + key;
}

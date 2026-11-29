using System.Globalization;

namespace Vyxum.Licensing;

/// <summary>A version such as <c>1.4.0</c> or <c>1.5.0-beta.1</c>; a pre-release is older than its release.</summary>
public sealed class UpdateVersion : IComparable<UpdateVersion>
{
    private readonly int[] _numbers;
    private readonly string _pre;

    private UpdateVersion(int[] numbers, string pre, string text)
    {
        _numbers = numbers;
        _pre = pre;
        Text = text;
    }

    /// <summary>The version as written.</summary>
    public string Text { get; }

    /// <summary>Parses 1 to 4 numeric parts and an optional <c>-prerelease</c> (build metadata after <c>+</c> is ignored).</summary>
    public static bool TryParse(string? text, out UpdateVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 40)
            return false;
        var core = text.Trim();
        var plus = core.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
            core = core[..plus];
        var pre = string.Empty;
        var dash = core.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            pre = core[(dash + 1)..];
            core = core[..dash];
            if (pre.Length == 0)
                return false;
        }

        var parts = core.Split('.');
        if (parts.Length is < 1 or > 4)
            return false;
        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                return false;
        }

        version = new UpdateVersion(numbers, pre, text.Trim());
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(UpdateVersion? other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (var i = 0; i < 4; i++)
        {
            var c = _numbers[i].CompareTo(other._numbers[i]);
            if (c != 0)
                return c;
        }

        if (_pre.Length == 0 || other._pre.Length == 0)
            return _pre.Length == other._pre.Length ? 0 : _pre.Length == 0 ? 1 : -1;
        return string.CompareOrdinal(_pre, other._pre) switch { < 0 => -1, > 0 => 1, _ => 0 };
    }

    /// <inheritdoc />
    public override string ToString() => Text;
}

/// <summary>Whether an update may be applied to the installed version.</summary>
public enum UpdateEligibility
{
    /// <summary>It may.</summary>
    Allowed,

    /// <summary>The package has the installed version.</summary>
    SameVersion,

    /// <summary>The package is older than the installed version.</summary>
    Downgrade,

    /// <summary>The installed version is older than the minimum the package can update from.</summary>
    BelowMinimum,

    /// <summary>The installed version cannot be read.</summary>
    UnknownCurrentVersion,
}

/// <summary>Decides whether a verified manifest may be applied to the installed version.</summary>
public static class UpdateRules
{
    /// <summary>Checks <paramref name="manifest"/> against <paramref name="currentVersion"/>.</summary>
    public static UpdateEligibility Check(string currentVersion, UpdateManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (!UpdateVersion.TryParse(currentVersion, out var current))
            return UpdateEligibility.UnknownCurrentVersion;
        if (!UpdateVersion.TryParse(manifest.Version, out var next))
            return UpdateEligibility.Downgrade;
        var c = next.CompareTo(current);
        if (c == 0)
            return UpdateEligibility.SameVersion;
        if (c < 0)
            return UpdateEligibility.Downgrade;
        if (manifest.MinimumVersion is not null && UpdateVersion.TryParse(manifest.MinimumVersion, out var min) && current.CompareTo(min) < 0)
            return UpdateEligibility.BelowMinimum;
        return UpdateEligibility.Allowed;
    }
}

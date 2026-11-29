using System.Text.RegularExpressions;

namespace Vyxum.Platform.Abstractions;

/// <summary>The fading rule of the guide and the flow name rule, shared by every <see cref="IGuideProgress"/> implementation.</summary>
public static partial class GuideLevels
{
    /// <summary>Jobs that get the full guide before it becomes light (a constant, not a setting).</summary>
    public const int FullFor = 2;

    /// <summary>
    /// The level for a flow. Guide off in the settings, or turned off for the flow, is <see cref="GuideLevel.Off"/>; fewer than
    /// <see cref="FullFor"/> finished jobs is <see cref="GuideLevel.Full"/>; fewer than <see cref="GuideSettingsView.FadeAfter"/>
    /// is <see cref="GuideLevel.Light"/>; otherwise <see cref="GuideLevel.Off"/>.
    /// </summary>
    public static GuideLevel Compute(int completed, bool turnedOff, GuideSettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.Enabled || turnedOff)
        {
            return GuideLevel.Off;
        }

        if (completed < FullFor)
        {
            return GuideLevel.Full;
        }

        return completed < settings.FadeAfter ? GuideLevel.Light : GuideLevel.Off;
    }

    /// <summary>Whether <paramref name="flow"/> is a valid flow name: lowercase letters, digits and hyphens, 1 to 64 characters.</summary>
    public static bool IsValidFlow(string? flow) => flow is not null && FlowPattern().IsMatch(flow);

    [GeneratedRegex("^[a-z0-9-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex FlowPattern();
}

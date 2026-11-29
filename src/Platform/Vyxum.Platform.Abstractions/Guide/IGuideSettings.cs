namespace Vyxum.Platform.Abstractions;

/// <summary>The guide and practice settings of the installation, as a module sees them.</summary>
/// <param name="Enabled">False turns the guide off everywhere.</param>
/// <param name="FadeAfter">Jobs finished with the guide before it turns off for a flow (3, 5 or 10).</param>
/// <param name="StuckSeconds">Seconds on one step before the Show button draws attention; 0 is off.</param>
/// <param name="PracticeEnabled">Whether the Practice button is offered.</param>
/// <param name="PracticeScaleEnabled">Whether the practice scale is offered in practice.</param>
public sealed record GuideSettingsView(bool Enabled, int FadeAfter, int StuckSeconds, bool PracticeEnabled, bool PracticeScaleEnabled);

/// <summary>
/// The platform's guide settings, read only. A module that implements <see cref="IGuideProgress"/> itself (for example
/// to key the state by person) reads the settings here and applies <see cref="GuideLevels.Compute"/>.
/// </summary>
public interface IGuideSettings
{
    /// <summary>The stored settings, or the defaults when none are stored.</summary>
    Task<GuideSettingsView> GetAsync(CancellationToken cancellationToken = default);
}

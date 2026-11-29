using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>Settings of the guide and practice, stored as JSON under <see cref="PlatformSettingKeys.GuideSettings"/>.</summary>
/// <param name="Enabled">False turns the guide off everywhere.</param>
/// <param name="FadeAfter">Jobs finished with the guide before it turns off for a flow (3, 5 or 10).</param>
/// <param name="StuckSeconds">Seconds on one step before the Show button draws attention; 0 is off (10, 20 or 40).</param>
/// <param name="PracticeEnabled">Whether the Practice button is offered.</param>
/// <param name="PracticeScaleEnabled">Whether the practice scale is offered in practice.</param>
public sealed record GuideSettings(bool Enabled, int FadeAfter, int StuckSeconds, bool PracticeEnabled, bool PracticeScaleEnabled)
{
    /// <summary>The same settings as the read-only view modules get.</summary>
    public GuideSettingsView ToView() => new(Enabled, FadeAfter, StuckSeconds, PracticeEnabled, PracticeScaleEnabled);

    /// <summary>Jobs that get the full guide before it becomes light (a constant, not a setting).</summary>
    public const int FullFor = GuideLevels.FullFor;

    /// <summary>The allowed values of <see cref="FadeAfter"/>.</summary>
    public static IReadOnlyList<int> FadeAfterValues { get; } = [3, 5, 10];

    /// <summary>The allowed values of <see cref="StuckSeconds"/>.</summary>
    public static IReadOnlyList<int> StuckSecondsValues { get; } = [0, 10, 20, 40];

    /// <summary>The settings of a new installation.</summary>
    public static GuideSettings Default { get; } = new(true, 5, 20, true, true);
}

/// <summary>Reads and writes <see cref="GuideSettings"/> over <see cref="IPlatformSettings"/>. Scoped.</summary>
public sealed partial class GuideSettingsStore(IPlatformSettings settings, ILogger<GuideSettingsStore> logger) : IGuideSettings
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    async Task<GuideSettingsView> IGuideSettings.GetAsync(CancellationToken cancellationToken) =>
        (await GetAsync(cancellationToken)).ToView();

    /// <summary>The stored settings, or the defaults when none are stored or the stored text is unusable.</summary>
    public async Task<GuideSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        var text = await settings.GetAsync(PlatformSettingKeys.GuideSettings, cancellationToken);
        if (string.IsNullOrWhiteSpace(text))
        {
            return GuideSettings.Default;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<GuideSettings>(text, Json);
            if (stored is not null && Validate(stored).Count == 0)
            {
                return stored;
            }
        }
        catch (JsonException exception)
        {
            LogUnusable(logger, exception.Message);
        }

        return GuideSettings.Default;
    }

    /// <summary>Validates and stores <paramref name="value"/>. Returns the errors (property name to UI string keys), empty when stored.</summary>
    public async Task<IReadOnlyDictionary<string, string[]>> SetAsync(GuideSettings value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        var errors = Validate(value);
        if (errors.Count == 0)
        {
            await settings.SetAsync(PlatformSettingKeys.GuideSettings, JsonSerializer.Serialize(value, Json), cancellationToken);
        }

        return errors;
    }

    /// <summary>The validation errors of <paramref name="value"/>, keyed by the JSON property name.</summary>
    public static Dictionary<string, string[]> Validate(GuideSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!GuideSettings.FadeAfterValues.Contains(value.FadeAfter))
        {
            errors["fadeAfter"] = [GuideStrings.Code("FadeAfterInvalid")];
        }

        if (!GuideSettings.StuckSecondsValues.Contains(value.StuckSeconds))
        {
            errors["stuckSeconds"] = [GuideStrings.Code("StuckSecondsInvalid")];
        }

        return errors;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The stored guide settings are unusable and the defaults are used: {Reason}")]
    private static partial void LogUnusable(ILogger logger, string reason);
}

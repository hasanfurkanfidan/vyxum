using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>The operator sound setting of one station: whether tones play, and how loud.</summary>
/// <param name="Enabled">False keeps the station silent.</param>
/// <param name="Level">One of <see cref="StationSoundSettings.Levels"/>.</param>
public sealed record StationSoundSettings(bool Enabled, string Level)
{
    /// <summary>The allowed levels, quietest first.</summary>
    public static IReadOnlyList<string> Levels { get; } = ["low", "medium", "high"];

    /// <summary>The setting of a station that has none saved: sound on, medium level.</summary>
    public static StationSoundSettings Default { get; } = new(true, "medium");
}

/// <summary>
/// Reads and writes <see cref="StationSoundSettings"/> over <see cref="IPlatformSettings"/>: one JSON value per station under
/// <see cref="PlatformSettingKeys.SoundStationPrefix"/> plus the station id, no table of its own. Scoped.
/// </summary>
public sealed partial class StationSoundStore(IPlatformSettings settings, ILogger<StationSoundStore> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Whether <paramref name="stationId"/> follows the device id rules.</summary>
    public static bool IsValidStation(string? stationId) =>
        stationId is not null && StationPattern().IsMatch(stationId)
        && !DeviceConfigLimits.ReservedIds.Contains(stationId, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="level"/> is an allowed level.</summary>
    public static bool IsValidLevel(string? level) =>
        level is not null && StationSoundSettings.Levels.Contains(level, StringComparer.Ordinal);

    /// <summary>The stored setting of the station, or the defaults when none is stored or the stored text is unusable.</summary>
    public async Task<StationSoundSettings> GetAsync(string stationId, CancellationToken cancellationToken = default)
    {
        CheckStation(stationId);
        var text = await settings.GetAsync(PlatformSettingKeys.SoundStationPrefix + stationId, cancellationToken);
        if (string.IsNullOrWhiteSpace(text))
        {
            return StationSoundSettings.Default;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<StationSoundSettings>(text, Json);
            if (stored is not null && IsValidLevel(stored.Level))
            {
                return stored;
            }
        }
        catch (JsonException exception)
        {
            LogUnusable(logger, stationId, exception.Message);
        }

        return StationSoundSettings.Default;
    }

    /// <summary>The validation errors of a station id and a setting, keyed by the JSON property name; empty when both are valid.</summary>
    public static Dictionary<string, string[]> Validate(string? stationId, StationSoundSettings? value)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!IsValidStation(stationId))
        {
            errors["station"] = [SoundStrings.Code("StationInvalid")];
        }

        if (value is not null && !IsValidLevel(value.Level))
        {
            errors["level"] = [SoundStrings.Code("LevelInvalid")];
        }

        return errors;
    }

    /// <summary>Validates and stores the setting. Returns the errors (property name to UI string keys), empty when stored.</summary>
    public async Task<IReadOnlyDictionary<string, string[]>> SetAsync(
        string stationId, StationSoundSettings value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        var errors = Validate(stationId, value);
        if (errors.Count == 0)
        {
            await settings.SetAsync(
                PlatformSettingKeys.SoundStationPrefix + stationId, JsonSerializer.Serialize(value, Json), cancellationToken);
        }

        return errors;
    }

    private static void CheckStation(string stationId)
    {
        if (!IsValidStation(stationId))
        {
            throw new ArgumentException("The station id is not a valid device id.", nameof(stationId));
        }
    }

    [GeneratedRegex("^[a-z0-9-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex StationPattern();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The stored sound setting of station {Station} is unusable and the defaults are used: {Reason}")]
    private static partial void LogUnusable(ILogger logger, string station, string reason);
}

using System.Text.Json;
using System.Text.RegularExpressions;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>
/// The platform's <see cref="IGuideProgress"/>: one state per station and flow in <see cref="IPlatformSettings"/>
/// (key <see cref="PlatformSettingKeys.GuideStationPrefix"/> plus the station id), no table of its own. Scoped.
/// </summary>
/// <remarks>
/// Level: guide off in the settings, or turned off for the flow, is <see cref="GuideLevel.Off"/>; fewer than
/// <see cref="GuideSettings.FullFor"/> finished jobs is <see cref="GuideLevel.Full"/>; fewer than the
/// <see cref="GuideSettings.FadeAfter"/> setting is <see cref="GuideLevel.Light"/>; otherwise <see cref="GuideLevel.Off"/>.
/// </remarks>
internal sealed partial class StationGuideProgress(IPlatformSettings settings, GuideSettingsStore settingsStore, TimeProvider time)
    : IGuideProgress
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Whether <paramref name="flow"/> is a valid flow name.</summary>
    public static bool IsValidFlow(string? flow) => flow is not null && NamePattern().IsMatch(flow);

    /// <summary>Whether <paramref name="stationId"/> follows the device id rules.</summary>
    public static bool IsValidStation(string? stationId) =>
        stationId is not null && NamePattern().IsMatch(stationId)
        && !DeviceConfigLimits.ReservedIds.Contains(stationId, StringComparer.Ordinal);

    /// <summary>The level for the given state and settings.</summary>
    public static GuideLevel ComputeLevel(GuideSettings guide, int completed, bool turnedOff)
    {
        ArgumentNullException.ThrowIfNull(guide);
        if (!guide.Enabled || turnedOff)
        {
            return GuideLevel.Off;
        }

        if (completed < GuideSettings.FullFor)
        {
            return GuideLevel.Full;
        }

        return completed < guide.FadeAfter ? GuideLevel.Light : GuideLevel.Off;
    }

    public async Task<GuideProgress> GetAsync(string flow, string stationId, CancellationToken cancellationToken = default)
    {
        Check(flow, stationId);
        var state = await LoadAsync(stationId, cancellationToken);
        return await ToProgressAsync(flow, state, cancellationToken);
    }

    public async Task<GuideProgress> RecordCompletedAsync(string flow, string stationId, CancellationToken cancellationToken = default)
    {
        Check(flow, stationId);
        var state = await LoadAsync(stationId, cancellationToken);
        var current = state.Flows.GetValueOrDefault(flow) ?? new FlowState();
        current.Completed = Math.Min(current.Completed + 1, 1_000_000);
        current.UpdatedAtUtc = time.GetUtcNow().UtcDateTime;
        state.Flows[flow] = current;
        await SaveAsync(stationId, state, cancellationToken);
        return await ToProgressAsync(flow, state, cancellationToken);
    }

    public async Task<GuideProgress> TurnOffAsync(string flow, string stationId, CancellationToken cancellationToken = default)
    {
        Check(flow, stationId);
        var state = await LoadAsync(stationId, cancellationToken);
        var current = state.Flows.GetValueOrDefault(flow) ?? new FlowState();
        current.TurnedOff = true;
        current.UpdatedAtUtc = time.GetUtcNow().UtcDateTime;
        state.Flows[flow] = current;
        await SaveAsync(stationId, state, cancellationToken);
        return await ToProgressAsync(flow, state, cancellationToken);
    }

    public Task ResetAsync(string stationId, CancellationToken cancellationToken = default)
    {
        if (!IsValidStation(stationId))
        {
            throw new ArgumentException("The station id is not a valid device id.", nameof(stationId));
        }

        // No state is the same as completed 0 and not turned off for every flow.
        return settings.SetAsync(PlatformSettingKeys.GuideStationPrefix + stationId, null, cancellationToken);
    }

    private static void Check(string flow, string stationId)
    {
        if (!IsValidFlow(flow))
        {
            throw new ArgumentException("The flow must be lowercase letters, digits and hyphens (at most 64 characters).", nameof(flow));
        }

        if (!IsValidStation(stationId))
        {
            throw new ArgumentException("The station id is not a valid device id.", nameof(stationId));
        }
    }

    private async Task<GuideProgress> ToProgressAsync(string flow, StationState state, CancellationToken cancellationToken)
    {
        var guide = await settingsStore.GetAsync(cancellationToken);
        var current = state.Flows.GetValueOrDefault(flow);
        var completed = current?.Completed ?? 0;
        return new GuideProgress(flow, ComputeLevel(guide, completed, current?.TurnedOff ?? false), completed);
    }

    private async Task<StationState> LoadAsync(string stationId, CancellationToken cancellationToken)
    {
        var text = await settings.GetAsync(PlatformSettingKeys.GuideStationPrefix + stationId, cancellationToken);
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                if (JsonSerializer.Deserialize<StationState>(text, Json) is { Flows: not null } state)
                {
                    return state;
                }
            }
            catch (JsonException)
            {
                // Unusable text counts as no progress; the next write replaces it.
            }
        }

        return new StationState();
    }

    private Task SaveAsync(string stationId, StationState state, CancellationToken cancellationToken) =>
        settings.SetAsync(PlatformSettingKeys.GuideStationPrefix + stationId, JsonSerializer.Serialize(state, Json), cancellationToken);

    [GeneratedRegex("^[a-z0-9-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    private sealed class StationState
    {
        public Dictionary<string, FlowState> Flows { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class FlowState
    {
        public int Completed { get; set; }

        public bool TurnedOff { get; set; }

        public DateTime UpdatedAtUtc { get; set; }
    }
}

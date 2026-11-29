namespace Vyxum.Platform.Abstractions;

/// <summary>How much of the on-screen guide a screen shows for one flow.</summary>
public enum GuideLevel
{
    /// <summary>Full help: a ring and a bubble with the next step.</summary>
    Full,

    /// <summary>Light help: only a dashed ring and the step number.</summary>
    Light,

    /// <summary>No help, unless the person presses the Show button.</summary>
    Off,
}

/// <summary>The guide state of one flow, for the station or person the question was asked about.</summary>
/// <param name="Flow">The flow, a lowercase kebab-case name such as <c>weighing</c>.</param>
/// <param name="Level">What the screen shows now.</param>
/// <param name="Completed">How many jobs of this flow were finished with the guide on.</param>
public sealed record GuideProgress(string Flow, GuideLevel Level, int Completed);

/// <summary>
/// Keeps how far the guide has faded for a flow, and tells screens which level to show. The settings that decide the
/// fading (how many jobs before it turns off) belong to the platform and are applied by the implementation.
/// </summary>
/// <remarks>
/// The platform's default keys the state by station (the device id, decision V-49), because without a users module nobody is
/// known. A users module may register its own implementation to key the state by person; it receives the station id
/// anyway. A flow is a lowercase kebab-case name (<c>[a-z0-9-]{1,64}</c>); a station id follows the device id rules.
/// </remarks>
public interface IGuideProgress
{
    /// <summary>The guide state of <paramref name="flow"/> at <paramref name="stationId"/>.</summary>
    /// <exception cref="ArgumentException">The flow or the station id is not valid.</exception>
    Task<GuideProgress> GetAsync(string flow, string stationId, CancellationToken cancellationToken = default);

    /// <summary>Counts one job finished with the guide on, and returns the state after it.</summary>
    /// <exception cref="ArgumentException">The flow or the station id is not valid.</exception>
    Task<GuideProgress> RecordCompletedAsync(string flow, string stationId, CancellationToken cancellationToken = default);

    /// <summary>Turns the guide off for the flow, because the person asked for it, and returns the state after it.</summary>
    /// <exception cref="ArgumentException">The flow or the station id is not valid.</exception>
    Task<GuideProgress> TurnOffAsync(string flow, string stationId, CancellationToken cancellationToken = default);

    /// <summary>Turns the guide back on for every flow at <paramref name="stationId"/>, as for a new operator.</summary>
    /// <exception cref="ArgumentException">The station id is not valid.</exception>
    Task ResetAsync(string stationId, CancellationToken cancellationToken = default);
}

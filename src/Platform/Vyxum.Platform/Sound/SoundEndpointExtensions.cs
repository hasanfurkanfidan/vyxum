using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>Maps the operator sound endpoints.</summary>
public static class SoundEndpointExtensions
{
    /// <summary>Path of the sound endpoints.</summary>
    public const string SoundPath = "/api/sound";

    /// <summary>The permission needed to change the sound setting of a station (the same as for the guide settings).</summary>
    public static Permission ManagePermission => GuideEndpointExtensions.ManagePermission;

    /// <summary>
    /// Maps the sound API under <see cref="SoundPath"/> (free, no module needed). JSON is camelCase.
    /// <list type="bullet">
    /// <item><c>GET ?station={deviceId}</c> returns <c>{ station, enabled, level }</c>; level is <c>low</c>, <c>medium</c> or
    /// <c>high</c>. A station with nothing saved gets <see cref="StationSoundSettings.Default"/>. Open to everyone, so the weighing screen can read it.</item>
    /// <item><c>PUT</c> takes <c>{ station, enabled, level }</c> and returns it. An invalid station or level is a 400 validation
    /// problem (<c>sound.StationInvalid</c>, <c>sound.LevelInvalid</c>). Needs <see cref="ManagePermission"/>
    /// (403 <c>{ code: "sound.NotAllowed" }</c>). The write needs the same-origin header or a JSON body.</item>
    /// </list>
    /// The sound setting is not business data: license read-only mode applies only to module endpoints, so it never blocks these.
    /// </summary>
    public static IEndpointRouteBuilder MapVyxumSound(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(SoundPath);

        group.MapGet("", async (string? station, StationSoundStore store, CancellationToken ct) =>
            StationSoundStore.Validate(station, null) is { Count: > 0 } errors
                ? Results.ValidationProblem(errors)
                : Reply(station!, await store.GetAsync(station!, ct)));

        group.MapPut("", async (HttpContext context, StationSoundStore store, IAuthorization authorization, CancellationToken ct) =>
        {
            if (!authorization.IsAllowed(ManagePermission))
            {
                return Results.Json(new { code = SoundStrings.Code("NotAllowed") }, statusCode: StatusCodes.Status403Forbidden);
            }

            var input = await ReadBodyAsync(context, ct);
            if (input is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["body"] = [SoundStrings.Code("BodyRequired")] });
            }

            var value = new StationSoundSettings(input.Enabled ?? StationSoundSettings.Default.Enabled, input.Level ?? StationSoundSettings.Default.Level);
            var errors = await StoreAsync(store, input.Station, value, ct);
            return errors.Count > 0
                ? Results.ValidationProblem(errors.ToDictionary(e => e.Key, e => e.Value))
                : Reply(input.Station!, value);
        }).RequireSameOriginRequest();

        return endpoints;
    }

    private static async Task<IReadOnlyDictionary<string, string[]>> StoreAsync(
        StationSoundStore store, string? station, StationSoundSettings value, CancellationToken ct) =>
        StationSoundStore.IsValidStation(station)
            ? await store.SetAsync(station!, value, ct)
            : StationSoundStore.Validate(station, value);

    // The body is read here, after the same-origin check, so that a foreign form post is refused with 403 before any binding.
    private static async Task<SoundInput?> ReadBodyAsync(HttpContext context, CancellationToken ct)
    {
        try
        {
            return await context.Request.ReadFromJsonAsync<SoundInput>(DeviceEndpointExtensions.JsonOptions, ct);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // Not a JSON content type.
            return null;
        }
    }

    private static IResult Reply(string station, StationSoundSettings value) =>
        Results.Json(new SoundResponse(station, value.Enabled, value.Level), DeviceEndpointExtensions.JsonOptions);

    internal sealed record SoundInput(string? Station, bool? Enabled, string? Level);

    internal sealed record SoundResponse(string Station, bool Enabled, string Level);
}

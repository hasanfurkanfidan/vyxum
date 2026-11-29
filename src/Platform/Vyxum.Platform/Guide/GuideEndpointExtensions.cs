using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>Maps the guide endpoints.</summary>
public static class GuideEndpointExtensions
{
    /// <summary>Path of the guide endpoints.</summary>
    public const string GuidePath = "/api/guide";

    /// <summary>The permission needed to change the guide settings and to turn the guide back on for a station.</summary>
    public static Permission ManagePermission { get; } = new("devices.manage");

    /// <summary>
    /// Maps the guide API under <see cref="GuidePath"/> (free, no module needed). JSON is camelCase.
    /// <list type="bullet">
    /// <item><c>GET /settings</c> returns <c>{ enabled, fadeAfter, stuckSeconds, practiceEnabled, practiceScaleEnabled }</c>.</item>
    /// <item><c>PUT /settings</c> takes the same body and returns it; an unallowed value is a 400 validation problem whose messages are
    /// <c>guide.*</c> UI string keys. Needs <see cref="ManagePermission"/> (403 <c>{ code: "guide.NotAllowed" }</c>).</item>
    /// <item><c>GET /{flow}?station={deviceId}</c> returns <c>{ flow, level: "full"|"light"|"off", completed, stuckSeconds,
    /// practiceEnabled, practiceScaleEnabled }</c>.</item>
    /// <item><c>POST /{flow}/completed</c> and <c>POST /{flow}/turn-off</c> take <c>{ station }</c> and return the same body as the GET.</item>
    /// <item><c>POST /reset</c> takes <c>{ station }</c>, turns the guide back on for every flow of the station and answers 204.
    /// Needs <see cref="ManagePermission"/>.</item>
    /// </list>
    /// An invalid flow or station is a 400 validation problem (<c>guide.FlowInvalid</c>, <c>guide.StationInvalid</c>).
    /// Writes need the same-origin header or a JSON body. The guide state is not business data: license read-only mode
    /// applies only to module endpoints, so it never blocks these.
    /// </summary>
    public static IEndpointRouteBuilder MapVyxumGuide(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GuidePath);

        group.MapGet("/settings", async (GuideSettingsStore store, CancellationToken ct) =>
            Results.Json(await store.GetAsync(ct), DeviceEndpointExtensions.JsonOptions));

        group.MapPut("/settings", async (HttpContext context, GuideSettingsStore store, IAuthorization authorization, CancellationToken ct) =>
        {
            if (!authorization.IsAllowed(ManagePermission))
            {
                return NotAllowed();
            }

            var input = await ReadBodyAsync<GuideSettings>(context, ct);
            if (input is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["body"] = [GuideStrings.Code("BodyRequired")] });
            }

            var errors = await store.SetAsync(input, ct);
            return errors.Count > 0
                ? Results.ValidationProblem(errors.ToDictionary(e => e.Key, e => e.Value))
                : Results.Json(input, DeviceEndpointExtensions.JsonOptions);
        }).RequireSameOriginRequest();

        group.MapPost("/reset", async (HttpContext context, IGuideProgress progress, IAuthorization authorization, CancellationToken ct) =>
        {
            if (!authorization.IsAllowed(ManagePermission))
            {
                return NotAllowed();
            }

            var input = await ReadBodyAsync<StationInput>(context, ct);

            if (Invalid(null, input?.Station) is { } problem)
            {
                return problem;
            }

            await progress.ResetAsync(input!.Station!, ct);
            return Results.NoContent();
        }).RequireSameOriginRequest();

        group.MapGet("/{flow}", async (string flow, string? station, IGuideProgress progress, GuideSettingsStore store, CancellationToken ct) =>
            Invalid(flow, station) is { } problem
                ? problem
                : await ReplyAsync(await progress.GetAsync(flow, station!, ct), store, ct));

        group.MapPost("/{flow}/completed", async (string flow, HttpContext context, IGuideProgress progress, GuideSettingsStore store, CancellationToken ct) =>
        {
            var input = await ReadBodyAsync<StationInput>(context, ct);
            return Invalid(flow, input?.Station) is { } problem
                ? problem
                : await ReplyAsync(await progress.RecordCompletedAsync(flow, input!.Station!, ct), store, ct);
        }).RequireSameOriginRequest();

        group.MapPost("/{flow}/turn-off", async (string flow, HttpContext context, IGuideProgress progress, GuideSettingsStore store, CancellationToken ct) =>
        {
            var input = await ReadBodyAsync<StationInput>(context, ct);
            return Invalid(flow, input?.Station) is { } problem
                ? problem
                : await ReplyAsync(await progress.TurnOffAsync(flow, input!.Station!, ct), store, ct);
        }).RequireSameOriginRequest();

        return endpoints;
    }

    // The body is read here, after the same-origin check, so that a foreign form post is refused with 403 before any binding.
    private static async Task<T?> ReadBodyAsync<T>(HttpContext context, CancellationToken ct)
        where T : class
    {
        try
        {
            return await context.Request.ReadFromJsonAsync<T>(DeviceEndpointExtensions.JsonOptions, ct);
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

    private static IResult NotAllowed() =>
        Results.Json(new { code = GuideStrings.Code("NotAllowed") }, statusCode: StatusCodes.Status403Forbidden);

    private static IResult? Invalid(string? flow, string? station)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (flow is not null && !StationGuideProgress.IsValidFlow(flow))
        {
            errors["flow"] = [GuideStrings.Code("FlowInvalid")];
        }

        if (!StationGuideProgress.IsValidStation(station))
        {
            errors["station"] = [GuideStrings.Code("StationInvalid")];
        }

        return errors.Count > 0 ? Results.ValidationProblem(errors) : null;
    }

    private static async Task<IResult> ReplyAsync(GuideProgress progress, GuideSettingsStore store, CancellationToken ct)
    {
        var settings = await store.GetAsync(ct);
        return Results.Json(
            new GuideResponse(progress.Flow, progress.Level.ToString().ToLowerInvariant(), progress.Completed, settings.StuckSeconds, settings.PracticeEnabled, settings.PracticeScaleEnabled),
            DeviceEndpointExtensions.JsonOptions);
    }

    internal sealed record StationInput(string? Station);

    internal sealed record GuideResponse(
        string Flow, string Level, int Completed, int StuckSeconds, bool PracticeEnabled, bool PracticeScaleEnabled);
}

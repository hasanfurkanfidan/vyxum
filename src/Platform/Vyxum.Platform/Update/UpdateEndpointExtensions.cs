using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>Maps the update API under <c>/api/update</c>. Problem codes are <c>update.*</c> UI keys.</summary>
/// <remarks>
/// <c>GET</c> is open to every caller. Uploading, discarding and installing are accepted only from this computer (403
/// <c>update.LocalOnly</c>), only when <see cref="InstallPermission"/> is allowed (403 <c>update.NotAllowed</c>; without
/// a users module everything is allowed, decision V-03) and need the same-origin header. Installing also needs
/// <c>{ "confirm": true }</c>. The package is the raw request body (at most the configured limit, 300 MB by default).
/// </remarks>
public static partial class UpdateEndpointExtensions
{
    /// <summary>Path of the update API.</summary>
    public const string UpdatePath = "/api/update";

    /// <summary>The permission that allows uploading and installing updates when a users module is installed.</summary>
    public static Permission InstallPermission { get; } = new("update.install");

    /// <summary>Maps the update endpoints.</summary>
    public static IEndpointRouteBuilder MapVyxumUpdate(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(UpdatePath, (UpdateService service) => Results.Json(service.GetStatus(), DeviceEndpointExtensions.JsonOptions));
        endpoints.MapPost(UpdatePath + "/package", UploadAsync).RequireSameOriginRequest();
        endpoints.MapDelete(UpdatePath + "/package", DiscardAsync).RequireSameOriginRequest();
        endpoints.MapPost(UpdatePath + "/install", InstallAsync).RequireSameOriginRequest();
        return endpoints;
    }

    private static async Task<IResult> UploadAsync(HttpContext context, UpdateService service, IAuthorization authorization, ILoggerFactory loggers)
    {
        if (Guard(context, authorization) is { } rejected)
        {
            return rejected;
        }

        if (context.Request.ContentLength > service.MaxPackageBytes)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, "The update file is larger than the limit.", UpdateStrings.Code("TooLarge"));
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = service.MaxPackageBytes;
        }

        try
        {
            var staged = await service.StageAsync(context.Request.Body, context.RequestAborted);
            return Results.Json(staged, DeviceEndpointExtensions.JsonOptions);
        }
        catch (UpdateException exception)
        {
            LogRefused(loggers.CreateLogger("Vyxum.Platform.Update"), exception.Key);
            return Problem(exception.Key == "TooLarge" ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status422UnprocessableEntity, exception.Message, exception.Code);
        }
        catch (BadHttpRequestException)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, "The update file is larger than the limit.", UpdateStrings.Code("TooLarge"));
        }
    }

    private static async Task<IResult> DiscardAsync(HttpContext context, UpdateService service, IAuthorization authorization)
    {
        if (Guard(context, authorization) is { } rejected)
        {
            return rejected;
        }

        await service.DiscardAsync(context.RequestAborted);
        return Results.NoContent();
    }

    private static async Task<IResult> InstallAsync(HttpContext context, UpdateService service, IAuthorization authorization, ILoggerFactory loggers)
    {
        if (Guard(context, authorization) is { } rejected)
        {
            return rejected;
        }

        InstallInput? input;
        try
        {
            input = await context.Request.ReadFromJsonAsync<InstallInput>(DeviceEndpointExtensions.JsonOptions, context.RequestAborted);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            input = null;
        }

        if (input?.Confirm != true)
        {
            return Problem(StatusCodes.Status400BadRequest, "The update must be confirmed.", UpdateStrings.Code("ConfirmationRequired"));
        }

        try
        {
            // Not tied to the request: a closed browser tab must not stop an update half way.
            var last = await service.InstallAsync(CancellationToken.None);
            return Results.Json(last, DeviceEndpointExtensions.JsonOptions, statusCode: StatusCodes.Status202Accepted);
        }
        catch (UpdateException exception)
        {
            LogRefused(loggers.CreateLogger("Vyxum.Platform.Update"), exception.Key);
            var status = exception.Key is "NothingStaged" ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity;
            return Problem(status, exception.Message, exception.Code);
        }
    }

    private static IResult? Guard(HttpContext context, IAuthorization authorization)
    {
        if (!AgentConnectionGate.IsLocal(context.Connection.RemoteIpAddress))
        {
            return Problem(StatusCodes.Status403Forbidden, "Updates can only be installed on this computer.", UpdateStrings.Code("LocalOnly"));
        }

        return authorization.IsAllowed(InstallPermission)
            ? null
            : Problem(StatusCodes.Status403Forbidden, "Not allowed to install updates.", UpdateStrings.Code("NotAllowed"));
    }

    private static IResult Problem(int status, string title, string code) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });

    [LoggerMessage(Level = LogLevel.Warning, Message = "An update step was refused: {Reason}.")]
    private static partial void LogRefused(ILogger logger, string reason);

    internal sealed record InstallInput(bool? Confirm);
}

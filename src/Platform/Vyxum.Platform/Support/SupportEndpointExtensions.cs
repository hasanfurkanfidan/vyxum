using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>Maps the support bundle API under <c>/api/support</c>. Problem codes are <c>support.*</c> UI keys.</summary>
/// <remarks>
/// <para><c>GET /api/support</c> tells whether this caller may make a bundle (<c>canCreate</c>), so the screen can show a note instead of the button.</para>
/// <para>
/// <c>POST /api/support/bundle</c> streams a zip. The bundle exposes paths and settings, so, like backups, it is accepted only
/// from this computer (403 <c>support.LocalOnly</c>), only when <see cref="BundlePermission"/> is allowed (403
/// <c>support.NotAllowed</c>; everything is allowed without a users module, decision V-03), and with the same-origin
/// header (<see cref="SameOriginRequestFilter"/>). Nothing is written to disk.
/// </para>
/// </remarks>
public static partial class SupportEndpointExtensions
{
    /// <summary>Path of the status endpoint.</summary>
    public const string SupportPath = "/api/support";

    /// <summary>Path of the bundle download.</summary>
    public const string BundlePath = "/api/support/bundle";

    /// <summary>The permission that allows making a bundle when a users module is installed.</summary>
    public static Permission BundlePermission { get; } = new("support.bundle");

    /// <summary>Maps the support endpoints.</summary>
    public static IEndpointRouteBuilder MapVyxumSupport(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(SupportPath, (HttpContext context, IAuthorization authorization) =>
            Results.Json(new { canCreate = Guard(context, authorization) is null }, DeviceEndpointExtensions.JsonOptions));
        endpoints.MapPost(BundlePath, CreateAsync).RequireSameOriginRequest();
        return endpoints;
    }

    private static async Task CreateAsync(HttpContext context, SupportBundleBuilder builder, IAuthorization authorization, ILoggerFactory loggers)
    {
        if (Guard(context, authorization) is { } rejected)
        {
            await rejected.ExecuteAsync(context);
            return;
        }

        var logger = loggers.CreateLogger("Vyxum.Platform.Support");
        var fileName = builder.FileName();
        context.Response.ContentType = "application/zip";
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
        context.Response.Headers.CacheControl = "no-store";
        // The zip writer finishes entries with small synchronous writes; this response is the only place that needs them.
        if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpBodyControlFeature>() is { } body)
        {
            body.AllowSynchronousIO = true;
        }

        LogBundleCreated(logger, fileName);
        await builder.WriteAsync(context.Response.Body, context.RequestAborted);
    }

    private static IResult? Guard(HttpContext context, IAuthorization authorization)
    {
        if (!AgentConnectionGate.IsLocal(context.Connection.RemoteIpAddress))
        {
            return Problem(StatusCodes.Status403Forbidden, "The support bundle can only be made on this computer.", SupportStrings.Code("LocalOnly"));
        }

        return authorization.IsAllowed(BundlePermission)
            ? null
            : Problem(StatusCodes.Status403Forbidden, "Not allowed to make a support bundle.", SupportStrings.Code("NotAllowed"));
    }

    private static IResult Problem(int status, string title, string code) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });

    [LoggerMessage(Level = LogLevel.Warning, Message = "A support bundle was created ({FileName}).")]
    private static partial void LogBundleCreated(ILogger logger, string fileName);
}

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>Maps the backup API under <c>/api/backups</c>. JSON is camelCase; problem codes are <c>backup.*</c> UI keys.</summary>
/// <remarks>
/// <para>
/// <c>GET /api/backups</c> is open to every caller (the screen shows the list on every station); the folder is shown only to
/// this computer. <c>POST /api/backups</c> (back up now) and <c>POST /api/backups/{id}/restore</c> change or replace data,
/// so they are accepted only from this computer (403 <c>backup.LocalOnly</c>), like the setup and agent endpoints, and
/// only when <see cref="ManagePermission"/> is allowed (403 <c>backup.NotAllowed</c>; without a users module everything
/// is allowed, decision V-03). Back up now is gated too: anyone could otherwise rotate the good backups out by repeating it.
/// Both need the same-origin header (<see cref="SameOriginRequestFilter"/>).
/// </para>
/// <para>
/// A restore names the backup by its id (a file name from the list, never a path) and must carry
/// <c>{ "confirm": true }</c>; without it the answer is 400 <c>backup.ConfirmationRequired</c> and nothing changes.
/// </para>
/// </remarks>
public static partial class BackupEndpointExtensions
{
    /// <summary>Path of the backup list.</summary>
    public const string BackupsPath = "/api/backups";

    /// <summary>The permission that allows taking and restoring backups when a users module is installed.</summary>
    public static Permission ManagePermission { get; } = new("backup.manage");

    /// <summary>Maps the backup endpoints.</summary>
    public static IEndpointRouteBuilder MapVyxumBackups(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(BackupsPath, GetAsync);
        endpoints.MapPost(BackupsPath, CreateAsync).RequireSameOriginRequest();
        endpoints.MapPost(BackupsPath + "/{id}/restore", RestoreAsync).RequireSameOriginRequest();
        return endpoints;
    }

    private static IResult GetAsync(
        HttpContext context, DatabaseBackups backups, DatabaseSettings database, IOptionsMonitor<BackupOptions> options, IAuthorization authorization)
    {
        var local = AgentConnectionGate.IsLocal(context.Connection.RemoteIpAddress);
        var current = options.CurrentValue;
        var last = backups.LastNightly();
        var response = new BackupList(
            CanManage: local && authorization.IsAllowed(ManagePermission),
            Provider: database.Provider,
            Directory: local ? backups.Directory : null,
            SqlServerDirectory: database.Provider == DatabaseProvider.SqlServer && local ? current.SqlServerDirectory : null,
            Nightly: new NightlySettings(current.NightlyEnabled, current.GetNightlyTime().ToString("HH':'mm", System.Globalization.CultureInfo.InvariantCulture), current.GetKeepCount()),
            LastNightly: last is null ? null : new NightlyResult(last.AtUtc, last.Succeeded, last.ErrorCode),
            Backups: [.. backups.List().Select(ToItem)]);
        return Json(response);
    }

    private static async Task<IResult> CreateAsync(
        HttpContext context, DatabaseBackups backups, IAuthorization authorization, ILoggerFactory loggers)
    {
        if (Guard(context, authorization) is { } rejected)
        {
            return rejected;
        }

        var logger = loggers.CreateLogger("Vyxum.Platform.Backup");
        try
        {
            var backup = await backups.CreateBackupAsync(DatabaseBackups.ManualReason, [], context.RequestAborted);
            return backup is null
                ? Problem(StatusCodes.Status409Conflict, "There is no database to back up yet.", BackupStrings.Code("NothingToBackUp"))
                : Json(ToItem(backup));
        }
        catch (BackupException exception)
        {
            LogBackupFailed(logger, exception);
            return Problem(StatusCodes.Status422UnprocessableEntity, exception.Message, exception.Code);
        }
    }

    private static async Task<IResult> RestoreAsync(
        string id, HttpContext context, DatabaseBackups backups, IAuthorization authorization, ILoggerFactory loggers)
    {
        if (Guard(context, authorization) is { } rejected)
        {
            return rejected;
        }

        var input = await ReadBodyAsync(context);
        if (input?.Confirm != true)
        {
            return Problem(StatusCodes.Status400BadRequest, "The restore must be confirmed.", BackupStrings.Code("ConfirmationRequired"));
        }

        var logger = loggers.CreateLogger("Vyxum.Platform.Backup");
        try
        {
            // Not tied to the request: a closed browser tab must not leave a restore half done.
            var backup = await backups.RestoreAsync(id, CancellationToken.None);
            return Json(ToItem(backup));
        }
        catch (BackupException exception)
        {
            LogRestoreFailed(logger, id, exception);
            var status = exception.Key == "NotFound" ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity;
            return Problem(status, exception.Message, exception.Code);
        }
    }

    /// <summary>Rejects callers other than this computer (403) and people without the permission (403).</summary>
    private static IResult? Guard(HttpContext context, IAuthorization authorization)
    {
        if (!AgentConnectionGate.IsLocal(context.Connection.RemoteIpAddress))
        {
            return Problem(StatusCodes.Status403Forbidden, "Backups can only be taken and restored on this computer.", BackupStrings.Code("LocalOnly"));
        }

        return authorization.IsAllowed(ManagePermission)
            ? null
            : Problem(StatusCodes.Status403Forbidden, "Not allowed to manage backups.", BackupStrings.Code("NotAllowed"));
    }

    // Read after the same-origin check (a foreign form post is refused before any binding); a missing or unreadable body is "not confirmed".
    private static async Task<RestoreInput?> ReadBodyAsync(HttpContext context)
    {
        try
        {
            return await context.Request.ReadFromJsonAsync<RestoreInput>(DeviceEndpointExtensions.JsonOptions, context.RequestAborted);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static BackupItem ToItem(BackupInfo backup) => new(backup.Id, backup.CreatedAtUtc, backup.Reason, backup.SizeBytes);

    private static IResult Problem(int status, string title, string code) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });

    private static IResult Json<T>(T value) => Results.Json(value, DeviceEndpointExtensions.JsonOptions);

    [LoggerMessage(Level = LogLevel.Error, Message = "Backing up the database failed.")]
    private static partial void LogBackupFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Restoring backup {Id} was refused or failed.")]
    private static partial void LogRestoreFailed(ILogger logger, string id, Exception exception);

    internal sealed record RestoreInput(bool? Confirm);

    internal sealed record BackupItem(string Id, DateTime CreatedAt, string Reason, long SizeBytes);

    internal sealed record NightlySettings(bool Enabled, string Time, int KeepCount);

    internal sealed record NightlyResult(DateTime At, bool Succeeded, string? ErrorCode);

    internal sealed record BackupList(
        bool CanManage,
        DatabaseProvider Provider,
        string? Directory,
        string? SqlServerDirectory,
        NightlySettings Nightly,
        NightlyResult? LastNightly,
        IReadOnlyList<BackupItem> Backups);
}

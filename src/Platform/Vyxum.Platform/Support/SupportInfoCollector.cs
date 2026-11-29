using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>
/// Gathers the facts of <c>info.json</c> and <c>info.txt</c>. Only facts about the installation: no weighing records, no
/// product lists, no license signature or raw license file, no connection-string credentials.
/// </summary>
internal sealed class SupportInfoCollector(
    IServiceScopeFactory scopes,
    TimeProvider time,
    DatabaseSettings database,
    SetupState state,
    ModuleCatalog catalog,
    LicenseManager licenses,
    LiveWeightStore live,
    DatabaseBackups backups,
    RecentLogBuffer recentLog)
{
    public async Task<JsonObject> CollectAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var local = time.GetLocalNow();
        var info = new JsonObject
        {
            ["bundle"] = new JsonObject
            {
                ["madeAtUtc"] = now.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                ["madeAtLocal"] = local.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                ["timeZone"] = time.LocalTimeZone.Id,
            },
            ["product"] = new JsonObject { ["version"] = state.Version, ["build"] = BuildVersion() },
            ["system"] = new JsonObject
            {
                ["operatingSystem"] = RuntimeInformation.OSDescription,
                ["osArchitecture"] = RuntimeInformation.OSArchitecture.ToString(),
                ["dotNetRuntime"] = RuntimeInformation.FrameworkDescription,
                ["processArchitecture"] = RuntimeInformation.ProcessArchitecture.ToString(),
                ["machineName"] = Environment.MachineName,
                ["processorCount"] = Environment.ProcessorCount,
            },
            ["dataDirectory"] = state.DataDirectory,
            ["database"] = DatabaseInfo(),
            ["license"] = LicenseInfo(),
            ["modules"] = new JsonArray([.. catalog.Modules.Select(ModuleInfo)]),
        };

        await using var scope = scopes.CreateAsyncScope();
        info["devices"] = await DevicesAsync(scope.ServiceProvider, cancellationToken);
        info["agents"] = Agents();
        info["backups"] = BackupInfo();
        info["queues"] = await QueuesAsync(scope.ServiceProvider, cancellationToken);
        info["recentLog"] = new JsonObject { ["warningAndErrorEntriesKept"] = recentLog.Snapshot().Count, ["capacity"] = RecentLogBuffer.Capacity };
        return info;
    }

    private static string BuildVersion() =>
        (Assembly.GetEntryAssembly() ?? typeof(SetupState).Assembly).GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";

    private JsonObject DatabaseInfo()
    {
        var result = new JsonObject { ["provider"] = database.Provider.ToString() };
        if (database.Provider == DatabaseProvider.Sqlite)
        {
            var file = new SqliteConnectionStringBuilder(database.ConnectionString).DataSource;
            result["file"] = file;
            var info = string.IsNullOrEmpty(file) ? null : new FileInfo(file);
            result["fileSizeBytes"] = info is { Exists: true } ? info.Length : null;
        }
        else
        {
            // Only where the database is: never the user name or the password.
            var builder = new SqlConnectionStringBuilder(database.ConnectionString);
            result["server"] = builder.DataSource;
            result["database"] = builder.InitialCatalog;
        }

        return result;
    }

    private JsonObject LicenseInfo()
    {
        var snapshot = licenses.GetSnapshot();
        var result = new JsonObject { ["state"] = snapshot.Status.ToString() };
        if (snapshot.License is { } license)
        {
            result["licensee"] = license.Payload.Licensee.Name;
            result["validUntil"] = license.Payload.ValidUntil?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            result["modules"] = new JsonArray([.. license.Payload.Modules.Select(m => (JsonNode?)JsonValue.Create(m))]);
        }

        return result;
    }

    private JsonNode ModuleInfo(ModuleDescriptor module) => new JsonObject
    {
        ["id"] = module.Manifest.Id,
        ["version"] = module.Manifest.Version.ToString(),
        ["requiresLicense"] = module.Manifest.RequiresLicense,
        ["licenseState"] = licenses.GetSnapshot().GetModuleStatus(module.Manifest.Id).ToString(),
    };

    private async Task<JsonArray> DevicesAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var configs = await services.GetRequiredService<PlatformDbContext>().Set<DeviceConfig>().AsNoTracking().OrderBy(d => d.Id).ToListAsync(cancellationToken);
        var liveById = live.GetDevices().ToDictionary(d => d.DeviceId, StringComparer.Ordinal);
        var result = new JsonArray();
        foreach (var config in configs)
        {
            liveById.TryGetValue(config.Id, out var device);
            result.Add(Device(config.Id, config.Name, config.IsEnabled, config.ProtocolJson, config.TransportJson, config.AgentName, device));
            liveById.Remove(config.Id);
        }

        // Devices an agent serves that have no settings on the server.
        foreach (var device in liveById.Values.OrderBy(d => d.DeviceId, StringComparer.Ordinal))
        {
            result.Add(Device(device.DeviceId, device.Name, null, null, null, null, device));
        }

        return result;
    }

    private static JsonObject Device(string id, string? name, bool? enabled, string? protocolJson, string? transportJson, string? agent, LiveDevice? live) => new()
    {
        ["id"] = id,
        ["name"] = name,
        ["enabled"] = enabled,
        ["protocol"] = Parse(protocolJson),
        ["transport"] = Parse(transportJson),
        ["agent"] = live?.AgentName ?? agent,
        ["connection"] = live?.State.ToString() ?? "NotReported",
        ["lastError"] = live?.LastError,
        ["lastSeenUtc"] = live?.LastSeen.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
    };

    private static JsonNode? Parse(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private JsonArray Agents()
    {
        var devices = live.GetDevices();
        return new JsonArray([.. live.GetAgents()
            .GroupBy(a => a.AgentName, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (JsonNode)new JsonObject
            {
                ["name"] = g.Key,
                ["connections"] = g.Count(),
                ["devices"] = devices.Count(d => d.AgentName == g.Key),
            })]);
    }

    private JsonObject BackupInfo()
    {
        var list = backups.List();
        var latest = list.FirstOrDefault();
        var nightly = backups.LastNightly();
        return new JsonObject
        {
            ["count"] = list.Count,
            ["last"] = latest is null ? null : new JsonObject
            {
                ["atUtc"] = latest.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                ["reason"] = latest.Reason,
                ["sizeBytes"] = latest.SizeBytes,
            },
            ["lastNightly"] = nightly is null ? null : new JsonObject
            {
                ["atUtc"] = nightly.AtUtc.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                ["succeeded"] = nightly.Succeeded,
                ["error"] = nightly.ErrorCode,
            },
        };
    }

    private async Task<JsonArray> QueuesAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var result = new JsonArray();
        foreach (var module in catalog.Modules.Where(m => m.DbContextType is not null))
        {
            var entry = new JsonObject { ["module"] = module.Manifest.Id };
            try
            {
                var db = (ModuleDbContext)services.GetRequiredService(module.DbContextType!);
                var pending = db.OutboxMessages.AsNoTracking().Where(m => m.ProcessedAt == null);
                entry["outboxPending"] = await pending.CountAsync(cancellationToken);
                entry["outboxFailing"] = await pending.CountAsync(m => m.Attempts > 0, cancellationToken);
                var oldest = await pending.OrderBy(m => m.OccurredAt).Select(m => (DateTime?)m.OccurredAt).FirstOrDefaultAsync(cancellationToken);
                entry["oldestPendingAgeSeconds"] = oldest is null ? null : (long)Math.Max(0, (now - oldest.Value).TotalSeconds);
                entry["inboxProcessed"] = await db.InboxMessages.AsNoTracking().CountAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is DbException or InvalidOperationException)
            {
                entry["error"] = exception.GetType().Name;
            }

            result.Add(entry);
        }

        return result;
    }
}

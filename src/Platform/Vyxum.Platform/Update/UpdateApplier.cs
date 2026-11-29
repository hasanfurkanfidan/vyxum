using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Vyxum.Licensing;

namespace Vyxum.Platform;

/// <summary>Starts a process that must outlive the caller.</summary>
public interface IUpdateProcessStarter
{
    /// <summary>Starts <paramref name="executable"/> with <paramref name="arguments"/> and does not wait for it.</summary>
    void StartDetached(string executable, string arguments);
}

/// <summary>Starts the process with <see cref="Process.Start(ProcessStartInfo)"/>; the caller does not wait.</summary>
public sealed class ProcessUpdateStarter : IUpdateProcessStarter
{
    public void StartDetached(string executable, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(executable, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
        });
    }
}

/// <summary>
/// The privileged half of an update, run as <c>Vyxum.Host.exe --apply-update</c> by the scheduled task "Vyxum Update"
/// (SYSTEM) that the installer registers. The web service writes <c>updates/pending.json</c> and raises the event that
/// fires the task. This code trusts nothing the web service wrote except that a request exists: it takes the staged
/// package from the fixed path, copies it into a folder that only administrators and SYSTEM can change, verifies the
/// copy again against the compiled-in update keys, checks the version rules against the version it is itself, and only
/// then starts the setup it extracted there. So a compromised web service cannot make SYSTEM run anything unsigned.
/// </summary>
public static class UpdateApplier
{
    /// <summary>The command-line argument.</summary>
    public const string Argument = "--apply-update";

    public const string PendingName = "pending.json";

    /// <summary>A request older than this is ignored (a stale file must not start an update later).</summary>
    internal static readonly TimeSpan MaxRequestAge = TimeSpan.FromMinutes(15);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The setup switches: unattended, no message boxes, no restart, close programs that use the files.</summary>
    internal static string SetupArguments(string logPath) =>
        $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /CLOSEAPPLICATIONS /LOG=\"{logPath}\"";

    /// <summary>Runs one request in the installed host with the compiled-in update keys; <paramref name="configuration"/> names the data directory.</summary>
    public static Task<int> RunAsync(Microsoft.Extensions.Configuration.IConfiguration configuration, TextWriter log) =>
        RunAsync(
            DatabaseSettings.GetDataDirectory(configuration),
            SetupState.ReadVersion("Vyxum.Host"),
            UpdateKeyRing.Trusted,
            new ProcessUpdateStarter(),
            Path.GetTempPath(),
            TimeProvider.System,
            log,
            CancellationToken.None);

    /// <summary>Runs one request. Returns a process exit code (0 when the setup was started or there was nothing to do).</summary>
    public static async Task<int> RunAsync(
        string dataDirectory, string runningVersion, IUpdateKeyRing keys, IUpdateProcessStarter starter, string protectedRoot, TimeProvider time, TextWriter log, CancellationToken cancellationToken)
    {
        var updates = Path.Combine(dataDirectory, "updates");
        var pendingPath = Path.Combine(updates, PendingName);
        if (!File.Exists(pendingPath))
        {
            await log.WriteLineAsync("No update request.").ConfigureAwait(false);
            return 0;
        }

        PendingUpdate? pending;
        try
        {
            pending = JsonSerializer.Deserialize<PendingUpdate>(await File.ReadAllTextAsync(pendingPath, cancellationToken).ConfigureAwait(false), Json);
        }
        catch (JsonException)
        {
            pending = null;
        }
        finally
        {
            File.Delete(pendingPath); // consumed: one request starts at most one setup
        }

        if (pending is null || time.GetUtcNow() - pending.RequestedUtc > MaxRequestAge || pending.RequestedUtc > time.GetUtcNow().AddMinutes(5))
        {
            await log.WriteLineAsync("The update request is invalid or too old; ignored.").ConfigureAwait(false);
            return 1;
        }

        CleanOldFolders(protectedRoot);
        var folder = Path.Combine(protectedRoot, "vyxum-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "package.vxupdate");
        var setup = Path.Combine(folder, "setup.exe");
        File.Copy(Path.Combine(updates, UpdateService.StagedPackageName), copy);

        UpdatePackageResult result;
        await using (var stream = new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = await UpdatePackage.ReadAsync(stream, keys, setup, cancellationToken).ConfigureAwait(false);
        }

        if (!result.IsValid)
        {
            await log.WriteLineAsync("The staged package was refused: " + result.Error).ConfigureAwait(false);
            return 2;
        }

        var eligibility = UpdateRules.Check(runningVersion, result.Manifest!);
        if (eligibility != UpdateEligibility.Allowed)
        {
            await log.WriteLineAsync("The staged package may not be applied: " + eligibility).ConfigureAwait(false);
            File.Delete(setup);
            return 3;
        }

        var logPath = Path.Combine(dataDirectory, "logs", "update-" + time.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        starter.StartDetached(setup, SetupArguments(logPath));
        await log.WriteLineAsync($"Started the setup of Vyxum {result.Manifest!.Version}.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Writes the request the privileged side will read.</summary>
    public static async Task WritePendingAsync(string dataDirectory, string fromVersion, string toVersion, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var updates = Path.Combine(dataDirectory, "updates");
        Directory.CreateDirectory(updates);
        await File.WriteAllTextAsync(
            Path.Combine(updates, PendingName), JsonSerializer.Serialize(new PendingUpdate(fromVersion, toVersion, now), Json), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the privileged side has taken the request (the file is gone).</summary>
    public static bool IsConsumed(string dataDirectory) => !File.Exists(Path.Combine(dataDirectory, "updates", PendingName));

    private static void CleanOldFolders(string root)
    {
        try
        {
            foreach (var old in Directory.EnumerateDirectories(root, "vyxum-update-*"))
            {
                if (Directory.GetCreationTimeUtc(old) < DateTime.UtcNow.AddDays(-1))
                {
                    Directory.Delete(old, recursive: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder still in use stays until the next time.
        }
    }

    internal sealed record PendingUpdate(string FromVersion, string ToVersion, DateTimeOffset RequestedUtc);
}

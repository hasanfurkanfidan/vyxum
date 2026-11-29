using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vyxum.Licensing;

namespace Vyxum.Platform;

/// <summary>Settings of the update feature (<c>Vyxum:Update</c>).</summary>
public sealed class UpdateOptions
{
    /// <summary>Configuration section.</summary>
    public const string SectionName = "Vyxum:Update";

    /// <summary>The largest package accepted, in bytes (default 300 MB).</summary>
    public long MaxPackageBytes { get; set; } = 300L * 1024 * 1024;
}

/// <summary>
/// Takes an uploaded update package, verifies it (update-key signature, SHA-256, product, version rules) and, on
/// confirmation, takes a backup and hands the setup to the launcher. Nothing is downloaded: the package comes from the
/// person at this computer.
/// </summary>
internal sealed partial class UpdateService(
    SetupState state,
    DatabaseBackups backups,
    IUpdateKeyRing keys,
    IUpdateLauncher launcher,
    TimeProvider time,
    IOptions<UpdateOptions> options,
    ILogger<UpdateService> logger)
{
    /// <summary>Reason of the backup taken just before an update.</summary>
    public const string BackupReason = "beforeupdate";

    internal const string StagedPackageName = "staged.vxupdate";
    private const string StagedInfoName = "staged.json";
    private const string LastUpdateName = "last-update.json";
    private static readonly TimeSpan NotFinishedAfter = TimeSpan.FromMinutes(30);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string UpdatesDirectory => Path.Combine(state.DataDirectory, "updates");

    public long MaxPackageBytes => options.Value.MaxPackageBytes;

    public UpdateStatus GetStatus() => new(state.Version, MaxPackageBytes, launcher.IsSupported, ReadStaged(), ReadLast());

    /// <summary>Streams <paramref name="body"/> to disk (at most the size limit), verifies it and keeps it as the staged package.</summary>
    /// <exception cref="UpdateException">The package is too large, not trusted, damaged, or not newer than the installed version.</exception>
    public async Task<StagedUpdate> StageAsync(Stream body, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(UpdatesDirectory);
            var part = Path.Combine(UpdatesDirectory, "upload-" + Guid.NewGuid().ToString("N") + ".part");
            try
            {
                await CopyLimitedAsync(body, part, cancellationToken).ConfigureAwait(false);
                UpdateManifest manifest;
                await using (var file = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var result = await UpdatePackage.ReadAsync(file, keys, null, cancellationToken).ConfigureAwait(false);
                    manifest = result.Manifest ?? throw UpdateErrors.From(result.Error!.Value);
                }

                var eligibility = UpdateRules.Check(state.Version, manifest);
                if (eligibility != UpdateEligibility.Allowed)
                {
                    throw UpdateErrors.From(eligibility);
                }

                var staged = new StagedUpdate(manifest.Version, manifest.MinimumVersion, manifest.CreatedUtc, manifest.Size, manifest.FileName);
                File.Move(part, Path.Combine(UpdatesDirectory, StagedPackageName), overwrite: true);
                await File.WriteAllTextAsync(Path.Combine(UpdatesDirectory, StagedInfoName), JsonSerializer.Serialize(staged, Json), cancellationToken).ConfigureAwait(false);
                LogStaged(logger, staged.Version, staged.SizeBytes);
                return staged;
            }
            finally
            {
                TryDelete(part);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DiscardAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TryDelete(Path.Combine(UpdatesDirectory, StagedPackageName));
            TryDelete(Path.Combine(UpdatesDirectory, StagedInfoName));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Verifies the staged package again, takes the backup, remembers the update and launches the setup.</summary>
    /// <exception cref="UpdateException">Nothing is staged, the package no longer verifies, the backup failed, or the launch failed.</exception>
    public async Task<LastUpdate> InstallAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!launcher.IsSupported)
            {
                throw new UpdateException("Unsupported", "Installing an update from the application is not supported on this system.");
            }

            var package = Path.Combine(UpdatesDirectory, StagedPackageName);
            if (!File.Exists(package))
            {
                throw new UpdateException("NothingStaged", "No update package has been uploaded.");
            }

            // The file may have changed since the upload: verify what will actually be run.
            UpdateManifest manifest;
            await using (var file = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var result = await UpdatePackage.ReadAsync(file, keys, null, cancellationToken).ConfigureAwait(false);
                manifest = result.Manifest ?? throw UpdateErrors.From(result.Error!.Value);
            }

            var eligibility = UpdateRules.Check(state.Version, manifest);
            if (eligibility != UpdateEligibility.Allowed)
            {
                throw UpdateErrors.From(eligibility);
            }

            string? backupId = null;
            try
            {
                var backup = await backups.CreateBackupAsync(BackupReason, [], cancellationToken).ConfigureAwait(false);
                backupId = backup?.Id;
            }
            catch (BackupException ex)
            {
                LogBackupFailed(logger, ex);
                throw new UpdateException("BackupFailed", "The backup before the update failed, so the update was not started.", ex);
            }

            var now = time.GetUtcNow();
            var last = new LastUpdate("started", state.Version, manifest.Version, now, null, backupId);
            await File.WriteAllTextAsync(Path.Combine(UpdatesDirectory, LastUpdateName), JsonSerializer.Serialize(last, Json), cancellationToken).ConfigureAwait(false);

            var logPath = Path.Combine(state.DataDirectory, "logs", "update-" + now.UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".log");
            try
            {
                await launcher.LaunchAsync(new UpdateLaunchRequest(package, logPath, state.Version, manifest.Version), cancellationToken).ConfigureAwait(false);
            }
            catch (UpdateException)
            {
                TryDelete(Path.Combine(UpdatesDirectory, LastUpdateName));
                throw;
            }

            LogLaunched(logger, state.Version, manifest.Version);
            return last;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task CopyLimitedAsync(Stream body, string path, CancellationToken ct)
    {
        var max = MaxPackageBytes;
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > max)
            {
                throw new UpdateException("TooLarge", "The update file is larger than the limit.");
            }

            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
    }

    private StagedUpdate? ReadStaged()
    {
        try
        {
            var path = Path.Combine(UpdatesDirectory, StagedInfoName);
            return File.Exists(path) && File.Exists(Path.Combine(UpdatesDirectory, StagedPackageName))
                ? JsonSerializer.Deserialize<StagedUpdate>(File.ReadAllText(path), Json)
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The last update; one that was started is marked completed when the new version is the one now running.</summary>
    private LastUpdate? ReadLast()
    {
        try
        {
            var path = Path.Combine(UpdatesDirectory, LastUpdateName);
            if (!File.Exists(path))
            {
                return null;
            }

            var last = JsonSerializer.Deserialize<LastUpdate>(File.ReadAllText(path), Json);
            if (last is null || last.Status != "started")
            {
                return last;
            }

            var now = time.GetUtcNow();
            if (UpdateVersion.TryParse(state.Version, out var running) && UpdateVersion.TryParse(last.ToVersion, out var target) && running.CompareTo(target) >= 0)
            {
                last = last with { Status = "completed", CompletedUtc = now };
            }
            else if (now - last.StartedUtc > NotFinishedAfter)
            {
                last = last with { Status = "notfinished" };
            }
            else
            {
                return last;
            }

            File.WriteAllText(path, JsonSerializer.Serialize(last, Json));
            return last;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left over; replaced at the next upload.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Update package {Version} ({Size} bytes) was uploaded and verified.")]
    private static partial void LogStaged(ILogger logger, string version, long size);

    [LoggerMessage(Level = LogLevel.Information, Message = "The update from {From} to {To} was handed to the setup.")]
    private static partial void LogLaunched(ILogger logger, string from, string to);

    [LoggerMessage(Level = LogLevel.Error, Message = "The backup before the update failed.")]
    private static partial void LogBackupFailed(ILogger logger, Exception exception);
}

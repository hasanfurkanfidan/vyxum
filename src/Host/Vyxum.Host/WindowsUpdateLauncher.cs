using System.Diagnostics;
using Vyxum.Platform;

namespace Vyxum.Host;

/// <summary>
/// Hands a verified update to the scheduled task "Vyxum Update" that the installer registers (it runs as SYSTEM with full
/// rights). The web service itself runs as a virtual service account with no administrator rights, so it cannot start
/// a setup that needs them. It writes <c>updates/pending.json</c> and raises the event "Vyxum Update" (ID 100) in the
/// Windows Application log, which fires the task; the task runs <c>Vyxum.Host.exe --apply-update</c>
/// (<see cref="UpdateApplier"/>), which verifies the package again and starts the setup. The setup is a child of the task,
/// not of this service, so it keeps running when the setup stops the service.
/// </summary>
internal sealed class WindowsUpdateLauncher(string dataDirectory, TimeProvider time) : IUpdateLauncher
{
    public const string EventSource = "Vyxum Update";
    public const int EventId = 100;
    private static readonly TimeSpan WaitForTask = TimeSpan.FromSeconds(30);

    public bool IsSupported => OperatingSystem.IsWindows();

    public async Task LaunchAsync(UpdateLaunchRequest request, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new UpdateException("Unsupported", "Installing an update from the application is not supported on this system.");
        }

        await UpdateApplier.WritePendingAsync(dataDirectory, request.FromVersion, request.ToVersion, time.GetUtcNow(), cancellationToken);
        try
        {
            using var log = new EventLog("Application") { Source = EventSource };
            log.WriteEntry("Vyxum update requested: " + request.FromVersion + " to " + request.ToVersion, EventLogEntryType.Information, EventId);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            File.Delete(Path.Combine(dataDirectory, "updates", UpdateApplier.PendingName));
            throw new UpdateException("LaunchFailed", "The update helper could not be reached.", ex);
        }

        // The task takes the request (deletes the file) within seconds. If not, it is not registered: tell the person.
        var until = DateTime.UtcNow + WaitForTask;
        while (DateTime.UtcNow < until)
        {
            if (UpdateApplier.IsConsumed(dataDirectory))
            {
                return;
            }

            await Task.Delay(500, cancellationToken);
        }

        File.Delete(Path.Combine(dataDirectory, "updates", UpdateApplier.PendingName));
        throw new UpdateException("LaunchFailed", "The update helper task did not start.");
    }
}

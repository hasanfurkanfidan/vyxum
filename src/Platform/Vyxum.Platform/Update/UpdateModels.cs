using System.Resources;
using Vyxum.Licensing;

namespace Vyxum.Platform;

/// <summary>An update step was refused; <see cref="Key"/> is a key of the <c>update.</c> UI strings.</summary>
public sealed class UpdateException(string key, string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>The short key, for example <c>NotTrusted</c>.</summary>
    public string Key { get; } = key;

    /// <summary>The UI key of the message, for example <c>update.NotTrusted</c>.</summary>
    public string Code => UpdateStrings.Code(Key);
}

/// <summary>UI strings of the update screen and the update API (<c>Update/Resources</c>), under the <c>update</c> prefix.</summary>
public static class UpdateStrings
{
    /// <summary>Prefix of the update strings in <c>GET /api/ui/strings</c>.</summary>
    public const string KeyPrefix = "update";

    /// <summary>Resource manager of the update strings.</summary>
    public static ResourceManager ResourceManager { get; } =
        new("Vyxum.Platform.Update.Resources.Strings", typeof(UpdateStrings).Assembly);

    internal static string Code(string key) => KeyPrefix + "." + key;
}

/// <summary>What the Update section shows about a package that was uploaded and verified.</summary>
/// <param name="Version">The version it installs.</param>
/// <param name="MinimumVersion">The oldest version it can update, or null.</param>
/// <param name="CreatedUtc">When the package was made.</param>
/// <param name="SizeBytes">The size of the setup file.</param>
/// <param name="FileName">The setup file name.</param>
public sealed record StagedUpdate(string Version, string? MinimumVersion, DateTimeOffset CreatedUtc, long SizeBytes, string FileName);

/// <summary>The outcome of the last update, remembered in <c>updates/last-update.json</c>.</summary>
/// <param name="Status"><c>started</c>, <c>completed</c> or <c>notfinished</c>.</param>
/// <param name="FromVersion">The version before.</param>
/// <param name="ToVersion">The version the update installs.</param>
/// <param name="StartedUtc">When Install was confirmed.</param>
/// <param name="CompletedUtc">When the new version was first seen running.</param>
/// <param name="BackupId">The backup taken before, or null.</param>
public sealed record LastUpdate(string Status, string FromVersion, string ToVersion, DateTimeOffset StartedUtc, DateTimeOffset? CompletedUtc, string? BackupId);

/// <summary>Everything the Update section needs.</summary>
public sealed record UpdateStatus(string CurrentVersion, long MaxPackageBytes, bool CanInstall, StagedUpdate? Staged, LastUpdate? Last);

/// <summary>What the launcher is asked to run.</summary>
/// <param name="PackagePath">The verified, staged package.</param>
/// <param name="LogPath">Where the setup writes its log.</param>
/// <param name="FromVersion">The installed version.</param>
/// <param name="ToVersion">The version it installs.</param>
public sealed record UpdateLaunchRequest(string PackagePath, string LogPath, string FromVersion, string ToVersion);

/// <summary>
/// Starts the setup of a verified update so that it outlives this process (the setup stops the web service).
/// The Windows implementation lives in the host; other systems and tests use another one.
/// </summary>
public interface IUpdateLauncher
{
    /// <summary>False when this system cannot install updates from the application (then only verifying works).</summary>
    bool IsSupported { get; }

    /// <summary>Hands the update over. Returns when the hand-over is accepted, not when the setup finishes.</summary>
    /// <exception cref="UpdateException">The hand-over failed.</exception>
    Task LaunchAsync(UpdateLaunchRequest request, CancellationToken cancellationToken);
}

/// <summary>The launcher of systems without an update helper: verifying works, installing is refused.</summary>
internal sealed class UnsupportedUpdateLauncher : IUpdateLauncher
{
    public bool IsSupported => false;

    public Task LaunchAsync(UpdateLaunchRequest request, CancellationToken cancellationToken) =>
        throw new UpdateException("Unsupported", "Installing an update from the application is not supported on this system.");
}

internal static class UpdateErrors
{
    public static UpdateException From(UpdatePackageError error) => error switch
    {
        UpdatePackageError.UnknownKey or UpdatePackageError.BadSignature => new("NotTrusted", "The update is not signed with the Vyxum update key."),
        UpdatePackageError.WrongProduct => new("WrongProduct", "The update is not for Vyxum."),
        UpdatePackageError.FileMismatch => new("Damaged", "The update file is damaged or was changed."),
        _ => new("NotAPackage", "The file is not a Vyxum update package."),
    };

    public static UpdateException From(UpdateEligibility eligibility) => eligibility switch
    {
        UpdateEligibility.SameVersion => new("SameVersion", "This version is already installed."),
        UpdateEligibility.Downgrade => new("Older", "The update is older than the installed version."),
        UpdateEligibility.BelowMinimum => new("BelowMinimum", "The installed version is too old for this update; install a newer one first."),
        _ => new("UnknownCurrentVersion", "The installed version could not be determined."),
    };
}

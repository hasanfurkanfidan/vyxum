using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Vyxum.Platform.Abstractions;

namespace Vyxum.Platform;

/// <summary>
/// Writes the support bundle zip to a stream, entry by entry; nothing is kept on disk. Everything that is text goes through
/// <see cref="SupportRedactor"/> first. A part that fails is replaced by a short note, so the zip is always complete.
/// </summary>
internal sealed partial class SupportBundleBuilder(
    SupportInfoCollector info,
    IConfiguration configuration,
    VyxumSettingsFile settingsFile,
    SetupState state,
    RecentLogBuffer recentLog,
    IEnumerable<ISupportBundleContributor> contributors,
    TimeProvider time,
    ILogger<SupportBundleBuilder> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The file name of a bundle made now: <c>vyxum-support-yyyyMMdd-HHmm.zip</c> (local time).</summary>
    public string FileName() =>
        "vyxum-support-" + time.GetLocalNow().ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture) + ".zip";

    public async Task WriteAsync(Stream output, CancellationToken cancellationToken)
    {
        await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken);

        JsonObject? facts = null;
        try
        {
            facts = await info.CollectAsync(cancellationToken);
            SupportRedactor.RedactNode(facts);
            await AddAsync(zip, "info.txt", SupportInfoText.Render(facts), cancellationToken);
            await AddAsync(zip, "info.json", facts.ToJsonString(JsonOptions), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogPartFailed(logger, "info", exception);
            await AddAsync(zip, "info.txt", "The system information could not be collected: " + exception.GetType().Name + Environment.NewLine, cancellationToken);
        }

        await AddSettingsAsync(zip, cancellationToken);
        await AddLogsAsync(zip, cancellationToken);
        await AddContributorsAsync(zip, cancellationToken);
    }

    private async Task AddSettingsAsync(ZipArchive zip, CancellationToken cancellationToken)
    {
        try
        {
            await AddAsync(
                zip,
                "config/vyxum.json",
                File.Exists(settingsFile.Path) ? SupportRedactor.RedactJson(await File.ReadAllTextAsync(settingsFile.Path, cancellationToken)) : "(no vyxum.json in the data directory)",
                cancellationToken);
            await AddAsync(zip, "config/effective-configuration.json", SupportRedactor.RedactConfiguration(configuration).ToJsonString(JsonOptions), cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogPartFailed(logger, "settings", exception);
            await AddAsync(zip, "config/error.txt", "The settings file could not be read: " + exception.GetType().Name, cancellationToken);
        }
    }

    private async Task AddLogsAsync(ZipArchive zip, CancellationToken cancellationToken)
    {
        // The host writes no log files; this is what it kept in memory.
        var recent = string.Join(Environment.NewLine, recentLog.Snapshot());
        await AddAsync(
            zip,
            "logs/recent-warnings-and-errors.log",
            recent.Length == 0 ? "(no warnings or errors since the host started)" : SupportRedactor.RedactText(recent),
            cancellationToken);

        // Files, if the installation writes any: the last 7 days, newest first, within the cap.
        var files = SupportLogFiles.Read(Path.Combine(state.DataDirectory, "logs"), time.GetUtcNow().UtcDateTime, SupportLogFiles.MaxAge, SupportLogFiles.MaxTotalBytes);
        foreach (var (name, text) in files)
        {
            await AddAsync(zip, "logs/" + SafeFileName(name), SupportRedactor.RedactText(text), cancellationToken);
        }
    }

    private async Task AddContributorsAsync(ZipArchive zip, CancellationToken cancellationToken)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var contributor in contributors)
        {
            var folder = FolderName(contributor.Name);
            for (var i = 2; !used.Add(folder); i++)
            {
                folder = $"{FolderName(contributor.Name)}-{i}";
            }

            var writer = new ContributorWriter(zip, "modules/" + folder + "/");
            try
            {
                await contributor.WriteAsync(writer, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogPartFailed(logger, "module " + folder, exception);
                await writer.AddTextAsync("error.txt", "This module could not write its diagnostics: " + exception.GetType().Name, cancellationToken);
            }
        }
    }

    internal static string FolderName(string? name)
    {
        var cleaned = NotFolderChars().Replace((name ?? string.Empty).ToLowerInvariant(), "-").Trim('-');
        return cleaned.Length == 0 ? "module" : cleaned;
    }

    internal static string SafeFileName(string? name)
    {
        var cleaned = NotFileChars().Replace(Path.GetFileName(name ?? string.Empty), "_");
        return cleaned.Length == 0 || cleaned.All(c => c == '.') ? "entry.txt" : cleaned;
    }

    private static async Task AddAsync(ZipArchive zip, string path, string text, CancellationToken cancellationToken)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        await using var stream = await entry.OpenAsync(cancellationToken);
        await stream.WriteAsync(new UTF8Encoding(false).GetBytes(text), cancellationToken);
    }

    [GeneratedRegex("[^a-z0-9-]+")]
    private static partial Regex NotFolderChars();

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex NotFileChars();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The support bundle part {Part} could not be written.")]
    private static partial void LogPartFailed(ILogger logger, string part, Exception exception);

    /// <summary>Writes a module's entries under its folder, masked like everything else.</summary>
    private sealed class ContributorWriter(ZipArchive zip, string prefix) : ISupportBundleWriter
    {
        public Task AddTextAsync(string fileName, string text, CancellationToken cancellationToken = default) =>
            AddAsync(zip, prefix + SafeFileName(fileName), SupportRedactor.RedactText(text), cancellationToken);

        public Task AddJsonAsync(string fileName, object value, CancellationToken cancellationToken = default)
        {
            var node = SupportRedactor.RedactNode(JsonSerializer.SerializeToNode(value, JsonOptions));
            return AddAsync(zip, prefix + SafeFileName(fileName), node?.ToJsonString(JsonOptions) ?? "null", cancellationToken);
        }
    }
}

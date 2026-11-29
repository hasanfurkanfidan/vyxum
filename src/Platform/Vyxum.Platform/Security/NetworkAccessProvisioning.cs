using Microsoft.Extensions.Configuration;

namespace Vyxum.Platform;

/// <summary>
/// The installer's "allow phones and other computers on the local network" choice. The installer runs the web host once
/// with <see cref="Argument"/> and <c>on</c> or <c>off</c>; the host then listens on all interfaces
/// (<c>http://0.0.0.0:port</c>) or on this computer only (<c>http://localhost:port</c>) by writing <c>Urls</c> in
/// <c>vyxum.json</c>. The port is kept. The agent's server address is never changed: it stays on this computer.
/// Admin actions (setup, backups, restore, support bundle, updates) stay limited to this computer either way
/// (<see cref="AgentConnectionGate"/>).
/// </summary>
public static class NetworkAccessProvisioning
{
    /// <summary>Command line switch of the web host: <c>--set-network-access on|off</c>, then exit.</summary>
    public const string Argument = "--set-network-access";

    /// <summary>The configuration key the web server reads its addresses from.</summary>
    public const string UrlsKey = "Urls";

    /// <summary>The port used when none is configured.</summary>
    public const int DefaultPort = 5000;

    /// <summary>The address list for <paramref name="enabled"/>, keeping the port of <paramref name="currentUrls"/>.</summary>
    public static string BuildUrls(bool enabled, string? currentUrls)
    {
        var port = ReadPort(currentUrls);
        return $"http://{(enabled ? "0.0.0.0" : "localhost")}:{port}";
    }

    /// <summary>True when <paramref name="urls"/> listens on every interface (<c>0.0.0.0</c>, <c>*</c>, <c>+</c> or <c>[::]</c>).</summary>
    public static bool IsOpenToNetwork(string? urls) =>
        urls is not null && urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(u => u.Contains("//0.0.0.0", StringComparison.Ordinal) || u.Contains("//*", StringComparison.Ordinal)
                || u.Contains("//+", StringComparison.Ordinal) || u.Contains("//[::]", StringComparison.Ordinal));

    /// <summary>Writes <c>Urls</c> for the choice. Returns the value written.</summary>
    public static string Apply(VyxumSettingsFile file, IConfiguration configuration, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(configuration);
        var urls = BuildUrls(enabled, configuration[UrlsKey]);
        file.Update(new Dictionary<string, string?> { [UrlsKey] = urls });
        return urls;
    }

    private static int ReadPort(string? urls)
    {
        foreach (var url in (urls ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = url.LastIndexOf(':');
            if (colon > 0 && int.TryParse(url[(colon + 1)..].TrimEnd('/'), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536)
            {
                return port;
            }
        }

        return DefaultPort;
    }
}

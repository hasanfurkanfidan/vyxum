using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Vyxum.Platform;

/// <summary>
/// Keeps the most recent warnings and errors of the host in memory, for the support bundle. The host writes no log files
/// (nothing is installed for that and no logging package is used), so this is what a support person gets of its log.
/// It is lost when the host stops.
/// </summary>
internal sealed class RecentLogBuffer : ILoggerProvider
{
    /// <summary>How many entries are kept.</summary>
    public const int Capacity = 1000;

    private const int MaxEntryLength = 4000;

    private readonly Lock _lock = new();
    private readonly Queue<string> _lines = new();

    /// <summary>The kept entries, oldest first; the text is not yet masked.</summary>
    public IReadOnlyList<string> Snapshot()
    {
        lock (_lock)
        {
            return [.. _lines];
        }
    }

    public ILogger CreateLogger(string categoryName) => new BufferLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Add(string line)
    {
        lock (_lock)
        {
            _lines.Enqueue(line);
            while (_lines.Count > Capacity)
            {
                _lines.Dequeue();
            }
        }
    }

    private sealed class BufferLogger(RecentLogBuffer owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var text = new StringBuilder()
                .Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture))
                .Append(' ').Append(logLevel.ToString().ToUpperInvariant())
                .Append(' ').Append(category).Append(": ").Append(formatter(state, exception));
            if (exception is not null)
            {
                text.Append(Environment.NewLine).Append(exception);
            }

            var line = text.ToString();
            owner.Add(line.Length > MaxEntryLength ? line[..MaxEntryLength] + "…" : line);
        }
    }
}

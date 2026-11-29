using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Vyxum.Agent.Logging;

/// <summary>
/// Writes log entries to <c>agent-yyyyMMdd.log</c> (UTC date) in the log folder, one line per entry. Entries are queued
/// and written by one background task, so logging never waits for the disk. A file that reaches the size limit rolls
/// to <c>agent-yyyyMMdd-2.log</c> and so on, and files older than the keep time are deleted. A failure to write is
/// swallowed: logging must never break the caller. The level filter comes from the <c>Logging</c> configuration.
/// </summary>
[ProviderAlias("VyxumAgentFile")]
public sealed class RollingFileLoggerProvider : ILoggerProvider
{
    private const int QueueCapacity = 10_000;
    private const int MaxEntryLength = 16_000;
    private const string FilePrefix = "agent-";

    private readonly FileLogOptions _options;
    private readonly TimeProvider _time;
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(
        new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    private readonly Task _writer;
    private int _disposed;

    /// <summary>Creates the provider and starts its background writer.</summary>
    /// <param name="options">Folder, keep time and size limit.</param>
    /// <param name="time">The clock (tests).</param>
    public RollingFileLoggerProvider(FileLogOptions options, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _time = time ?? TimeProvider.System;
        _writer = Task.Run(WriteLoopAsync);
    }

    /// <summary>The file name of a day and part, which the support bundle's <c>*.log*</c> pattern matches.</summary>
    public static string NameFor(DateTime utcDate, int part) =>
        FilePrefix + utcDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + (part > 1 ? "-" + part.ToString(CultureInfo.InvariantCulture) : string.Empty) + ".log";

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _queue.Writer.TryComplete();
        try
        {
            _writer.Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is AggregateException or ObjectDisposedException)
        {
            // Nothing more can be done for the log at shutdown.
        }
    }

    private void Enqueue(string line) => _queue.Writer.TryWrite(line);

    private async Task WriteLoopAsync()
    {
        StreamWriter? writer = null;
        var currentDay = default(DateTime);
        var part = 1;
        long size = 0;
        try
        {
            await foreach (var (line, day) in ReadAsync().ConfigureAwait(false))
            {
                try
                {
                    var newDay = writer is null || day != currentDay;
                    if (newDay || size >= _options.MaxFileBytes)
                    {
                        part = newDay ? 1 : part + 1;
                        writer = await DiscardAsync(writer, flush: true).ConfigureAwait(false);
                        Directory.CreateDirectory(_options.Directory);
                        (writer, size, part) = Open(day, part);
                        if (newDay && day != currentDay)
                        {
                            DeleteOldFiles(day);
                        }

                        currentDay = day;
                    }

                    await writer!.WriteLineAsync(line).ConfigureAwait(false);
                    size += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                    if (!_queue.Reader.TryPeek(out _))
                    {
                        await writer.FlushAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException or ArgumentException or NotSupportedException)
                {
                    // The disk is full or the folder is locked: drop the entry and reopen for the next one.
                    writer = await DiscardAsync(writer).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            await DiscardAsync(writer, flush: true).ConfigureAwait(false);
        }
    }

    private async IAsyncEnumerable<(string Line, DateTime Stamp)> ReadAsync()
    {
        await foreach (var raw in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            // The queued text starts with the UTC time in a fixed format, which also decides the file.
            yield return (raw, ParseStamp(raw));
        }
    }

    private DateTime ParseStamp(string line) =>
        line.Length >= 10 && DateTime.TryParseExact(line.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : _time.GetUtcNow().UtcDateTime.Date;

    private (StreamWriter Writer, long Size, int Part) Open(DateTime day, int part)
    {
        // Continue an existing file of the day (after a restart) until it is full.
        while (true)
        {
            var name = NameFor(day, part);
            var path = Path.Combine(_options.Directory, name);
            var length = File.Exists(path) ? new FileInfo(path).Length : 0;
            if (length >= _options.MaxFileBytes)
            {
                part++;
                continue;
            }

            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return (new StreamWriter(stream, new UTF8Encoding(false)), length, part);
        }
    }

    private static async Task<StreamWriter?> DiscardAsync(StreamWriter? writer, bool flush = false)
    {
        if (writer is null)
        {
            return null;
        }

        try
        {
            if (flush)
            {
                await writer.FlushAsync().ConfigureAwait(false);
            }

            await writer.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
            // The file is gone or the disk is full; nothing more to do.
        }

        return null;
    }

    private void DeleteOldFiles(DateTime today)
    {
        try
        {
            var limit = today.AddDays(-_options.KeepDays);
            foreach (var path in Directory.EnumerateFiles(_options.Directory, FilePrefix + "*.log"))
            {
                var name = Path.GetFileName(path);
                var stampText = name.Length >= FilePrefix.Length + 8 ? name.Substring(FilePrefix.Length, 8) : string.Empty;
                var old = DateTime.TryParseExact(stampText, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fileDay)
                    ? fileDay < limit
                    : File.GetLastWriteTimeUtc(path) < limit;
                if (old)
                {
                    File.Delete(path);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file in use is deleted at the next start.
        }
    }

    private sealed class FileLogger(RollingFileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            try
            {
                var text = new StringBuilder()
                    .Append(owner._time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture))
                    .Append(' ').Append(logLevel.ToString().ToUpperInvariant())
                    .Append(' ').Append(category).Append(": ").Append(formatter(state, exception));
                if (exception is not null)
                {
                    text.Append(Environment.NewLine).Append(exception);
                }

                var line = text.ToString();
                owner.Enqueue(line.Length > MaxEntryLength ? line[..MaxEntryLength] + "…" : line);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A formatter that throws must not break the caller either.
            }
        }
    }
}

namespace Vyxum.Platform;

/// <summary>One backup the platform can restore.</summary>
/// <param name="Id">The file name; the only way a backup is named by the API.</param>
/// <param name="CreatedAtUtc">UTC time the backup was written.</param>
/// <param name="Reason">Why it was taken: <c>nightly</c>, <c>manual</c>, <c>migration</c>, <c>beforerestore</c>, or the reason in the file name.</param>
/// <param name="SizeBytes">Size in bytes; 0 when unknown.</param>
/// <param name="Path">Where the backup is: a local file, or for SQL Server a path on the SQL Server computer.</param>
public sealed record BackupInfo(string Id, DateTime CreatedAtUtc, string Reason, long SizeBytes, string Path);

/// <summary>Result of the latest automatic backup.</summary>
/// <param name="AtUtc">UTC time of the attempt.</param>
/// <param name="Succeeded">Whether it worked.</param>
/// <param name="ErrorCode">UI key (<c>backup.*</c>) of the reason when it failed.</param>
public sealed record NightlyBackupStatus(DateTime AtUtc, bool Succeeded, string? ErrorCode);

/// <summary>A backup or restore step that failed for a reason the person can act on.</summary>
/// <remarks>The message is for logs (English); <see cref="Code"/> is the UI key of the translated text.</remarks>
public sealed class BackupException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="key">Key inside the <c>backup</c> strings, for example <c>Invalid</c>.</param>
    /// <param name="message">English message for the log.</param>
    /// <param name="innerException">The cause.</param>
    public BackupException(string key, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Key = key;
    }

    /// <summary>Key inside the backup strings.</summary>
    public string Key { get; }

    /// <summary>The full UI key, for example <c>backup.Invalid</c>.</summary>
    public string Code => BackupStrings.Code(Key);
}

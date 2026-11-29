using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace Vyxum.Platform.Testing;

/// <summary>One server-side lock: tried without waiting, or with a wait, and released again.</summary>
internal interface IServerLock : IDisposable
{
    /// <summary>Takes <paramref name="resource"/> or waits up to <paramref name="timeoutMilliseconds"/>; false when someone else holds it.</summary>
    bool TryAcquire(string resource, int timeoutMilliseconds);

    /// <summary>Releases what this lock holds.</summary>
    void Release();
}

/// <summary>Decides which of the limited slots a test database may use; the locks are server-side so every process and runner sharing the server is counted.</summary>
internal static class TestSlots
{
    public const string ParallelVariable = "VYXUM_TEST_SQLSERVER_PARALLEL";
    public const int DefaultParallel = 4;
    public const string ResourcePrefix = "vyxum_test_slot_";

    public static int ConfiguredParallel() =>
        int.TryParse(Environment.GetEnvironmentVariable(ParallelVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 64 ? n : DefaultParallel;

    /// <summary>
    /// Tries every slot without waiting, again and again, until one is free. Returns its number.
    /// </summary>
    /// <exception cref="TimeoutException">No slot became free within <paramref name="overall"/>.</exception>
    public static int Acquire(IServerLock serverLock, int slots, TimeSpan overall, TimeSpan poll, Action<TimeSpan> sleep, Func<TimeSpan> elapsed)
    {
        ArgumentNullException.ThrowIfNull(serverLock);
        while (true)
        {
            for (var i = 0; i < slots; i++)
            {
                if (serverLock.TryAcquire(ResourcePrefix + i.ToString(CultureInfo.InvariantCulture), 0))
                {
                    return i;
                }
            }

            if (elapsed() >= overall)
            {
                throw new TimeoutException(
                    $"No SQL Server test slot became free within {overall.TotalMinutes:0} minutes: {slots} test databases are alive on this server. " +
                    $"Other test runs may be using it; raise {ParallelVariable} (now {slots}) or wait for them to finish.");
            }

            sleep(poll);
        }
    }
}

/// <summary>Which databases and files a cleanup may remove: only test ones, only when old enough that no running test can own them.</summary>
internal static class TestOrphans
{
    public const string NamePrefix = "vyxum_test_";
    public static readonly TimeSpan MinimumAge = TimeSpan.FromHours(3);

    public static bool IsOrphanDatabase(string name, DateTime createdOnServer, DateTime serverNow) =>
        name.StartsWith(NamePrefix, StringComparison.Ordinal) && serverNow - createdOnServer >= MinimumAge;

    /// <summary>A leftover file: test-prefixed name, an .mdf/.ldf, not attached to any database, last written long enough ago.</summary>
    public static bool IsOrphanFile(string path, ISet<string> attachedPaths, DateTime lastWriteUtc, DateTime nowUtc)
    {
        // Either separator: the server's computer may not be the one running the tests.
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        var extension = Path.GetExtension(name);
        return name.StartsWith(NamePrefix, StringComparison.Ordinal)
            && (extension.Equals(".mdf", StringComparison.OrdinalIgnoreCase) || extension.Equals(".ldf", StringComparison.OrdinalIgnoreCase))
            && !attachedPaths.Contains(path)
            && nowUtc - lastWriteUtc >= MinimumAge;
    }
}

/// <summary>Application locks (<c>sp_getapplock</c>, Session owner) on a dedicated, unpooled connection to master; the public role may use them.</summary>
internal sealed class SqlServerAppLock : IServerLock
{
    private readonly SqlConnection _connection;
    private readonly List<string> _held = [];

    public SqlServerAppLock(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", Pooling = false };
        _connection = new SqlConnection(builder.ToString());
        _connection.Open();
    }

    public bool TryAcquire(string resource, int timeoutMilliseconds)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = @timeout; SELECT @r;";
        command.CommandTimeout = 0;
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
        command.Parameters.Add(new SqlParameter("@timeout", SqlDbType.Int) { Value = timeoutMilliseconds });
        // 0 granted at once, 1 granted after waiting; -1 timeout, -2 cancelled, -3 deadlock victim, -999 other error.
        var granted = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) >= 0;
        if (granted)
        {
            _held.Add(resource);
        }

        return granted;
    }

    public void Release()
    {
        foreach (var resource in _held.ToArray())
        {
            try
            {
                using var command = _connection.CreateCommand();
                command.CommandText = "EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';";
                command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
                command.ExecuteNonQuery();
            }
            catch (SqlException)
            {
                // Closing the connection ends the session, which releases the lock anyway.
            }
        }

        _held.Clear();
    }

    public void Dispose()
    {
        Release();
        _connection.Dispose();
    }
}

/// <summary>
/// Creating, limiting and dropping the SQL Server test databases. A process-wide first touch removes old orphans.
/// Needs only: CREATE DATABASE (the test login's existing need), the public role for the locks, and, for cleanup, whatever
/// the login may see and alter (failures are ignored).
/// </summary>
internal static class SqlServerTestServer
{
    private const string CreateLockResource = "vyxum_test_create";
    private static readonly TimeSpan SlotTimeout = TimeSpan.FromMinutes(30);
    private static readonly Lock CleanupGate = new();
    private static readonly HashSet<string> CleanedServers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A held slot: the connection keeps the session lock alive until disposed.</summary>
    internal sealed class Slot(SqlServerAppLock held) : IDisposable
    {
        public void Dispose() => held.Dispose();
    }

    /// <summary>Waits for a free slot, then creates the (empty) database under the server-wide create lock.</summary>
    public static Slot CreateDatabase(string connectionString, string name)
    {
        var slots = new SqlServerAppLock(connectionString);
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            TestSlots.Acquire(slots, TestSlots.ConfiguredParallel(), SlotTimeout, TimeSpan.FromMilliseconds(500), Thread.Sleep, () => watch.Elapsed);
            CleanOldOrphansOnce(connectionString);

            // CREATE DATABASE takes an exclusive lock on model, so two at once (any process) fail or time out.
            using var create = new SqlServerAppLock(connectionString);
            if (!create.TryAcquire(CreateLockResource, 120_000))
            {
                throw new TimeoutException("Another test run held the SQL Server create lock for more than two minutes.");
            }

            using var connection = Open(connectionString);
            using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE {Quote(name)};";
            command.CommandTimeout = 300;
            command.ExecuteNonQuery();
            return new Slot(slots);
        }
        catch
        {
            slots.Dispose();
            throw;
        }
    }

    /// <summary>Drops the database (dropping deletes its files) and frees the slot. Never throws for a database that is already gone.</summary>
    public static void DropDatabase(string connectionString, string name, Slot? slot)
    {
        try
        {
            SqlConnection.ClearAllPools();
            using var connection = Open(connectionString);
            DropIfExists(connection, name);
        }
        finally
        {
            slot?.Dispose();
        }
    }

    private static void CleanOldOrphansOnce(string connectionString)
    {
        var key = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = string.Empty }.ToString();
        lock (CleanupGate)
        {
            if (!CleanedServers.Add(key))
            {
                return;
            }
        }

        try
        {
            using var connection = Open(connectionString);
            var orphans = new List<string>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT name, create_date, GETDATE() FROM sys.databases WHERE name LIKE N'vyxum[_]test[_]%';";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (TestOrphans.IsOrphanDatabase(reader.GetString(0), reader.GetDateTime(1), reader.GetDateTime(2)))
                    {
                        orphans.Add(reader.GetString(0));
                    }
                }
            }

            foreach (var name in orphans)
            {
                try
                {
                    DropIfExists(connection, name);
                }
                catch (SqlException)
                {
                    // Cleaning is best effort: no right, or the database is in use.
                }
            }

            DeleteOrphanFiles(connection);
        }
        catch (Exception ex) when (ex is SqlException or IOException or UnauthorizedAccessException)
        {
            // Nothing to clean, or not allowed to look.
        }
    }

    /// <summary>
    /// Deletes leftover test files (an interrupted run can leave a detached .mdf/.ldf) from the folders the databases of this server live in,
    /// when the files are not attached and old enough. Only reachable when the server runs on this computer.
    /// </summary>
    private static void DeleteOrphanFiles(SqlConnection connection)
    {
        var attached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT CAST(physical_name AS nvarchar(512)) FROM sys.master_files WHERE database_id > 4;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var path = reader.GetString(0);
                attached.Add(path);
                if (Path.GetFileName(path).StartsWith(TestOrphans.NamePrefix, StringComparison.Ordinal) && Path.GetDirectoryName(path) is { Length: > 0 } folder)
                {
                    folders.Add(folder);
                }
            }
        }

        foreach (var folder in folders.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(folder, TestOrphans.NamePrefix + "*"))
            {
                if (TestOrphans.IsOrphanFile(file, attached, File.GetLastWriteTimeUtc(file), DateTime.UtcNow))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // In use or not ours: leave it.
                    }
                }
            }
        }
    }

    private static void DropIfExists(SqlConnection connection, string name)
    {
        using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText =
            "IF DB_ID(@name) IS NOT NULL BEGIN " +
            $"ALTER DATABASE {Quote(name)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {Quote(name)}; END";
        command.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = name });
        command.ExecuteNonQuery();
    }

    private static SqlConnection Open(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", Pooling = false };
        var connection = new SqlConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private static string Quote(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
}

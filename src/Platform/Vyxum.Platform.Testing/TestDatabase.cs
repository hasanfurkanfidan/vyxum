using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

namespace Vyxum.Platform.Testing;

/// <summary>
/// A throw-away database for one test: a SQLite file in a temporary directory, or a uniquely named
/// SQL Server database on the server given by <see cref="SqlServerEnvironmentVariable"/>.
/// Disposing deletes it.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    /// <summary>Environment variable with a SQL Server connection string without a database name.</summary>
    public const string SqlServerEnvironmentVariable = "VYXUM_TEST_SQLSERVER";

    private readonly string _directory;
    private readonly string _name;
    private readonly SqlServerTestServer.Slot? _slot;

    private TestDatabase(DatabaseProvider provider, string connectionString, string directory, string name = "", SqlServerTestServer.Slot? slot = null)
    {
        _name = name;
        _slot = slot;
        Provider = provider;
        ConnectionString = connectionString;
        _directory = directory;
    }

    /// <summary>The provider.</summary>
    public DatabaseProvider Provider { get; }

    /// <summary>Connection string of this test's database.</summary>
    public string ConnectionString { get; }

    /// <summary>Configuration entries that point the platform at this database.</summary>
    public IReadOnlyDictionary<string, string?> Settings
    {
        get
        {
            var settings = new Dictionary<string, string?>
            {
                [DatabaseSettings.ProviderKey] = Provider.ToString(),
                [DatabaseSettings.ConnectionStringKey] = ConnectionString,
            };

            // Keeps files the platform writes next to the database (e.g. backups) inside the test's directory,
            // for every provider. Without it the platform would fall back to the real product data folder.
            settings[DatabaseSettings.DataDirectoryKey] = DataDirectory;

            return settings;
        }
    }

    /// <summary>The test's own temporary data directory (every provider); never the real product data folder.</summary>
    public string DataDirectory => _directory;

    /// <summary>Why <paramref name="provider"/> cannot be used in this environment, or null when it can.</summary>
    public static string? GetUnavailableReason(DatabaseProvider provider) =>
        provider == DatabaseProvider.SqlServer && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SqlServerEnvironmentVariable))
            ? $"SQL Server tests need the {SqlServerEnvironmentVariable} environment variable " +
              "(a connection string without a database name, e.g. 'Server=localhost,1433;User Id=sa;Password=...;TrustServerCertificate=True')."
            : null;

    /// <summary>Creates a new, empty database description. The platform's initializer creates the database itself.</summary>
    /// <exception cref="InvalidOperationException">The provider is not available; see <see cref="GetUnavailableReason"/>.</exception>
    public static TestDatabase Create(DatabaseProvider provider)
    {
        var reason = GetUnavailableReason(provider);
        if (reason is not null)
        {
            throw new InvalidOperationException(reason);
        }

        var name = $"vyxum_test_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}"[..48];
        var directory = Path.Combine(Path.GetTempPath(), "vyxum-tests", name);
        Directory.CreateDirectory(directory);
        switch (provider)
        {
            case DatabaseProvider.Sqlite:
                var sqlite = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "vyxum.db") };
                return new TestDatabase(provider, sqlite.ToString(), directory);

            case DatabaseProvider.SqlServer:
                var sqlServer = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(SqlServerEnvironmentVariable))
                {
                    InitialCatalog = name,
                };

                // Created here, behind the server-wide create lock and the limit on live test databases (see SqlServerTestServer);
                // the platform's initializer then finds an empty database and migrates it.
                var slot = SqlServerTestServer.CreateDatabase(sqlServer.ToString(), name);
                return new TestDatabase(provider, sqlServer.ToString(), directory, name, slot);

            default:
                throw new ArgumentOutOfRangeException(nameof(provider), provider, null);
        }
    }

    /// <summary>Drops the database (SQL Server) and deletes the test's directory.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Provider == DatabaseProvider.SqlServer)
        {
            // Always drops (also after a failed test) and frees the slot.
            await Task.Run(() => SqlServerTestServer.DropDatabase(ConnectionString, _name, _slot));
        }
        else
        {
            SqliteConnection.ClearAllPools();
        }

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover file in the temp directory is harmless.
        }
    }
}

using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SaksAppWeb.Services;
using Xunit;

namespace SaksAppWeb.Tests.Services;

/// <summary>
/// Regression for #26: the app connection string uses <c>Cache=Shared</c> and the backup opens a
/// read-only, pooled connection built from it. Production then reported "attempt to write a
/// readonly database" on ordinary writes shortly after a backup, with plenty of disk free.
/// </summary>
[Collection(SqlitePoolCollection.Name)]
public class DatabaseBackupSharedCacheTests : IDisposable
{
    private readonly string _root;
    private readonly string _dbPath;
    private readonly string _connectionString;

    public DatabaseBackupSharedCacheTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"bakcache_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        _dbPath = Path.Combine(_root, "app.db");
        // Same shape as appsettings.json, which is what production runs with.
        _connectionString = $"Data Source={_dbPath};Cache=Shared";

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        Exec(conn, "PRAGMA journal_mode=WAL; CREATE TABLE Thing (Id INTEGER PRIMARY KEY, Name TEXT);");
        SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private DatabaseBackupExecutor CreateExecutor()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _connectionString,
                ["Backup:MinFreeBytes"] = "0"
            })
            .Build();
        var env = new Mock<IWebHostEnvironment>();
        env.SetupGet(x => x.ContentRootPath).Returns(_root);
        return new DatabaseBackupExecutor(NullLogger<DatabaseBackupExecutor>.Instance, config, env.Object);
    }

    private void WriteThing(string name)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO Thing (Name) VALUES ($n)";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task Write_after_backup_succeeds_when_the_backup_opened_the_file_first()
    {
        // No app connection is open (idle pool already pruned), so the backup's read-only
        // connection is the first to open the file.
        SqliteConnection.ClearAllPools();

        await CreateExecutor().CreateBackupAsync();

        var ex = Record.Exception(() => WriteThing("after-backup"));
        Assert.Null(ex);
    }

    [Fact]
    public async Task Write_after_backup_succeeds_when_an_app_connection_was_open_first()
    {
        using (var warm = new SqliteConnection(_connectionString))
        {
            warm.Open();
            Exec(warm, "INSERT INTO Thing (Name) VALUES ('warm')");
        } // returned to the pool, stays open

        await CreateExecutor().CreateBackupAsync();

        var ex = Record.Exception(() => WriteThing("after-backup"));
        Assert.Null(ex);
    }
}

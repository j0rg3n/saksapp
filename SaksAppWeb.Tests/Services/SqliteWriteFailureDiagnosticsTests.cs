using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SaksAppWeb.Data;
using SaksAppWeb.Services;
using Xunit;

namespace SaksAppWeb.Tests.Services;

[Collection(SqlitePoolCollection.Name)]
public class SqliteWriteFailureDiagnosticsTests : IDisposable
{
    private readonly string _root;
    private readonly string _dbPath;

    public SqliteWriteFailureDiagnosticsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"diag_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_root, "Backups"));
        _dbPath = Path.Combine(_root, "app.db");
        File.WriteAllBytes(Path.Combine(_root, "Backups", "app-20260101-000000.sqlite.gz"), new byte[2048]);

        using var conn = new SqliteConnection($"Data Source={_dbPath}");
        conn.Open();
        Exec(conn, "CREATE TABLE Thing (Id INTEGER PRIMARY KEY);");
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

    /// <summary>A genuine SQLITE_READONLY, produced by writing through a read-only connection.</summary>
    private SqliteException RealReadonlyError()
    {
        using var conn = new SqliteConnection($"Data Source={_dbPath};Mode=ReadOnly;Pooling=False");
        conn.Open();
        return Assert.Throws<SqliteException>(() => Exec(conn, "INSERT INTO Thing DEFAULT VALUES"));
    }

    [Fact]
    public void Describe_reports_error_codes_files_disk_and_backups()
    {
        var ex = RealReadonlyError();
        Assert.Equal(8, ex.SqliteErrorCode);

        var text = new SqliteWriteFailureDiagnostics(_dbPath).Describe(ex);

        Assert.Contains("sqlite error 8", text);
        Assert.Contains("app.db:", text);
        Assert.Contains("app.db-wal: missing", text);
        Assert.Contains("free ", text);
        Assert.Contains("1 files, ", text);
        Assert.Contains("read-write open ok", text);
    }

    [Fact]
    public void Describe_lists_database_handles_with_their_access_mode_and_deleted_state()
    {
        var proc = Path.Combine(_root, "proc");
        Directory.CreateDirectory(Path.Combine(proc, "fd"));
        Directory.CreateDirectory(Path.Combine(proc, "fdinfo"));
        File.CreateSymbolicLink(Path.Combine(proc, "fd", "7"), _dbPath);                  // read-only
        File.CreateSymbolicLink(Path.Combine(proc, "fd", "8"), _dbPath + "-wal");         // read-write
        File.CreateSymbolicLink(Path.Combine(proc, "fd", "9"), _dbPath + " (deleted)");   // replaced file
        File.CreateSymbolicLink(Path.Combine(proc, "fd", "3"), Path.Combine(_root, "unrelated"));
        File.WriteAllText(Path.Combine(proc, "fdinfo", "7"), "pos:\t0\nflags:\t0100000\n");
        File.WriteAllText(Path.Combine(proc, "fdinfo", "8"), "pos:\t0\nflags:\t0100002\n");
        File.WriteAllText(Path.Combine(proc, "fdinfo", "9"), "pos:\t0\nflags:\t0100002\n");

        var text = new SqliteWriteFailureDiagnostics(_dbPath, proc).Describe(RealReadonlyError());

        Assert.Contains("3 on database files of 4 fds", text);
        Assert.Contains("fd 7 -> app.db [read-only]", text);
        Assert.Contains("fd 8 -> app.db-wal [read-write]", text);
        Assert.Contains("[read-write, DELETED]", text);
    }

    [Fact]
    public void Describe_picks_the_longest_matching_mount_and_reports_its_options()
    {
        var proc = Path.Combine(_root, "proc2");
        Directory.CreateDirectory(proc);
        File.WriteAllLines(Path.Combine(proc, "mountinfo"),
        [
            "20 1 8:2 / / rw,relatime - ext4 /dev/vda2 rw",
            $"31 20 8:2 /db {_root} ro,relatime - ext4 /dev/vda2 rw",
            "32 20 8:2 /other /unrelated rw,relatime - ext4 /dev/vda2 rw"
        ]);

        var text = new SqliteWriteFailureDiagnostics(_dbPath, proc).Describe(RealReadonlyError());

        Assert.Contains($"mount: {_root} options ro,relatime", text);
    }

    [Fact]
    public void Describe_survives_missing_procfs_and_never_throws()
    {
        var text = new SqliteWriteFailureDiagnostics(_dbPath, Path.Combine(_root, "no-such-proc")).Describe(RealReadonlyError());

        Assert.Contains("open handles: n/a", text);
        Assert.Contains("mount: n/a", text);
    }

    private sealed class ListLogger : ILogger<SqliteWriteFailureInterceptor>
    {
        public readonly List<(LogLevel Level, string Message)> Entries = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public void Interceptor_logs_readonly_errors_throttled_and_counts_suppressed()
    {
        var log = new ListLogger();
        var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var sut = new SqliteWriteFailureInterceptor(new SqliteWriteFailureDiagnostics(_dbPath), log, () => now);
        var ex = RealReadonlyError();

        sut.OnFailure(ex);
        sut.OnFailure(ex);
        sut.OnFailure(new InvalidOperationException("outer", ex)); // wrapped, as EF delivers it
        Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Error, log.Entries[0].Level);
        Assert.Contains("0 similar", log.Entries[0].Message);

        now = now.AddMinutes(2);
        sut.OnFailure(ex);
        Assert.Equal(2, log.Entries.Count);
        Assert.Contains("2 similar", log.Entries[1].Message);
    }

    [Fact]
    public void Interceptor_ignores_other_errors_and_swallows_nothing_it_should_not()
    {
        var log = new ListLogger();
        var sut = new SqliteWriteFailureInterceptor(new SqliteWriteFailureDiagnostics(_dbPath), log);

        sut.OnFailure(new SqliteException("constraint", 19));
        sut.OnFailure(new InvalidOperationException("x"));
        sut.OnFailure(null);

        Assert.Empty(log.Entries);
    }
}

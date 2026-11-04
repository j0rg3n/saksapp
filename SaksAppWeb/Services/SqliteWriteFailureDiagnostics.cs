using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SaksAppWeb.Services;

/// <summary>
/// Builds a point-in-time description of everything that could explain SQLite error 8
/// (SQLITE_READONLY): disk space, file state, which handles this process holds on the database
/// and in what mode, and how the volume is mounted. It only reads; it never modifies the database
/// or writes any file. See SPEC.md, "SQLite write-failure diagnostics".
/// </summary>
public sealed class SqliteWriteFailureDiagnostics
{
    private readonly string _dbPath;
    private readonly string _procRoot;

    /// <param name="dbPath">Absolute path of the SQLite database file.</param>
    /// <param name="procRoot">Overridable for tests; "/proc/self" in production.</param>
    public SqliteWriteFailureDiagnostics(string dbPath, string procRoot = "/proc/self")
    {
        _dbPath = Path.GetFullPath(dbPath);
        _procRoot = procRoot;
    }

    public string Describe(SqliteException ex)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"sqlite error {ex.SqliteErrorCode}, extended {ex.SqliteExtendedErrorCode}: {ex.Message}");
        Section(sb, "process", Process);
        Section(sb, "disk", Disk);
        Section(sb, "files", Files);
        Section(sb, "open probe", OpenProbe);
        Section(sb, "open handles", Handles);
        Section(sb, "mount", Mount);
        Section(sb, "backups", Backups);
        return sb.ToString();
    }

    // Each section is isolated: a failure while diagnosing must neither hide the other sections
    // nor mask the original error.
    private static void Section(StringBuilder sb, string name, Func<string> body)
    {
        string text;
        try { text = body(); }
        catch (Exception e) { text = $"unavailable ({e.GetType().Name}: {e.Message})"; }
        sb.Append(name).Append(": ").AppendLine(text);
    }

    private string Process()
    {
        var started = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
        var up = DateTime.UtcNow - started;
        return $"up {up.TotalHours.ToString("F1", CultureInfo.InvariantCulture)} h (started {started:u}), user {Environment.UserName}";
    }

    private string Disk()
    {
        var dir = Path.GetDirectoryName(_dbPath)!;
        var drive = new DriveInfo(dir);
        return $"free {Mb(drive.AvailableFreeSpace)} of {Mb(drive.TotalSize)} at {dir}";
    }

    private string Files()
    {
        var parts = new List<string>();
        foreach (var path in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm", _dbPath + "-journal" })
        {
            var name = Path.GetFileName(path);
            var info = new FileInfo(path);
            if (!info.Exists) { parts.Add($"{name}: missing"); continue; }
            var mode = Convert.ToString((int)info.UnixFileMode, 8);
            parts.Add($"{name}: {info.Length} B, mtime {info.LastWriteTimeUtc:u}, mode {mode}");
        }
        return string.Join("; ", parts);
    }

    // Opens the file for read-write and closes it again without reading or writing anything.
    // Distinguishes "the OS refuses us" from "SQLite refuses us for its own reasons".
    private string OpenProbe()
    {
        try
        {
            using var _ = new FileStream(_dbPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            return "read-write open ok";
        }
        catch (Exception e)
        {
            return $"read-write open failed ({e.GetType().Name}: {e.Message})";
        }
    }

    private string Handles()
    {
        var fdDir = Path.Combine(_procRoot, "fd");
        if (!Directory.Exists(fdDir)) return "n/a (no procfs)";

        var found = new List<string>();
        var total = 0;
        foreach (var fd in Directory.EnumerateFileSystemEntries(fdDir))
        {
            total++;
            string? target;
            try { target = new FileInfo(fd).LinkTarget; }
            catch { continue; }
            if (target is null || !target.StartsWith(_dbPath, StringComparison.Ordinal)) continue;

            var n = Path.GetFileName(fd);
            found.Add($"fd {n} -> {Path.GetFileName(target.Replace(" (deleted)", ""))}"
                      + $" [{AccessMode(n)}{(target.EndsWith(" (deleted)", StringComparison.Ordinal) ? ", DELETED" : "")}]");
        }
        return $"{found.Count} on database files of {total} fds" + (found.Count > 0 ? ": " + string.Join("; ", found) : "");
    }

    private string AccessMode(string fd)
    {
        var info = Path.Combine(_procRoot, "fdinfo", fd);
        if (!File.Exists(info)) return "mode unknown";
        foreach (var line in File.ReadLines(info))
        {
            if (!line.StartsWith("flags:", StringComparison.Ordinal)) continue;
            var octal = line["flags:".Length..].Trim();
            var flags = Convert.ToInt32(octal, 8);
            return (flags & 3) switch { 0 => "read-only", 1 => "write-only", 2 => "read-write", _ => "mode unknown" };
        }
        return "mode unknown";
    }

    private string Mount()
    {
        var mountInfo = Path.Combine(_procRoot, "mountinfo");
        if (!File.Exists(mountInfo)) return "n/a (no mountinfo)";

        string? bestPoint = null, bestOptions = null;
        foreach (var line in File.ReadLines(mountInfo))
        {
            var f = line.Split(' ');
            if (f.Length < 6) continue;
            var point = f[4];
            var isPrefix = _dbPath == point || _dbPath.StartsWith(point.TrimEnd('/') + "/", StringComparison.Ordinal);
            if (isPrefix && (bestPoint is null || point.Length >= bestPoint.Length))
            {
                bestPoint = point;
                bestOptions = f[5];
            }
        }
        return bestPoint is null ? "no mount found" : $"{bestPoint} options {bestOptions}";
    }

    private string Backups()
    {
        var dir = Path.Combine(Path.GetDirectoryName(_dbPath)!, "Backups");
        if (!Directory.Exists(dir)) return "no Backups directory";
        var files = new DirectoryInfo(dir).EnumerateFiles().ToList();
        return $"{files.Count} files, {Mb(files.Sum(f => f.Length))}";
    }

    private static string Mb(long bytes) => $"{(bytes / 1048576d).ToString("F0", CultureInfo.InvariantCulture)} MB";
}

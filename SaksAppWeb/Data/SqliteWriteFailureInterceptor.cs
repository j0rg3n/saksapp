using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SaksAppWeb.Services;

namespace SaksAppWeb.Data;

/// <summary>
/// Observes failed commands and, for SQLite error 8 (SQLITE_READONLY), logs a diagnostic snapshot.
/// Purely observational: the exception is never swallowed or altered. See SPEC.md,
/// "SQLite write-failure diagnostics".
/// </summary>
public sealed class SqliteWriteFailureInterceptor : DbCommandInterceptor
{
    private const int SqliteReadonly = 8;
    private static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);

    private readonly SqliteWriteFailureDiagnostics _diagnostics;
    private readonly ILogger<SqliteWriteFailureInterceptor> _logger;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _gate = new();
    private DateTimeOffset _lastLogged = DateTimeOffset.MinValue;
    private int _suppressed;

    public SqliteWriteFailureInterceptor(
        SqliteWriteFailureDiagnostics diagnostics,
        ILogger<SqliteWriteFailureInterceptor> logger,
        Func<DateTimeOffset>? now = null)
    {
        _diagnostics = diagnostics;
        _logger = logger;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    public override void CommandFailed(DbCommand command, CommandErrorEventData eventData)
    {
        OnFailure(eventData.Exception);
        base.CommandFailed(command, eventData);
    }

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        OnFailure(eventData.Exception);
        return base.CommandFailedAsync(command, eventData, cancellationToken);
    }

    /// <summary>Public for tests. Never throws.</summary>
    public void OnFailure(Exception? exception)
    {
        try
        {
            var sqlite = Find(exception);
            if (sqlite is null) return;

            int suppressed;
            lock (_gate)
            {
                var now = _now();
                if (now - _lastLogged < MinInterval)
                {
                    _suppressed++;
                    return;
                }
                _lastLogged = now;
                suppressed = _suppressed;
                _suppressed = 0;
            }

            _logger.LogError(
                "SQLITE_READONLY on write ({Suppressed} similar failure(s) since the last report). Diagnostic snapshot:\n{Diagnostics}",
                suppressed, _diagnostics.Describe(sqlite));
        }
        catch
        {
            // Diagnostics must never turn into a second failure.
        }
    }

    private static SqliteException? Find(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
            if (e is SqliteException { SqliteErrorCode: SqliteReadonly } s) return s;
        return null;
    }
}

using Xunit;

namespace SaksAppWeb.Tests;

/// <summary>
/// Tests that call <c>SqliteConnection.ClearAllPools()</c> or depend on pool/shared-cache state share
/// a collection that runs alone. The pool is process-wide, so running these in parallel with other
/// classes made <c>DatabaseBackupSharedCacheTests</c> fail about one run in three.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class SqlitePoolCollection
{
    public const string Name = "SQLite pool (serial)";
}

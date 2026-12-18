using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using Xunit;

namespace SaksAppWeb.Tests.Data;

/// <summary>
/// Most tests build their schema with <c>EnsureCreated</c> from the model, while production applies
/// the migrations. These tests keep the two from drifting apart.
/// </summary>
public class ModelAndMigrationTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"migr_{Guid.NewGuid():N}.db");

    private ApplicationDbContext Create() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_dbPath}").Options);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    [Fact]
    public async Task Migrations_ApplyToEmptyDatabase()
    {
        await using var db = Create();
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task ModelHasNoChangesMissingFromMigrations()
    {
        // Fails when an entity or mapping changed without `dotnet ef migrations add`.
        await using var db = Create();
        Assert.False(db.Database.HasPendingModelChanges(),
            "The model differs from the latest migration snapshot: add a migration.");
    }
}

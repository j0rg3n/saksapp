using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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

    [Fact]
    public async Task AvvikTiltakFieldsMigration_OpensExistingAvvikOnly_AndKeepsTheRows()
    {
        await using var db = Create();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("AddPlanItems"); // the schema before the avvik/tiltak fields

        await db.Database.ExecuteSqlRawAsync(@"
            INSERT INTO CaseEvents (CreatedAt, Content, Category, IsDeleted) VALUES
              ('2026-01-01 00:00:00+00:00', 'Eksempel avvik', 'avvik', 0),
              ('2026-01-02 00:00:00+00:00', 'Eksempel tiltak', 'tiltak', 0),
              ('2026-01-03 00:00:00+00:00', 'Eksempel generelt', 'general', 0)");

        await db.Database.MigrateAsync();

        var rows = await db.CaseEvents.AsNoTracking().OrderBy(e => e.Id)
            .Select(e => new { e.Category, e.Status, e.ClosedAtIsEstimate, e.IsRecurring }).ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.Equal("open", rows[0].Status);
        Assert.Null(rows[1].Status);
        Assert.Null(rows[2].Status);
        Assert.All(rows, r => { Assert.False(r.ClosedAtIsEstimate); Assert.False(r.IsRecurring); });
    }
}

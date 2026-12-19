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

    [Fact]
    public async Task AreaTreeMigration_SeedsTheTree_FoldsTheMacroValue_AndMovesPlanItemAreasToLinks()
    {
        await using var db = Create();
        await db.GetService<IMigrator>().MigrateAsync("AddAvvikTiltakFields"); // the schema before the Område tree

        await db.Database.ExecuteSqlRawAsync(@"
            INSERT INTO ClassificationValues (Id, Dimension, Name, SortOrder, IsActive) VALUES
              (1, 'area', 'Fellesareal', 1, 1), (2, 'area', 'Fellesareal (alt!)', 2, 1), (3, 'area', 'Kjeller', 3, 1),
              (4, 'facility', 'Kjeller', 1, 1);
            INSERT INTO CaseEvents (Id, CreatedAt, Content, Category, IsDeleted, Status, ClosedAtIsEstimate, IsRecurring) VALUES
              (1, '2026-01-01 00:00:00+00:00', 'Eksempel A', 'avvik', 0, 'open', 0, 0),
              (2, '2026-01-02 00:00:00+00:00', 'Eksempel B', 'avvik', 0, 'open', 0, 0),
              (3, '2026-01-03 00:00:00+00:00', 'Eksempel C', 'tiltak', 0, NULL, 0, 0);
            INSERT INTO CaseEventClassifications (CaseEventId, ClassificationValueId) VALUES
              (1, 1), (2, 1), (2, 2), (3, 3), (3, 4);
            INSERT INTO PlanItems (Id, Code, Title, Area, IsDeleted) VALUES
              (1, 'V-901', 'Eksempel 1', 'Kjeller', 0), (2, 'V-902', 'Eksempel 2', 'Fellesareal (alt!)', 0),
              (3, 'V-903', 'Eksempel 3', ' Nytt sted ', 0), (4, 'V-904', 'Eksempel 4', NULL, 0), (5, 'V-905', 'Eksempel 5', 'kjeller', 1)");

        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();

        var values = await db.ClassificationValues.AsNoTracking().Where(v => v.Dimension == "area").ToListAsync();
        string? Parent(string name) => values.Single(v => v.Name == name).ParentId is { } p ? values.Single(v => v.Id == p).Name : null;
        Assert.Null(Parent("Fellesarealer"));
        Assert.Equal("Fellesarealer", Parent("Kjeller"));
        Assert.Equal("Fellesarealer", Parent("Oppganger"));
        Assert.Equal("Oppganger", Parent("Trapperom"));
        Assert.Equal("Bakgård", Parent("Sykkelskur"));
        Assert.Equal("Bakgård", Parent("Vaktmesterbod"));
        Assert.Equal("Bygningen utvendig", Parent("Tak"));
        Assert.Equal("Leiligheter", Parent("Balkonger"));
        Assert.Null(Parent("Fortau"));
        Assert.Single(values, v => v.Name == "Kjeller");                       // the existing value was kept, not duplicated
        Assert.Equal(3, values.Single(v => v.Name == "Kjeller").Id);
        Assert.DoesNotContain(values, v => v.Name.StartsWith("Fellesareal ") || v.Name == "Fellesareal");
        Assert.Null((await db.ClassificationValues.AsNoTracking().SingleAsync(v => v.Id == 4)).ParentId); // other lists stay flat

        // Events: the macro values became the folder, and an event that had both has it once
        var folder = values.Single(v => v.Name == "Fellesarealer").Id;
        var tags = await db.CaseEventClassifications.AsNoTracking().ToListAsync();
        Assert.Equal(new[] { folder }, tags.Where(t => t.CaseEventId == 1).Select(t => t.ClassificationValueId));
        Assert.Equal(new[] { folder }, tags.Where(t => t.CaseEventId == 2).Select(t => t.ClassificationValueId));
        Assert.Equal(new[] { 3, 4 }, tags.Where(t => t.CaseEventId == 3).Select(t => t.ClassificationValueId).OrderBy(x => x));

        // Plan items (soft-deleted too): the old text is now a link; unknown text became a top-level value
        string[] AreasOf(int item) => db.PlanItemAreas.IgnoreQueryFilters().Where(a => a.PlanItemId == item)
            .Select(a => a.ClassificationValue.Name).ToArray();
        Assert.Equal(new[] { "Kjeller" }, AreasOf(1));
        Assert.Equal(new[] { "Fellesarealer" }, AreasOf(2));
        Assert.Equal(new[] { "Nytt sted" }, AreasOf(3));
        Assert.Empty(AreasOf(4));
        Assert.Equal(new[] { "Kjeller" }, AreasOf(5));
        Assert.Null(values.Single(v => v.Name == "Nytt sted").ParentId);
    }
}

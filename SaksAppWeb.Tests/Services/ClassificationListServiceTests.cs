using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Services;
using Xunit;

namespace SaksAppWeb.Tests.Services;

public class ClassificationListServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"cls_{Guid.NewGuid():N}.db");
    private readonly ClassificationListService _svc;

    public ClassificationListServiceTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_dbPath}").Options);
        _db.Database.EnsureCreated();
        _svc = new ClassificationListService(_db);
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private static string[] Names(IEnumerable<ClassificationValueRow> rows) => rows.Select(r => r.Value.Name).ToArray();

    [Fact]
    public async Task Add_AppendsInOrder_TrimsTheName_PerList()
    {
        Assert.True((await _svc.AddAsync(ClassificationDimensions.Area, "  Område A ")).Ok);
        Assert.True((await _svc.AddAsync(ClassificationDimensions.Area, "Område B")).Ok);
        Assert.True((await _svc.AddAsync(ClassificationDimensions.Facility, "Anlegg A")).Ok);

        var lists = await _svc.ListAsync();
        Assert.Equal(new[] { "Område A", "Område B" }, Names(lists[ClassificationDimensions.Area]));
        Assert.Equal(new[] { "Anlegg A" }, Names(lists[ClassificationDimensions.Facility]));
        Assert.Empty(lists[ClassificationDimensions.Category]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Add_RejectsBlankNames(string? name)
    {
        Assert.False((await _svc.AddAsync(ClassificationDimensions.Area, name)).Ok);
    }

    [Fact]
    public async Task Add_RejectsTooLongNamesAndUnknownLists()
    {
        Assert.False((await _svc.AddAsync(ClassificationDimensions.Area, new string('x', ClassificationListService.MaxNameLength + 1))).Ok);
        Assert.False((await _svc.AddAsync("nonsense", "Område A")).Ok);
    }

    [Fact]
    public async Task Names_AreUniquePerList_IgnoringCase_IncludingNorwegianLetters()
    {
        await _svc.AddAsync(ClassificationDimensions.Area, "Østre fløy");
        Assert.False((await _svc.AddAsync(ClassificationDimensions.Area, "østre FLØY")).Ok);
        Assert.True((await _svc.AddAsync(ClassificationDimensions.Facility, "Østre fløy")).Ok); // other list
    }

    [Fact]
    public async Task SimilarNames_AreDistinct_AsTheSpecRequires()
    {
        // "Fellesareal" (one area) and "Fellesareal (alt!)" (all common areas) must both be possible.
        Assert.True((await _svc.AddAsync(ClassificationDimensions.Area, "Fellesareal")).Ok);
        Assert.True((await _svc.AddAsync(ClassificationDimensions.Area, "Fellesareal (alt!)")).Ok);
    }

    [Fact]
    public async Task Rename_KeepsTheIdSoEventsFollow_AndChecksUniqueness()
    {
        await _svc.AddAsync(ClassificationDimensions.Area, "Område A");
        await _svc.AddAsync(ClassificationDimensions.Area, "Område B");
        var a = (await _svc.ListAsync())[ClassificationDimensions.Area][0].Value;

        Assert.False((await _svc.RenameAsync(a.Id, "område b")).Ok);
        Assert.True((await _svc.RenameAsync(a.Id, "Område A (rettet)")).Ok);
        Assert.True((await _svc.RenameAsync(a.Id, "Område A (rettet)")).Ok); // renaming to itself is fine

        var after = (await _svc.ListAsync())[ClassificationDimensions.Area][0].Value;
        Assert.Equal(a.Id, after.Id);
        Assert.Equal("Område A (rettet)", after.Name);
    }

    [Fact]
    public async Task Move_SwapsNeighbours_AndStopsAtTheEnds()
    {
        foreach (var n in new[] { "A", "B", "C" }) await _svc.AddAsync(ClassificationDimensions.Category, n);
        var ids = (await _svc.ListAsync())[ClassificationDimensions.Category].Select(r => r.Value.Id).ToArray();

        await _svc.MoveAsync(ids[2], -1);
        Assert.Equal(new[] { "A", "C", "B" }, Names((await _svc.ListAsync())[ClassificationDimensions.Category]));

        await _svc.MoveAsync(ids[0], -1); // already first
        await _svc.MoveAsync(ids[1], 1);  // already last
        Assert.Equal(new[] { "A", "C", "B" }, Names((await _svc.ListAsync())[ClassificationDimensions.Category]));
    }

    [Fact]
    public async Task Deactivate_KeepsTheValueAndItsUsage_AndCanBeReactivated()
    {
        await _svc.AddAsync(ClassificationDimensions.Area, "Område A");
        var v = (await _svc.ListAsync())[ClassificationDimensions.Area][0].Value;
        var e = new CaseEvent { Category = CaseEventCategories.Avvik, Content = "Eksempel" };
        _db.CaseEvents.Add(e);
        await _db.SaveChangesAsync();
        _db.CaseEventClassifications.Add(new CaseEventClassification { CaseEventId = e.Id, ClassificationValueId = v.Id });
        await _db.SaveChangesAsync();

        await _svc.SetActiveAsync(v.Id, false);
        var row = (await _svc.ListAsync())[ClassificationDimensions.Area].Single();
        Assert.False(row.Value.IsActive);
        Assert.Equal(1, row.UsedBy);
        Assert.Equal(1, await _db.CaseEventClassifications.CountAsync());

        await _svc.SetActiveAsync(v.Id, true);
        Assert.True((await _svc.ListAsync())[ClassificationDimensions.Area].Single().Value.IsActive);
    }

    [Fact]
    public async Task UnknownIds_AreReported()
    {
        Assert.False((await _svc.RenameAsync(999, "x")).Ok);
        Assert.False((await _svc.SetActiveAsync(999, false)).Ok);
        Assert.False((await _svc.MoveAsync(999, 1)).Ok);
    }

    // --- Område tree ------------------------------------------------------------------------------------------

    private async Task<int> Area(string name, int? parent = null)
    {
        Assert.True((await _svc.AddAsync(ClassificationDimensions.Area, name, parent)).Ok);
        _db.ChangeTracker.Clear();
        return (await _db.ClassificationValues.SingleAsync(v => v.Name == name)).Id;
    }

    private async Task<List<(string Name, int Depth)>> Tree() =>
        (await _svc.ListAsync())[ClassificationDimensions.Area].Select(r => (r.Value.Name, r.Depth)).ToList();

    [Fact]
    public async Task Tree_ListsDepthFirstWithDepth_AndSiblingsInSortOrder()
    {
        var common = await Area("Fellesarealer");
        var basement = await Area("Kjeller", common);
        await Area("Boder", basement);
        await Area("Loft", common);
        await Area("Fortau");

        Assert.Equal([("Fellesarealer", 0), ("Kjeller", 1), ("Boder", 2), ("Loft", 1), ("Fortau", 0)], await Tree());
        Assert.True((await _svc.ListAsync())[ClassificationDimensions.Area].Single(r => r.Value.Name == "Kjeller").HasChildren);
    }

    [Fact]
    public async Task OnlyOmrådeCanHaveFolders_AndTheFolderMustExist()
    {
        var common = await Area("Fellesarealer");
        Assert.False((await _svc.AddAsync(ClassificationDimensions.Facility, "Brann", common)).Ok);
        Assert.False((await _svc.AddAsync(ClassificationDimensions.Area, "Kjeller", 9999)).Ok);
        Assert.Single((await _svc.ListAsync())[ClassificationDimensions.Area]);
    }

    [Fact]
    public async Task Reparent_MovesAValueWithEverythingInsideIt()
    {
        var common = await Area("Fellesarealer");
        var yard = await Area("Bakgård", common);
        await Area("Sykkelskur", yard);
        var outside = await Area("Utvendig");

        Assert.True((await _svc.ReparentAsync(yard, outside)).Ok);

        Assert.Equal([("Fellesarealer", 0), ("Utvendig", 0), ("Bakgård", 1), ("Sykkelskur", 2)], await Tree());
        Assert.True((await _svc.ReparentAsync(yard, null)).Ok); // back to the top
        Assert.Equal(0, (await Tree()).Single(x => x.Name == "Bakgård").Depth);
    }

    [Fact]
    public async Task Reparent_RefusesCyclesAndUnknownFolders()
    {
        var a = await Area("A");
        var b = await Area("B", a);
        var c = await Area("C", b);

        Assert.False((await _svc.ReparentAsync(a, a)).Ok);   // into itself
        Assert.False((await _svc.ReparentAsync(a, c)).Ok);   // into its own contents
        Assert.False((await _svc.ReparentAsync(b, 9999)).Ok);
        Assert.Equal([("A", 0), ("B", 1), ("C", 2)], await Tree());
    }

    [Fact]
    public async Task MoveUpAndDown_ActsAmongSiblingsOnly()
    {
        var common = await Area("Fellesarealer");
        await Area("Kjeller", common);
        var loft = await Area("Loft", common);
        await Area("Fortau");

        await _svc.MoveAsync(loft, -1);

        Assert.Equal([("Fellesarealer", 0), ("Loft", 1), ("Kjeller", 1), ("Fortau", 0)], await Tree());
        await _svc.MoveAsync(loft, -1); // already first among its siblings: nothing moves into another folder
        Assert.Equal([("Fellesarealer", 0), ("Loft", 1), ("Kjeller", 1), ("Fortau", 0)], await Tree());
    }

    [Fact]
    public async Task NamesStayUniqueAcrossTheWholeTree()
    {
        var common = await Area("Fellesarealer");
        await Area("Kjeller", common);
        Assert.False((await _svc.AddAsync(ClassificationDimensions.Area, "KJELLER")).Ok); // top level, but the name is taken inside a folder
    }

    [Fact]
    public async Task RelatedIds_AreTheValueItsContentsAndItsFolders()
    {
        var common = await Area("Fellesarealer");
        var stairs = await Area("Oppganger", common);
        var a = await Area("Trapperom A", stairs);
        var basement = await Area("Kjeller", common);
        var outside = await Area("Fortau");
        var all = await _db.ClassificationValues.AsNoTracking().ToListAsync();

        Assert.Equal(new[] { common, stairs, a }.OrderBy(x => x), ClassificationTree.RelatedIds(all, a).OrderBy(x => x));        // up
        Assert.Equal(new[] { common, stairs, a, basement }.OrderBy(x => x), ClassificationTree.RelatedIds(all, common).OrderBy(x => x)); // down
        Assert.Equal([outside], ClassificationTree.RelatedIds(all, outside));
        Assert.Empty(ClassificationTree.RelatedIds(all, 9999));
    }
}

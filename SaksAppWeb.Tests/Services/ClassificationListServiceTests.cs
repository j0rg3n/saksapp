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
}

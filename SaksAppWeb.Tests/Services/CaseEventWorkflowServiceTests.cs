using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Services;
using Xunit;

namespace SaksAppWeb.Tests.Services;

public class CaseEventWorkflowServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"wf_{Guid.NewGuid():N}.db");
    private readonly CaseEventWorkflowService _svc;

    public CaseEventWorkflowServiceTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_dbPath}").Options);
        _db.Database.EnsureCreated();
        _svc = new CaseEventWorkflowService(_db);
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private CaseEvent Add(string category, string content = "Eksempel")
    {
        var e = new CaseEvent { Category = category, Content = content, Status = category == CaseEventCategories.Avvik ? CaseEventStatuses.Open : null };
        _db.CaseEvents.Add(e);
        _db.SaveChanges();
        return e;
    }

    // --- Status -------------------------------------------------------------------------------------------

    [Fact]
    public void Close_RequiresADate()
    {
        var a = Add(CaseEventCategories.Avvik);
        var r = CaseEventWorkflowService.Close(a, null, false, "u1");
        Assert.False(r.Ok);
        Assert.Equal(CaseEventStatuses.Open, a.Status);
    }

    [Fact]
    public void Close_RecordsDateEstimateFlagAndUser()
    {
        var a = Add(CaseEventCategories.Avvik);
        var r = CaseEventWorkflowService.Close(a, new DateOnly(2025, 3, 1), true, "u1");
        Assert.True(r.Ok);
        Assert.Equal(CaseEventStatuses.Closed, a.Status);
        Assert.Equal(new DateOnly(2025, 3, 1), a.ClosedAt);
        Assert.True(a.ClosedAtIsEstimate);
        Assert.Equal("u1", a.ClosedByUserId);
    }

    [Fact]
    public void ConfirmClosedAt_ClearsEstimateButKeepsDate()
    {
        var a = Add(CaseEventCategories.Avvik);
        CaseEventWorkflowService.Close(a, new DateOnly(2025, 3, 1), true, null);
        Assert.True(CaseEventWorkflowService.ConfirmClosedAt(a).Ok);
        Assert.False(a.ClosedAtIsEstimate);
        Assert.Equal(new DateOnly(2025, 3, 1), a.ClosedAt);
    }

    [Fact]
    public void Reopen_ClearsClosingData()
    {
        var a = Add(CaseEventCategories.Avvik);
        CaseEventWorkflowService.Close(a, new DateOnly(2025, 3, 1), true, "u1");
        Assert.True(CaseEventWorkflowService.Reopen(a).Ok);
        Assert.Equal(CaseEventStatuses.Open, a.Status);
        Assert.Null(a.ClosedAt);
        Assert.False(a.ClosedAtIsEstimate);
        Assert.Null(a.ClosedByUserId);
    }

    [Fact]
    public void Tiltak_HasNoStatus()
    {
        var t = Add(CaseEventCategories.Tiltak);
        Assert.False(CaseEventWorkflowService.Close(t, new DateOnly(2025, 1, 1), false, null).Ok);
        Assert.False(CaseEventWorkflowService.Reopen(t).Ok);
    }

    // --- Avvik–tiltak pairs -------------------------------------------------------------------------------

    [Fact]
    public async Task Link_IsStoredOnce_AndVisibleFromBothEnds_WhicheverOrderGiven()
    {
        var a = Add(CaseEventCategories.Avvik);
        var t = Add(CaseEventCategories.Tiltak);

        Assert.Equal(LinkResult.Linked, await _svc.LinkAsync(t.Id, a.Id, "u1")); // written from the tiltak end
        Assert.Equal(LinkResult.AlreadyLinked, await _svc.LinkAsync(a.Id, t.Id, "u1")); // same pair from the avvik end

        Assert.Equal(1, await _db.CaseEventRelations.CountAsync());
        Assert.Equal(t.Id, Assert.Single(await _svc.LinkedEventsAsync(a.Id)).Id);
        Assert.Equal(a.Id, Assert.Single(await _svc.LinkedEventsAsync(t.Id)).Id);
    }

    [Fact]
    public async Task Link_RefusesPairsThatAreNotAvvikAndTiltak()
    {
        var a1 = Add(CaseEventCategories.Avvik);
        var a2 = Add(CaseEventCategories.Avvik);
        var t1 = Add(CaseEventCategories.Tiltak);
        var t2 = Add(CaseEventCategories.Tiltak);
        var g = Add(CaseEventCategories.General);

        Assert.Equal(LinkResult.NotAvvikTiltakPair, await _svc.LinkAsync(a1.Id, a2.Id, null));
        Assert.Equal(LinkResult.NotAvvikTiltakPair, await _svc.LinkAsync(t1.Id, t2.Id, null));
        Assert.Equal(LinkResult.NotAvvikTiltakPair, await _svc.LinkAsync(a1.Id, g.Id, null));
        Assert.Equal(LinkResult.NotFound, await _svc.LinkAsync(a1.Id, a1.Id, null));
        Assert.Equal(LinkResult.NotFound, await _svc.LinkAsync(a1.Id, 9999, null));
        Assert.Equal(0, await _db.CaseEventRelations.CountAsync());
    }

    [Fact]
    public async Task OneTiltak_CanAddressSeveralAvvik()
    {
        var t = Add(CaseEventCategories.Tiltak);
        var a1 = Add(CaseEventCategories.Avvik);
        var a2 = Add(CaseEventCategories.Avvik);
        await _svc.LinkAsync(a1.Id, t.Id, null);
        await _svc.LinkAsync(a2.Id, t.Id, null);
        Assert.Equal(2, (await _svc.LinkedEventsAsync(t.Id)).Count);
    }

    [Fact]
    public async Task Unlink_RemovesThePair_FromEitherEnd()
    {
        var a = Add(CaseEventCategories.Avvik);
        var t = Add(CaseEventCategories.Tiltak);
        await _svc.LinkAsync(a.Id, t.Id, null);
        Assert.True(await _svc.UnlinkAsync(t.Id, a.Id));
        Assert.False(await _svc.UnlinkAsync(t.Id, a.Id));
        Assert.Empty(await _svc.LinkedEventsAsync(a.Id));
    }

    [Fact]
    public async Task SoftDeletedEvent_DisappearsFromTheLinkedList()
    {
        var a = Add(CaseEventCategories.Avvik);
        var t = Add(CaseEventCategories.Tiltak);
        await _svc.LinkAsync(a.Id, t.Id, null);
        t.IsDeleted = true;
        await _db.SaveChangesAsync();
        Assert.Empty(await _svc.LinkedEventsAsync(a.Id));
    }

    [Fact]
    public async Task ReminderWanted_OnlyWhenNoTiltakIsLinked()
    {
        var a = Add(CaseEventCategories.Avvik);
        var t = Add(CaseEventCategories.Tiltak);
        Assert.True(await _svc.ShouldRemindAboutTiltakAsync(a.Id));
        await _svc.LinkAsync(a.Id, t.Id, null);
        Assert.False(await _svc.ShouldRemindAboutTiltakAsync(a.Id));
    }

    // --- Classification -----------------------------------------------------------------------------------

    private ClassificationValue Value(string dim, string name, bool active = true)
    {
        var v = new ClassificationValue { Dimension = dim, Name = name, IsActive = active };
        _db.ClassificationValues.Add(v);
        _db.SaveChanges();
        return v;
    }

    [Fact]
    public async Task SetClassification_ReplacesTheSetInThatDimensionOnly()
    {
        var e = Add(CaseEventCategories.Avvik);
        var a1 = Value(ClassificationDimensions.Area, "Område A");
        var a2 = Value(ClassificationDimensions.Area, "Område B");
        var f1 = Value(ClassificationDimensions.Facility, "Anlegg A");

        Assert.True((await _svc.SetClassificationAsync(e.Id, ClassificationDimensions.Facility, [f1.Id])).Ok);
        Assert.True((await _svc.SetClassificationAsync(e.Id, ClassificationDimensions.Area, [a1.Id, a2.Id, a1.Id])).Ok);
        Assert.Equal(3, await _db.CaseEventClassifications.CountAsync());

        Assert.True((await _svc.SetClassificationAsync(e.Id, ClassificationDimensions.Area, [a2.Id])).Ok);
        var left = await _db.CaseEventClassifications.Where(c => c.CaseEventId == e.Id).Select(c => c.ClassificationValueId).ToListAsync();
        Assert.Equal(new[] { a2.Id, f1.Id }.OrderBy(x => x), left.OrderBy(x => x));
    }

    [Fact]
    public async Task SetClassification_RejectsUnknownValuesAndWrongDimension()
    {
        var e = Add(CaseEventCategories.Avvik);
        var f = Value(ClassificationDimensions.Facility, "Anlegg A");
        Assert.False((await _svc.SetClassificationAsync(e.Id, ClassificationDimensions.Area, [f.Id])).Ok);
        Assert.False((await _svc.SetClassificationAsync(e.Id, ClassificationDimensions.Area, [9999])).Ok);
        Assert.Equal(0, await _db.CaseEventClassifications.CountAsync());
    }

    [Fact]
    public async Task InactiveValue_StaysWhereAlreadyUsed_ButCannotBeNewlyPicked()
    {
        var e = Add(CaseEventCategories.Avvik);
        var other = Add(CaseEventCategories.Avvik);
        var v = Value(ClassificationDimensions.Category, "Kategori A");
        await _svc.SetClassificationAsync(e.Id, ClassificationDimensions.Category, [v.Id]);

        v.IsActive = false;
        await _db.SaveChangesAsync();

        Assert.True((await _svc.SetClassificationAsync(e.Id, ClassificationDimensions.Category, [v.Id])).Ok); // unchanged
        Assert.False((await _svc.SetClassificationAsync(other.Id, ClassificationDimensions.Category, [v.Id])).Ok);
    }

    [Fact]
    public void ValueNames_AreUniquePerDimension()
    {
        Value(ClassificationDimensions.Area, "Område A");
        Value(ClassificationDimensions.Facility, "Område A"); // same name, other dimension: fine
        Assert.Throws<DbUpdateException>(() => Value(ClassificationDimensions.Area, "Område A"));
    }
}

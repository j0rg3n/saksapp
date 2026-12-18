using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Controllers;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using Xunit;

namespace SaksAppWeb.Tests.Controllers;

public class PlanControllerTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.db");

    public PlanControllerTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new ApplicationDbContext(options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private ClassificationValue AreaValue(string name, int? parentId = null)
    {
        var v = _db.ClassificationValues.FirstOrDefault(x => x.Dimension == "area" && x.Name == name)
                ?? _db.ClassificationValues.Add(new ClassificationValue { Dimension = "area", Name = name, ParentId = parentId }).Entity;
        _db.SaveChanges();
        return v;
    }

    private PlanItem Add(string code, string title)
    {
        var i = new PlanItem { Code = code, Title = title, Facility = "Anlegg A" };
        i.Areas.Add(new PlanItemArea { ClassificationValue = AreaValue("Område A") });
        _db.PlanItems.Add(i);
        _db.SaveChanges();
        return i;
    }

    [Fact]
    public async Task Index_ListsItemsOrderedByCode_AndFiltersOnQuery()
    {
        Add("V-002", "Eksempel to");
        Add("V-001", "Eksempel én");
        var c = new PlanController(_db);

        var all = Assert.IsType<List<PlanItem>>(Assert.IsType<ViewResult>(await c.Index(null, null)).Model);
        Assert.Equal(new[] { "V-001", "V-002" }, all.Select(x => x.Code));

        var some = Assert.IsType<List<PlanItem>>(Assert.IsType<ViewResult>(await c.Index(null, "to")).Model);
        Assert.Equal("V-002", Assert.Single(some).Code);
    }

    [Fact]
    public async Task Index_Search_IsCaseInsensitive_IncludingNorwegianLetters()
    {
        var i = Add("V-001", "Rehabilitering av ÅPNING");
        i.Areas.Add(new PlanItemArea { ClassificationValue = AreaValue("Ørnen") });
        await _db.SaveChangesAsync();
        Add("V-002", "Annet");
        var c = new PlanController(_db);

        foreach (var q in new[] { "åpning", "ØRNEN", "v-001" })
        {
            var r = Assert.IsType<List<PlanItem>>(Assert.IsType<ViewResult>(await c.Index(null, q)).Model);
            Assert.Equal("V-001", Assert.Single(r).Code);
        }
    }

    [Fact]
    public async Task Index_WithId_LoadsSelectedForPanel()
    {
        var item = Add("V-001", "Eksempel");
        var c = new PlanController(_db);
        var view = Assert.IsType<ViewResult>(await c.Index(item.Id, null));
        Assert.Equal(item.Id, Assert.IsType<PlanItem>(c.ViewBag.Selected).Id);
    }

    [Fact]
    public async Task Details_ShowsDependenciesBothWays()
    {
        var a = Add("V-001", "Først");
        var b = Add("V-002", "Etterpå");
        _db.PlanItemDependencies.Add(new PlanItemDependency { PlanItemId = b.Id, DependsOnPlanItemId = a.Id });
        await _db.SaveChangesAsync();
        var c = new PlanController(_db);

        var forB = Assert.IsType<PlanItem>(Assert.IsType<PartialViewResult>(await c.Details(b.Id)).Model);
        Assert.Equal("V-001", Assert.Single(forB.DependsOn).DependsOnPlanItem.Code);
        var forA = Assert.IsType<PlanItem>(Assert.IsType<PartialViewResult>(await c.Details(a.Id)).Model);
        Assert.Equal("V-002", Assert.Single(forA.RequiredBy).PlanItem.Code);
    }

    [Fact]
    public async Task Details_UnknownId_IsNotFound()
    {
        Assert.IsType<NotFoundResult>(await new PlanController(_db).Details(999));
    }

    [Fact]
    public async Task Cost_ReturnsYearsWithSegments_AndCountsItemsLeftOut()
    {
        var a = Add("V-001", "Med kostnad"); a.NextYear = 2028; a.CostPerTime = 100; a.IntervalCount = 2; a.IntervalUnit = PlanLists.UnitYears;
        var b = Add("V-002", "Uten kostnad"); b.NextYear = 2028;
        await _db.SaveChangesAsync();

        var c = new PlanController(_db);
        var years = Assert.IsAssignableFrom<IReadOnlyList<SaksAppWeb.Services.PlanYearCost>>(
            Assert.IsType<ViewResult>(await c.Cost(2027, 2031)).Model);

        Assert.Equal(new[] { 2027, 2028, 2029, 2030, 2031 }, years.Select(y => y.Year));
        Assert.Equal(new[] { 0m, 100m, 0m, 100m, 0m }, years.Select(y => y.Total));
        Assert.Equal(1, (int)c.ViewBag.Skipped);
    }

    [Fact]
    public async Task Index_ShowsEveryAreaOfAnItem_AndSearchFindsAnyOfThem()
    {
        var i = Add("V-001", "Eksempel");
        i.Areas.Add(new PlanItemArea { ClassificationValue = AreaValue("Loft") });
        await _db.SaveChangesAsync();
        var c = new PlanController(_db);

        var r = Assert.IsType<List<PlanItem>>(Assert.IsType<ViewResult>(await c.Index(null, "loft")).Model);
        Assert.Equal("Loft, Område A", Assert.Single(r).AreaText);
    }
}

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

    private PlanItem Add(string code, string title)
    {
        var i = new PlanItem { Code = code, Title = title, Area = "Område A", Facility = "Anlegg A" };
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
}

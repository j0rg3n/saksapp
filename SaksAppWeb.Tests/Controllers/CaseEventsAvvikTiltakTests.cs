using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Moq;
using SaksAppWeb.Controllers;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Models.ViewModels;
using SaksAppWeb.Services;
using Xunit;

namespace SaksAppWeb.Tests.Controllers;

public class CaseEventsAvvikTiltakTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"cea_{Guid.NewGuid():N}.db");
    private readonly CaseEventsController _controller;

    public CaseEventsAvvikTiltakTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_dbPath}").Options);
        _db.Database.EnsureCreated();

        var display = new Mock<IUserDisplayService>();
        display.Setup(x => x.GetDisplayNamesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, string>());

        _controller = new CaseEventsController(_db, new Mock<IAuditService>().Object, display.Object, new CaseEventWorkflowService(_db));
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-123")]))
        };
        _controller.ControllerContext = new ControllerContext { HttpContext = http };
        _controller.TempData = new TempDataDictionary(http, Mock.Of<ITempDataProvider>());
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private ClassificationValue Value(string dim, string name)
    {
        var v = new ClassificationValue { Dimension = dim, Name = name };
        _db.ClassificationValues.Add(v);
        _db.SaveChanges();
        return v;
    }

    private async Task<CaseEvent> Fresh(int id) => await _db.CaseEvents.AsNoTracking().FirstAsync(e => e.Id == id);

    private async Task<CaseEvent> CreateEvent(string category, Action<CaseEventCreateVm>? tweak = null)
    {
        var vm = new CaseEventCreateVm { Category = category, Content = "Eksempel" };
        tweak?.Invoke(vm);
        Assert.IsType<RedirectToActionResult>(await _controller.Create(vm, CancellationToken.None));
        return await _db.CaseEvents.AsNoTracking().OrderByDescending(e => e.Id).FirstAsync();
    }

    private static CaseEventEditVm EditVm(CaseEvent e) => new()
    {
        Id = e.Id, Category = e.Category, Content = e.Content,
        Status = e.Status ?? CaseEventStatuses.Open, ClosedAt = e.ClosedAt, ClosedAtIsEstimate = e.ClosedAtIsEstimate,
        ProposedSolutions = e.ProposedSolutions, IsRecurring = e.IsRecurring,
    };

    // --- Create -------------------------------------------------------------------------------------------

    [Fact]
    public async Task CreateAvvik_StartsOpen_AndStoresClassificationProposalAndRecurringFlag()
    {
        var a1 = Value(ClassificationDimensions.Area, "Område A");
        var a2 = Value(ClassificationDimensions.Area, "Område B");
        var f = Value(ClassificationDimensions.Facility, "Anlegg A");
        var k = Value(ClassificationDimensions.Category, "Kategori A");

        var e = await CreateEvent(CaseEventCategories.Avvik, vm =>
        {
            vm.AreaIds = [a1.Id, a2.Id]; vm.FacilityIds = [f.Id]; vm.CategoryIds = [k.Id];
            vm.ProposedSolutions = "  Vurder utskifting  "; vm.IsRecurring = true;
        });

        Assert.Equal(CaseEventStatuses.Open, e.Status);
        Assert.Equal("Vurder utskifting", e.ProposedSolutions);
        Assert.True(e.IsRecurring);
        Assert.Equal(4, await _db.CaseEventClassifications.CountAsync(c => c.CaseEventId == e.Id));
    }

    [Fact]
    public async Task CreateTiltak_HasNoStatus_AndIgnoresAvvikOnlyFields_ButKeepsClassification()
    {
        var a = Value(ClassificationDimensions.Area, "Område A");
        var e = await CreateEvent(CaseEventCategories.Tiltak, vm =>
        {
            vm.AreaIds = [a.Id]; vm.ProposedSolutions = "ikke for tiltak"; vm.IsRecurring = true;
        });

        Assert.Null(e.Status);
        Assert.Null(e.ProposedSolutions);
        Assert.False(e.IsRecurring);
        Assert.Equal(1, await _db.CaseEventClassifications.CountAsync(c => c.CaseEventId == e.Id));
    }

    [Fact]
    public async Task CreateGeneral_IsNotClassified()
    {
        var a = Value(ClassificationDimensions.Area, "Område A");
        var e = await CreateEvent(CaseEventCategories.General, vm => vm.AreaIds = [a.Id]);
        Assert.Equal(0, await _db.CaseEventClassifications.CountAsync(c => c.CaseEventId == e.Id));
    }

    [Fact]
    public async Task CreateGet_OffersActiveValuesOnly()
    {
        Value(ClassificationDimensions.Area, "Aktiv");
        var off = Value(ClassificationDimensions.Area, "Gammel");
        off.IsActive = false;
        await _db.SaveChangesAsync();

        var vm = Assert.IsType<CaseEventCreateVm>(Assert.IsType<ViewResult>(await _controller.Create((string?)null, CancellationToken.None)).Model);
        Assert.Equal(new[] { "Aktiv" }, vm.Options[ClassificationDimensions.Area].Select(o => o.Name));
    }

    // --- Closing ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Edit_ClosingWithoutADate_IsRefused_AndNothingIsSaved()
    {
        var e = await CreateEvent(CaseEventCategories.Avvik);
        var vm = EditVm(e); vm.Status = CaseEventStatuses.Closed; vm.ClosedAt = null;

        var result = await _controller.Edit(vm, CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.True(_controller.ModelState.ContainsKey(nameof(CaseEventEditVm.ClosedAt)));
        Assert.Equal(CaseEventStatuses.Open, (await Fresh(e.Id)).Status);
    }

    [Fact]
    public async Task Edit_ClosingWithEstimatedDate_RecordsItAndWhoClosed_AndRemindsAboutTiltak()
    {
        var e = await CreateEvent(CaseEventCategories.Avvik);
        var vm = EditVm(e); vm.Status = CaseEventStatuses.Closed; vm.ClosedAt = new DateOnly(2025, 3, 1); vm.ClosedAtIsEstimate = true;

        Assert.IsType<RedirectToActionResult>(await _controller.Edit(vm, CancellationToken.None));

        var saved = await Fresh(e.Id);
        Assert.Equal(CaseEventStatuses.Closed, saved.Status);
        Assert.Equal(new DateOnly(2025, 3, 1), saved.ClosedAt);
        Assert.True(saved.ClosedAtIsEstimate);
        Assert.Equal("user-123", saved.ClosedByUserId);
        Assert.NotNull(_controller.TempData["Info"]); // non-blocking reminder: no tiltak linked
    }

    [Fact]
    public async Task Edit_ClosingAnAvvikThatHasATiltak_GivesNoReminder()
    {
        var a = await CreateEvent(CaseEventCategories.Avvik);
        var t = await CreateEvent(CaseEventCategories.Tiltak);
        await new CaseEventWorkflowService(_db).LinkAsync(a.Id, t.Id, null);
        var vm = EditVm(a); vm.Status = CaseEventStatuses.Closed; vm.ClosedAt = new DateOnly(2025, 3, 1);

        await _controller.Edit(vm, CancellationToken.None);

        Assert.Null(_controller.TempData["Info"]);
    }

    [Fact]
    public async Task Edit_ConfirmingTheDate_ClearsTheEstimateFlag_AndKeepsWhoClosed()
    {
        var e = await CreateEvent(CaseEventCategories.Avvik);
        var vm = EditVm(e); vm.Status = CaseEventStatuses.Closed; vm.ClosedAt = new DateOnly(2025, 3, 1); vm.ClosedAtIsEstimate = true;
        await _controller.Edit(vm, CancellationToken.None);

        var again = EditVm(await Fresh(e.Id)); again.ClosedAtIsEstimate = false;
        _db.ChangeTracker.Clear();
        await _controller.Edit(again, CancellationToken.None);

        var saved = await Fresh(e.Id);
        Assert.False(saved.ClosedAtIsEstimate);
        Assert.Equal(new DateOnly(2025, 3, 1), saved.ClosedAt);
        Assert.Equal("user-123", saved.ClosedByUserId);
    }

    [Fact]
    public async Task Edit_Reopening_ClearsClosingData()
    {
        var e = await CreateEvent(CaseEventCategories.Avvik);
        var vm = EditVm(e); vm.Status = CaseEventStatuses.Closed; vm.ClosedAt = new DateOnly(2025, 3, 1);
        await _controller.Edit(vm, CancellationToken.None);
        _db.ChangeTracker.Clear();

        var reopen = EditVm(await Fresh(e.Id)); reopen.Status = CaseEventStatuses.Open;
        await _controller.Edit(reopen, CancellationToken.None);

        var saved = await Fresh(e.Id);
        Assert.Equal(CaseEventStatuses.Open, saved.Status);
        Assert.Null(saved.ClosedAt);
        Assert.Null(saved.ClosedByUserId);
    }

    // --- Pairs --------------------------------------------------------------------------------------------

    [Fact]
    public async Task LinkAndUnlink_WorkFromEitherEnd_AndRefuseOtherPairs()
    {
        var a = await CreateEvent(CaseEventCategories.Avvik);
        var t = await CreateEvent(CaseEventCategories.Tiltak);
        var a2 = await CreateEvent(CaseEventCategories.Avvik);

        await _controller.LinkEvent(t.Id, a.Id, CancellationToken.None); // from the tiltak end
        Assert.Equal(1, await _db.CaseEventRelations.CountAsync());

        await _controller.LinkEvent(a.Id, a2.Id, CancellationToken.None); // avvik + avvik
        Assert.Equal(1, await _db.CaseEventRelations.CountAsync());
        Assert.NotNull(_controller.TempData["Error"]);

        await _controller.UnlinkEvent(a.Id, t.Id, CancellationToken.None);
        Assert.Equal(0, await _db.CaseEventRelations.CountAsync());
    }

    [Fact]
    public async Task EditGet_ShowsCounterpartsAndCandidates()
    {
        var a = await CreateEvent(CaseEventCategories.Avvik);
        var t1 = await CreateEvent(CaseEventCategories.Tiltak);
        var t2 = await CreateEvent(CaseEventCategories.Tiltak);
        await new CaseEventWorkflowService(_db).LinkAsync(a.Id, t1.Id, null);

        var vm = Assert.IsType<CaseEventEditVm>(Assert.IsType<ViewResult>(await _controller.Edit(a.Id, CancellationToken.None)).Model);
        Assert.Equal(t1.Id, Assert.Single(vm.Linked).Id);
        Assert.Equal(t2.Id, Assert.Single(vm.LinkCandidates).Id);
    }

    [Fact]
    public async Task Edit_CannotChangeTheKindOfALinkedEvent()
    {
        var a = await CreateEvent(CaseEventCategories.Avvik);
        var t = await CreateEvent(CaseEventCategories.Tiltak);
        await new CaseEventWorkflowService(_db).LinkAsync(a.Id, t.Id, null);

        var vm = EditVm(a); vm.Category = CaseEventCategories.General;
        Assert.IsType<ViewResult>(await _controller.Edit(vm, CancellationToken.None));
        Assert.Equal(CaseEventCategories.Avvik, (await Fresh(a.Id)).Category);
    }

    // --- Index --------------------------------------------------------------------------------------------

    [Fact]
    public async Task Index_RowsCarryStatusClassificationAndCounterparts()
    {
        var area = Value(ClassificationDimensions.Area, "Område A");
        var a = await CreateEvent(CaseEventCategories.Avvik, vm => { vm.AreaIds = [area.Id]; vm.IsRecurring = true; });
        var t = await CreateEvent(CaseEventCategories.Tiltak);
        await new CaseEventWorkflowService(_db).LinkAsync(a.Id, t.Id, null);

        var vm = Assert.IsType<CaseEventIndexVm>(Assert.IsType<ViewResult>(await _controller.Index(null, null, null, CancellationToken.None)).Model);
        var rowA = vm.Events.Single(r => r.Id == a.Id);
        var rowT = vm.Events.Single(r => r.Id == t.Id);
        Assert.Equal("open", rowA.Status);
        Assert.True(rowA.IsRecurring);
        Assert.Equal("Område A", Assert.Single(rowA.Classifications).Name);
        Assert.Equal(t.Id, Assert.Single(rowA.LinkedEvents).Id);
        Assert.Equal(a.Id, Assert.Single(rowT.LinkedEvents).Id);
    }

    [Fact]
    public async Task Index_AvvikViewShowsOpenAvvikByDefault_AndCanShowClosedOrAll()
    {
        var open = await CreateEvent(CaseEventCategories.Avvik);
        var closed = await CreateEvent(CaseEventCategories.Avvik);
        var vm = EditVm(closed); vm.Status = CaseEventStatuses.Closed; vm.ClosedAt = new DateOnly(2025, 3, 1);
        await _controller.Edit(vm, CancellationToken.None);
        _db.ChangeTracker.Clear();
        var tiltak = await CreateEvent(CaseEventCategories.Tiltak);

        async Task<(string ids, string? filter)> View(string? category, string? status)
        {
            var model = Assert.IsType<CaseEventIndexVm>(Assert.IsType<ViewResult>(await _controller.Index(category, status, null, CancellationToken.None)).Model);
            return (string.Join(",", model.Events.Select(e => e.Id).OrderBy(x => x)), model.StatusFilter);
        }

        Assert.Equal(($"{open.Id}", "open"), await View("avvik", null));            // default: open only
        Assert.Equal(($"{open.Id}", "open"), await View("avvik", "nonsense"));      // unknown value falls back to the default
        Assert.Equal(($"{closed.Id}", "closed"), await View("avvik", "closed"));
        Assert.Equal(($"{open.Id},{closed.Id}", "all"), await View("avvik", "all"));

        // Other views are not filtered by status (tiltak have none) and show no status filter
        Assert.Equal(($"{open.Id},{closed.Id},{tiltak.Id}", (string?)null), await View(null, "open"));
        Assert.Equal(($"{tiltak.Id}", (string?)null), await View("tiltak", "closed"));
    }

    // --- The rule that holds on every path that saves events ----------------------------------------------

    [Fact]
    public async Task Save_GivesAvvikAStatus_AndStripsItFromEventsThatAreNoLongerAvvik()
    {
        var general = new CaseEvent { Category = CaseEventCategories.General, Content = "x" };
        _db.CaseEvents.Add(general);
        await _db.SaveChangesAsync();
        Assert.Null(general.Status);

        general.Category = CaseEventCategories.Avvik; // e.g. recategorised from the case page
        await _db.SaveChangesAsync();
        Assert.Equal(CaseEventStatuses.Open, general.Status);

        CaseEventWorkflowService.Close(general, new DateOnly(2025, 1, 1), false, "u");
        general.Category = CaseEventCategories.General;
        await _db.SaveChangesAsync();
        Assert.Null(general.Status);
        Assert.Null(general.ClosedAt);
        Assert.Null(general.ClosedByUserId);
    }

    [Fact]
    public async Task Index_AreaFilter_MatchesAlongTheTree_InBothDirections()
    {
        var common = new ClassificationValue { Dimension = "area", Name = "Fellesarealer" };
        _db.ClassificationValues.Add(common);
        await _db.SaveChangesAsync();
        var basement = new ClassificationValue { Dimension = "area", Name = "Kjeller", ParentId = common.Id };
        var loft = new ClassificationValue { Dimension = "area", Name = "Loft", ParentId = common.Id };
        var outside = new ClassificationValue { Dimension = "area", Name = "Fortau" };
        _db.ClassificationValues.AddRange(basement, loft, outside);
        await _db.SaveChangesAsync();

        async Task<int> Tagged(ClassificationValue v)
        {
            var e = await CreateEvent(CaseEventCategories.Tiltak);
            _db.CaseEventClassifications.Add(new CaseEventClassification { CaseEventId = e.Id, ClassificationValueId = v.Id });
            await _db.SaveChangesAsync();
            return e.Id;
        }
        var inBasement = await Tagged(basement); var inCommon = await Tagged(common); var inLoft = await Tagged(loft); var onPavement = await Tagged(outside);

        async Task<int[]> Ids(int? area)
        {
            var model = Assert.IsType<CaseEventIndexVm>(Assert.IsType<ViewResult>(await _controller.Index(null, null, area, CancellationToken.None)).Model);
            return model.Events.Select(e => e.Id).OrderBy(x => x).ToArray();
        }

        Assert.Equal(new[] { inBasement, inCommon, inLoft, onPavement }.OrderBy(x => x), await Ids(null));
        Assert.Equal(new[] { inBasement, inCommon, inLoft }.OrderBy(x => x), await Ids(common.Id)); // the folder finds what is inside it
        Assert.Equal(new[] { inBasement, inCommon }.OrderBy(x => x), await Ids(basement.Id));       // an area also finds items tagged with its folder
        Assert.Equal(new[] { onPavement }, await Ids(outside.Id));
        Assert.Equal(4, (await Ids(9999)).Length);                                                  // unknown filter value: no filter
    }
}

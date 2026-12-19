using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Services;
using Xunit;
using static SaksAppWeb.Tests.TestXlsx;

namespace SaksAppWeb.Tests.Services;

public class PlanSheetParserTests
{
    private static PlanSheet Parse(byte[] book)
    {
        using var ms = new MemoryStream(book);
        return PlanSheetParser.Parse(XlsxReader.ReadSheet(ms, PlanSheetParser.DefaultSheetName));
    }

    [Fact]
    public void ReadsColumnsByHeader_PriceYearFromTheCostHeader_AndIgnoresNotesUnderTheTable()
    {
        var sheet = Parse(PlanBook(
            PlanRow("V-001", area: "Kjeller, Loft", dependsOn: "V-002, V-003", events: "307, 308", cost: 15, interval: 7, last: 2019, next: 2028),
            [new Str("Notat under tabellen"), null, null]));

        Assert.Empty(sheet.Problems);
        Assert.Equal(2026, sheet.PriceYear);
        var row = Assert.Single(sheet.Rows);
        Assert.Equal(["Kjeller", "Loft"], row.Areas);
        Assert.Equal(["V-002", "V-003"], row.DependsOn);
        Assert.Equal([307, 308], row.EventIds);
        Assert.Equal(15, row.Cost!.Number);
    }

    [Fact]
    public void ARowWithATitleButNoId_IsAProblem_NotSilentlyDropped()
    {
        var blank = PlanRow("V-001").ToList(); blank[0] = null;
        Assert.Contains(Parse(PlanBook(blank)).Problems, p => p.Contains("(tom)"));
    }

    [Fact]
    public void SumRowsAndNotesUnderTheTable_AreIgnored()
    {
        var sum = PlanRow("V-001", title: "Sum per år", area: null, facility: null, type: null, by: null, trigger: null).ToList(); sum[0] = null;
        var result = Parse(PlanBook(PlanRow("V-001"), sum));
        Assert.Empty(result.Problems);
        Assert.Single(result.Rows);
    }

    [Fact]
    public void InvalidIdAndMissingColumns_AreProblems()
    {
        Assert.Contains(Parse(PlanBook(PlanRow("X-1"))).Problems, p => p.Contains("X-1"));
        var noCost = Build("Vedlikeholdsplan", [[new Str("ID"), new Str("Tiltak")], [new Str("V-001"), new Str("A")]]);
        Assert.Contains(Parse(noCost).Problems, p => p.Contains("Område"));
    }

    [Theory]
    [InlineData(7, 7, "years")]
    [InlineData(1, 1, "years")]
    [InlineData(0.25, 3, "months")]
    [InlineData(0.5, 6, "months")]
    [InlineData(1.5, 18, "months")]
    [InlineData(0.02, 1, "weeks")]
    public void IntervalsInYears_BecomeYearsMonthsOrWeeks(double years, int count, string unit)
    {
        var (c, u) = PlanImportService.ReadInterval(new XlsxCell(years.ToString(System.Globalization.CultureInfo.InvariantCulture), years, false), _ => { });
        Assert.Equal((count, unit), (c, u));
    }
}

public class PlanImportServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"pi_{Guid.NewGuid():N}.db");
    private readonly PlanImportService _svc;

    public PlanImportServiceTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_dbPath}").Options);
        _db.Database.EnsureCreated();
        _svc = new PlanImportService(_db, new ClassificationListService(_db));
        AddArea("Fellesarealer"); AddArea("Kjeller"); AddArea("Loft");
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private void AddArea(string name) { _db.ClassificationValues.Add(new ClassificationValue { Dimension = "area", Name = name }); _db.SaveChanges(); }
    private int AddEvent(string category) { var e = new CaseEvent { Category = category, Content = "Eksempel" }; _db.CaseEvents.Add(e); _db.SaveChanges(); return e.Id; }

    private static PlanSheet Sheet(params IReadOnlyList<Cell?>[] rows)
    {
        using var ms = new MemoryStream(PlanBook(rows));
        return PlanSheetParser.Parse(XlsxReader.ReadSheet(ms, PlanSheetParser.DefaultSheetName));
    }

    // --- Plan (dry run) ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Plan_ChangesNothing_AndCountsWhatWouldHappen()
    {
        var plan = await _svc.PlanAsync(Sheet(PlanRow("V-001", cost: 10, next: 2027), PlanRow("V-002", dependsOn: "V-001", cost: 5, next: 2028)));

        Assert.False(plan.HasBlocking);
        Assert.Equal((2, 0, 1), (plan.New, plan.Existing, plan.Dependencies));
        Assert.Empty(_db.PlanItems);
        Assert.Empty(_db.PlanSettings);
    }

    [Fact]
    public async Task Plan_SkipsUtgår_HoldsBackDuplikat_AndWarnsAboutDependenciesOnThem()
    {
        var plan = await _svc.PlanAsync(Sheet(
            PlanRow("V-001", trigger: "Utgår"), PlanRow("V-002", trigger: "Duplikat?"), PlanRow("V-003", dependsOn: "V-001, V-002")));

        Assert.Equal((1, 1, 1), (plan.Skipped, plan.HeldBack, plan.Items.Count));
        Assert.Empty(plan.Items.Single().DependsOn);
        Assert.Equal(2, plan.Issues.Count(i => i.Message.Contains("Må utføres etter")));
    }

    [Fact]
    public async Task Plan_NormalisesPerformedBy_AndMovesAnUnknownTriggerIntoTheComment()
    {
        var plan = await _svc.PlanAsync(Sheet(
            PlanRow("V-001", by: "Dugnad (vår)", trigger: "fordeles styremøte i januar"),
            PlanRow("V-002", by: "Ukjent aktør", trigger: "Ukjent trigger", comment: "Gammel kommentar"),
            PlanRow("V-003", trigger: null)));

        var a = plan.Items.Single(i => i.Code == "V-001");
        Assert.Equal(("Dugnad vår", "Fordeles styremøte i januar"), (a.PerformedBy, a.Trigger));
        var b = plan.Items.Single(i => i.Code == "V-002");
        Assert.Null(b.PerformedBy); Assert.Null(b.Trigger);
        Assert.Equal("Opprinnelig trigger: «Ukjent trigger». Gammel kommentar", b.Comment);
        Assert.Null(plan.Items.Single(i => i.Code == "V-003").Trigger); // empty means not yet decided
    }

    [Fact]
    public async Task Plan_ComputesMissingNextYear_ButKeepsAWrittenOne()
    {
        var plan = await _svc.PlanAsync(Sheet(
            PlanRow("V-001", last: 2025, interval: 7), PlanRow("V-002", last: 2019, interval: 7, next: 2035), PlanRow("V-003", last: 2000, interval: 5)));

        Assert.Equal(2032, plan.Items[0].NextYear);   // 2025 + 7
        Assert.Equal(2035, plan.Items[1].NextYear);   // as written
        Assert.Equal(2027, plan.Items[2].NextYear);   // 2005 is in the past: never earlier than the next plan year (price year + 1)
        Assert.Equal(2, plan.NextYearComputed);
    }

    [Fact]
    public async Task Plan_AnUncertainYearLikeTwentyTwentyEightQuestionMark_IsReadAsThatYear()
    {
        using var ms = new MemoryStream(Build("Vedlikeholdsplan", new[] { (IReadOnlyList<Cell?>)PlanHeader.Select(h => (Cell?)new Str(h)).ToList(),
            PlanRow("V-001").Select((c, i) => i == 13 ? new Str("2028?") : c).ToList() }));
        var plan = await _svc.PlanAsync(PlanSheetParser.Parse(XlsxReader.ReadSheet(ms, "Vedlikeholdsplan")));

        Assert.Equal(2028, plan.Items.Single().NextYear);
        Assert.Contains(plan.Issues, i => i.Severity == ImportSeverity.Info && i.Message.Contains("usikkert"));
    }

    [Fact]
    public async Task Plan_ReadsOmrådeSetsWithTheOldMacroNames_AndOffersUnknownOnes()
    {
        var plan = await _svc.PlanAsync(Sheet(PlanRow("V-001", area: "Fellesareal (alt!)"), PlanRow("V-002", area: "Kjeller, Loft, Nytt rom")));

        Assert.Equal(["Fellesarealer"], plan.Items[0].AreaNames);
        var unknown = Assert.Single(plan.UnknownAreas);
        Assert.Equal("Nytt rom", unknown.Name);
    }

    [Fact]
    public async Task Plan_EventLinksOnlyToExistingAvvikAndTiltak()
    {
        var avvik = AddEvent("avvik"); var general = AddEvent("general");
        var plan = await _svc.PlanAsync(Sheet(PlanRow("V-001", events: $"{avvik}, {general}, 9999")));

        Assert.Equal([avvik], plan.Items.Single().EventIds);
        Assert.Equal(2, plan.Issues.Count(i => i.Message.Contains("Avvik-ref")));
    }

    [Fact]
    public async Task Plan_ADifferentPriceYearThanTheExistingPlan_Blocks()
    {
        _db.PlanSettings.Add(new PlanSettings { PriceYear = 2025 });
        _db.PlanItems.Add(new PlanItem { Code = "V-900", Title = "Eksempel" });
        _db.SaveChanges();

        Assert.True((await _svc.PlanAsync(Sheet(PlanRow("V-001")))).HasBlocking);
    }

    [Fact]
    public async Task Plan_DuplicateIdsInTheSheet_Block()
    {
        Assert.True((await _svc.PlanAsync(Sheet(PlanRow("V-001"), PlanRow("V-001")))).HasBlocking);
    }

    // --- Apply ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Apply_StoresItemsWithAreasDependenciesLinksAndThePriceYear()
    {
        var avvik = AddEvent("avvik");
        var sheet = Sheet(
            PlanRow("V-001", title: "Tak", area: "Kjeller, Loft", cost: 15, interval: 7, last: 2019, next: 2028, priority: 3, risk: "R-001", supplier: "Leverandør A", basis: "Estimat", events: $"{avvik}"),
            PlanRow("V-002", title: "Etter tak", dependsOn: "V-001", cost: 0, interval: 0.25, next: 2027));

        var r = await _svc.ApplyAsync(sheet, [], overwrite: false);

        Assert.True(r.Ok, r.Error);
        Assert.Equal((2, 0, 1, 1), (r.Created, r.Updated, r.Dependencies, r.EventLinks));
        _db.ChangeTracker.Clear();
        var roof = await _db.PlanItems.Include(p => p.Areas).ThenInclude(a => a.ClassificationValue).Include(p => p.Events).SingleAsync(p => p.Code == "V-001");
        Assert.Equal(("Tak", 15m, 2028, 3, "R-001"), (roof.Title, roof.CostPerTime, roof.NextYear, roof.Priority, roof.RiskRef));
        Assert.Equal(("years", 7), (roof.IntervalUnit, roof.IntervalCount));
        Assert.Equal("Kjeller, Loft", roof.AreaText);
        Assert.Equal(avvik, Assert.Single(roof.Events).CaseEventId);
        var next = await _db.PlanItems.SingleAsync(p => p.Code == "V-002");
        Assert.Equal(("months", 3), (next.IntervalUnit, next.IntervalCount));
        Assert.Equal(roof.Id, (await _db.PlanItemDependencies.SingleAsync()).DependsOnPlanItemId);
        Assert.Equal(2026, (await _db.PlanSettings.SingleAsync()).PriceYear);
    }

    [Fact]
    public async Task Apply_LeavesExistingIdsAlone_UnlessToldToOverwrite()
    {
        await _svc.ApplyAsync(Sheet(PlanRow("V-001", title: "Første")), [], false);

        var again = await _svc.ApplyAsync(Sheet(PlanRow("V-001", title: "Endret", area: "Loft")), [], false);
        Assert.Equal((0, 0, 1), (again.Created, again.Updated, again.SkippedExisting));
        _db.ChangeTracker.Clear();
        Assert.Equal("Første", (await _db.PlanItems.SingleAsync()).Title);

        var over = await _svc.ApplyAsync(Sheet(PlanRow("V-001", title: "Endret", area: "Loft")), [], true);
        Assert.Equal((0, 1), (over.Created, over.Updated));
        _db.ChangeTracker.Clear();
        var item = await _db.PlanItems.Include(p => p.Areas).ThenInclude(a => a.ClassificationValue).SingleAsync();
        Assert.Equal(("Endret", "Loft"), (item.Title, item.AreaText));
        Assert.Single(await _db.PlanItems.ToListAsync());
    }

    [Fact]
    public async Task Apply_Overwrite_KeepsExistingRiskLinks()
    {
        await _svc.ApplyAsync(Sheet(PlanRow("V-001", risk: "R-001")), [], false);
        var risk = new RiskItem { Code = "R-001", Title = "Eksempel" };
        _db.RiskItems.Add(risk); _db.SaveChanges();
        await RiskLinker.RelinkAsync(_db);
        // a link made by hand in the app, not named in the sheet
        var other = new RiskItem { Code = "R-002", Title = "Annen" };
        _db.RiskItems.Add(other); _db.SaveChanges();
        var plan = _db.PlanItems.Single(); _db.PlanItemRisks.Add(new PlanItemRisk { PlanItemId = plan.Id, RiskItemId = other.Id }); _db.SaveChanges();

        await _svc.ApplyAsync(Sheet(PlanRow("V-001", risk: "R-001")), [], overwrite: true);

        _db.ChangeTracker.Clear();
        Assert.Equal(2, await _db.PlanItemRisks.CountAsync());
    }

    [Fact]
    public async Task Apply_CreatesUnknownOmrådeOnlyWhenAskedTo()
    {
        var sheet = Sheet(PlanRow("V-001", area: "Nytt rom, Kjeller"), PlanRow("V-002", area: "Annet rom"));

        var r = await _svc.ApplyAsync(sheet, ["Nytt rom"], false);

        Assert.True(r.Ok);
        Assert.Equal(1, r.AreasCreated);
        _db.ChangeTracker.Clear();
        Assert.DoesNotContain(await _db.ClassificationValues.ToListAsync(), v => v.Name == "Annet rom");
        var v1 = await _db.PlanItems.Include(p => p.Areas).ThenInclude(a => a.ClassificationValue).SingleAsync(p => p.Code == "V-001");
        Assert.Equal("Kjeller, Nytt rom", v1.AreaText);
        Assert.Empty((await _db.PlanItems.Include(p => p.Areas).SingleAsync(p => p.Code == "V-002")).Areas);
    }

    [Fact]
    public async Task Apply_WhileSomethingBlocks_ChangesNothing()
    {
        var r = await _svc.ApplyAsync(Sheet(PlanRow("V-001"), PlanRow("V-001")), [], false);
        Assert.False(r.Ok);
        Assert.Empty(_db.PlanItems);
    }
}

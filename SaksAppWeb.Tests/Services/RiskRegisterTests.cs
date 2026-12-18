using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Services;
using Xunit;
using static SaksAppWeb.Tests.TestXlsx;

namespace SaksAppWeb.Tests.Services;

public class RiskScoringTests
{
    [Theory]
    [InlineData(2, 3, 6, "Høy")]
    [InlineData(3, 2, 6, "Høy")]
    [InlineData(1, 3, 3, "Middels")]
    [InlineData(2, 2, 4, "Middels")]
    [InlineData(1, 2, 2, "Lav")]
    [InlineData(1, 1, 1, "Lav")]
    public void ScoreIsProbabilityTimesConsequence_AndPriorityFollowsTheScore(int p, int c, int score, string priority)
    {
        var r = new RiskItem { Probability = p, Consequence = c };
        Assert.Equal((score, priority), (r.Score, r.Priority));
    }

    [Fact]
    public void WithoutBothValues_TheRiskIsNotAssessed()
    {
        Assert.Null(new RiskItem { Probability = 2 }.Score);
        Assert.Null(new RiskItem { Consequence = 2 }.Priority);
    }

    [Theory]
    [InlineData("R-001, R-014 og r-020", new[] { "R-001", "R-014", "R-020" })]
    [InlineData("Ingen", new string[0])]
    [InlineData("R-001; R-001", new[] { "R-001" })]
    public void RiskCodesAreFoundInPlanText(string text, string[] expected) =>
        Assert.Equal(expected, RiskLinker.CodesIn(text).ToArray());
}

public class RiskImportServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ri_{Guid.NewGuid():N}.db");
    private readonly RiskImportService _svc;

    public RiskImportServiceTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_dbPath}").Options);
        _db.Database.EnsureCreated();
        _svc = new RiskImportService(_db, new ClassificationListService(_db));
        Add("area", "Fellesarealer"); Add("area", "Kjeller"); Add("category", "Brann"); Add("category", "Ulykke");
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private void Add(string dim, string name) { _db.ClassificationValues.Add(new ClassificationValue { Dimension = dim, Name = name }); _db.SaveChanges(); }

    private static RiskSheet Sheet(params IReadOnlyList<Cell?>[] rows)
    {
        using var ms = new MemoryStream(RiskBook(rows));
        return RiskSheetParser.Parse(XlsxReader.ReadSheet(ms, RiskSheetParser.DefaultSheetName));
    }

    [Fact]
    public void Parser_FindsColumnsByHeader_IgnoringTheDropdownListColumnsAndNotes()
    {
        var sheet = Sheet(RiskRow("R-001", area: "Kjeller, Loft", lastAssessed: "2026-04-05"), [new Str("Notat"), null]);
        Assert.Empty(sheet.Problems);
        var row = Assert.Single(sheet.Rows);
        Assert.Equal(["Kjeller", "Loft"], row.Areas);
        Assert.Equal(new DateOnly(2026, 4, 5), row.LastAssessed);
        Assert.Equal("Kontrollregime", row.Actions);
    }

    [Fact]
    public async Task Plan_ChangesNothing_ListsUnknownValues_AndWarnsAboutProblems()
    {
        var plan = await _svc.PlanAsync(Sheet(
            RiskRow("R-001"),
            RiskRow("R-002", category: "Nytt", area: "Fellesareal (alt!), Rom X", probability: 5, status: "Feil"),
            RiskRow("R-003", status: null, change: "Slås sammen med R-001"),
            RiskRow("R-004", category: "Brann, Ulykke")));

        Assert.False(plan.HasBlocking);
        Assert.Equal(4, plan.New);
        Assert.Empty(_db.RiskItems);
        Assert.Contains(plan.UnknownValues, u => u.Dimension == "category" && u.Name == "Nytt");
        Assert.Contains(plan.UnknownValues, u => u.Dimension == "area" && u.Name == "Rom X");
        Assert.DoesNotContain(plan.UnknownValues, u => u.Name.StartsWith("Fellesareal"));  // the old macro name is an alias
        Assert.Contains(plan.Issues, i => i.Message.Contains("Sannsynlighet"));
        Assert.Contains(plan.Issues, i => i.Message.Contains("Status «Feil»"));
        Assert.Contains(plan.Issues, i => i.Message.Contains("Slås sammen"));
        Assert.Contains(plan.Issues, i => i.Message.Contains("Flere kategorier"));
    }

    [Fact]
    public async Task Apply_StoresTheRisk_AndLinksPlanItemsWhoseRiskRefNamesIt_InEitherOrder()
    {
        _db.PlanItems.Add(new PlanItem { Code = "V-001", Title = "Eksempel", RiskRef = "R-001, R-099" });
        _db.SaveChanges();

        var r = await _svc.ApplyAsync(Sheet(RiskRow("R-001", area: "Kjeller, Fellesareal (alt!)", probability: 2, consequence: 3, lastAssessed: "2026-04-05")), [], false);

        Assert.True(r.Ok, r.Error);
        Assert.Equal((1, 1), (r.Created, r.PlanLinks));
        _db.ChangeTracker.Clear();
        var risk = await _db.RiskItems.Include(x => x.Category).Include(x => x.Areas).ThenInclude(a => a.ClassificationValue).SingleAsync();
        Assert.Equal(("Brann", "Fellesarealer, Kjeller", 6, "Høy"), (risk.Category!.Name, risk.AreaText, risk.Score, risk.Priority));
        Assert.Equal(new DateOnly(2026, 4, 5), risk.LastAssessed);
        Assert.Equal(risk.Id, (await _db.PlanItemRisks.SingleAsync()).RiskItemId);   // R-099 has no register row: text only
    }

    [Fact]
    public async Task Apply_PlanImportedFirst_ThenTheRegister_StillLinks_AndRerunDoesNotDuplicate()
    {
        _db.PlanItems.Add(new PlanItem { Code = "V-001", Title = "Eksempel", RiskRef = "R-001" });
        _db.SaveChanges();
        var sheet = Sheet(RiskRow("R-001"));
        await _svc.ApplyAsync(sheet, [], false);
        var again = await _svc.ApplyAsync(sheet, [], overwrite: true);

        Assert.Equal(0, again.PlanLinks);
        Assert.Equal(1, again.Updated);
        Assert.Single(await _db.PlanItemRisks.ToListAsync());
    }

    [Fact]
    public async Task Apply_LeavesExistingIdsAlone_UnlessToldToOverwrite_AndCreatesOnlyTickedValues()
    {
        await _svc.ApplyAsync(Sheet(RiskRow("R-001", title: "Første")), [], false);
        var again = await _svc.ApplyAsync(Sheet(RiskRow("R-001", title: "Endret"), RiskRow("R-002", category: "Nytt", area: "Rom X")), ["category|Nytt"], false);

        Assert.Equal((1, 0, 1, 1), (again.Created, again.Updated, again.SkippedExisting, again.ValuesCreated));
        _db.ChangeTracker.Clear();
        Assert.Equal("Første", (await _db.RiskItems.SingleAsync(r => r.Code == "R-001")).Title);
        var two = await _db.RiskItems.Include(r => r.Category).Include(r => r.Areas).SingleAsync(r => r.Code == "R-002");
        Assert.Equal("Nytt", two.Category!.Name);
        Assert.Empty(two.Areas);   // Rom X was not ticked
        Assert.DoesNotContain(await _db.ClassificationValues.ToListAsync(), v => v.Name == "Rom X");
    }

    [Fact]
    public async Task Apply_DuplicateIdsInTheSheet_BlockAndChangeNothing()
    {
        var r = await _svc.ApplyAsync(Sheet(RiskRow("R-001"), RiskRow("R-001")), [], false);
        Assert.False(r.Ok);
        Assert.Empty(_db.RiskItems);
    }
}

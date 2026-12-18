using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Services;
using Xunit;
using static SaksAppWeb.Tests.TestXlsx;

namespace SaksAppWeb.Tests.Services;

public class XlsxReaderTests
{
    [Fact]
    public void ReadsSharedAndInlineStringsNumbersAndDates()
    {
        foreach (var inline in new[] { false, true })
        {
            var bytes = Build("Ark", [[new Str("Tekst"), new Num(12), new Date(45000)]], inline);
            using var ms = new MemoryStream(bytes);
            var sheet = XlsxReader.ReadSheet(ms, "ark"); // sheet names match ignoring case

            var row = Assert.Single(sheet.Rows);
            Assert.Equal("Tekst", row.Cells[1].Text);
            Assert.Equal(12, row.Cells[2].Number);
            Assert.False(row.Cells[2].IsDate);
            Assert.True(row.Cells[3].IsDate);
            Assert.Equal(new DateTime(2023, 3, 15), sheet.ToDate(row.Cells[3].Number!.Value));
        }
    }

    [Fact]
    public void MissingSheet_NamesTheSheetsThatExist()
    {
        using var ms = new MemoryStream(Build("Ark", [[new Str("x")]]));
        var ex = Assert.Throws<XlsxException>(() => XlsxReader.ReadSheet(ms, "Finnes ikke"));
        Assert.Contains("«Ark»", ex.Message);
    }

    [Fact]
    public void NotAnXlsx_GivesAReadableError()
    {
        using var ms = new MemoryStream("dette er ikke en zip"u8.ToArray());
        Assert.Throws<XlsxException>(() => XlsxReader.ReadSheet(ms, "Ark"));
    }

    [Fact]
    public void XmlWithADoctype_IsRefused()
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry("xl/workbook.xml").Open());
            w.Write("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a \"b\">]><workbook/>");
        }
        ms.Position = 0;
        Assert.Throws<XlsxException>(() => XlsxReader.SheetNames(ms));
    }
}

public class ReviewSheetParserTests
{
    private static ReviewSheet Parse(byte[] book)
    {
        using var ms = new MemoryStream(book);
        return ReviewSheetParser.Parse(XlsxReader.ReadSheet(ms, ReviewSheetParser.DefaultSheetName));
    }

    [Fact]
    public void ReadsColumnsByHeaderText_IncludingTheMisspeltStatusHeader()
    {
        var sheet = Parse(ReviewBook(ReviewRow(12, "avvik", "Område A, Område B", "Anlegg A", "Kategori A, Kategori B", "Forslag", "13, 14", "Nei")));

        Assert.Empty(sheet.Problems);
        var row = Assert.Single(sheet.Rows);
        Assert.Equal(12, row.EventId);
        Assert.Equal(["Område A", "Område B"], row.Areas);
        Assert.Equal(["Kategori A", "Kategori B"], row.Kategorier);
        Assert.Equal("Forslag", row.ProposedSolutions);
        Assert.Equal([13, 14], row.PairedIds);
        Assert.Equal("Nei", row.StatusText);
    }

    [Fact]
    public void IdsAndPairedIdsMayBeWrittenAsDecimals()
    {
        var row = Assert.Single(Parse(ReviewBook(ReviewRow(5, "tiltak", paired: "7.0;8.0"))).Rows);
        Assert.Equal(5, row.EventId);
        Assert.Equal([7, 8], row.PairedIds);
    }

    [Fact]
    public void UnreadablePairingCell_IsReportedNotGuessed()
    {
        var row = Assert.Single(Parse(ReviewBook(ReviewRow(5, "tiltak", paired: "7, abc"))).Rows);
        Assert.Equal([7], row.PairedIds);
        Assert.Contains("abc", row.PairedProblem);
    }

    [Fact]
    public void ClosingDate_AcceptsDateCellsIsoTextAndNorwegianText_AndReadsYearOrMonthAsFirstDay()
    {
        DateOnly? D(Cell c) => Assert.Single(Parse(ReviewBook(ReviewRow(1, "avvik", status: "Ja", closed: c))).Rows).ClosedAt;
        ReviewRow R(Cell c) => Assert.Single(Parse(ReviewBook(ReviewRow(1, "avvik", status: "Ja", closed: c))).Rows);

        Assert.Equal(new DateOnly(2023, 3, 15), D(new Date(45000)));
        Assert.Equal(new DateOnly(2025, 3, 1), D(new Str("2025-03-01")));
        Assert.Equal(new DateOnly(2025, 3, 1), D(new Str("01.03.2025")));
        Assert.Equal(new DateOnly(2024, 1, 1), D(new Str("2024")));
        Assert.NotNull(R(new Str("2024")).ClosedAtNote);
        Assert.Equal(new DateOnly(2024, 5, 1), D(new Str("05.2024")));
        Assert.Null(D(new Str("snart")));
        Assert.NotNull(R(new Str("snart")).ClosedAtProblem);
    }

    [Fact]
    public void MissingColumn_IsAProblemForTheWholeFile()
    {
        var book = Build("1 Avviksregister", [[new Str("Id"), new Str("Category")], [new Num(1), new Str("avvik")]]);
        var sheet = Parse(book);
        Assert.NotEmpty(sheet.Problems);
        Assert.Empty(sheet.Rows);
    }

    [Fact]
    public void BlankRowsAreNotDataRows()
    {
        var sheet = Parse(ReviewBook(ReviewRow(1, "avvik", status: "Nei"), [null, null, null]));
        Assert.Single(sheet.Rows);
    }
}

public class ReviewImportServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ri_{Guid.NewGuid():N}.db");
    private readonly ReviewImportService _svc;
    private readonly CaseEventWorkflowService _wf;

    public ReviewImportServiceTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_dbPath}").Options);
        _db.Database.EnsureCreated();
        _wf = new CaseEventWorkflowService(_db);
        _svc = new ReviewImportService(_db, _wf, new ClassificationListService(_db));
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private int AddEvent(string category)
    {
        var e = new CaseEvent { Category = category, Content = "Eksempel" };
        _db.CaseEvents.Add(e);
        _db.SaveChanges();
        return e.Id;
    }

    private void AddValue(string dimension, string name) { _db.ClassificationValues.Add(new ClassificationValue { Dimension = dimension, Name = name }); _db.SaveChanges(); }

    private static ReviewSheet Sheet(params IReadOnlyList<Cell?>[] rows)
    {
        using var ms = new MemoryStream(ReviewBook(rows));
        return ReviewSheetParser.Parse(XlsxReader.ReadSheet(ms, ReviewSheetParser.DefaultSheetName));
    }

    // --- Plan (dry run) ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Plan_ChangesNothing()
    {
        var a = AddEvent("avvik"); var t = AddEvent("tiltak");
        AddValue("area", "Område A");
        var plan = await _svc.PlanAsync(Sheet(ReviewRow(a, "avvik", area: "Område A", paired: $"{t}", status: "Gjentagende"), ReviewRow(t, "tiltak")));

        Assert.Equal(2, plan.MatchedRows);
        Assert.Single(plan.NewPairs);
        _db.ChangeTracker.Clear();
        Assert.Empty(await _db.CaseEventRelations.ToListAsync());
        Assert.Empty(await _db.CaseEventClassifications.ToListAsync());
        Assert.False((await _db.CaseEvents.FindAsync(a))!.IsRecurring);
    }

    [Fact]
    public async Task Plan_ClosedWithoutDate_Blocks_ButMayBeFixedWithADate()
    {
        var a = AddEvent("avvik");
        var blocked = await _svc.PlanAsync(Sheet(ReviewRow(a, "avvik", status: "Ja")));
        Assert.True(blocked.HasBlocking);
        Assert.Contains(blocked.Issues, i => i.Severity == ImportSeverity.Blocking && i.EventId == a);

        var ok = await _svc.PlanAsync(Sheet(ReviewRow(a, "avvik", status: "Ja", closed: new Str("2025-03-01"))));
        Assert.False(ok.HasBlocking);
        Assert.Equal(1, ok.ToClose);
    }

    [Fact]
    public async Task Plan_ReportsUnknownEventsAndValuesAndWrongPairs_WithoutCreatingAnything()
    {
        var a = AddEvent("avvik"); var a2 = AddEvent("avvik"); var g = AddEvent("general");
        AddValue("area", "Område A");
        var plan = await _svc.PlanAsync(Sheet(
            ReviewRow(a, "avvik", area: "Område A, Ukjent", paired: $"{a2}, 9999, {g}"),
            ReviewRow(9999, "avvik"),
            ReviewRow(g, "general")));

        Assert.Equal(1, plan.MatchedRows);
        Assert.Empty(plan.NewPairs);
        var unknown = Assert.Single(plan.UnknownValues);
        Assert.Equal(("area", "Ukjent"), (unknown.Dimension, unknown.Name));
        Assert.Contains(plan.Issues, i => i.Message.Contains("finnes ikke i appen"));
        Assert.Contains(plan.Issues, i => i.Message.Contains("bare avvik–tiltak"));
        Assert.Contains(plan.Issues, i => i.Message.Contains("ikke avvik eller tiltak"));
        Assert.Single(await _db.ClassificationValues.ToListAsync()); // the unknown name was not created
    }

    [Fact]
    public async Task Plan_PairDeclaredFromOneEndIsCompleted_AndFromBothEndsIsStoredOnce()
    {
        var a1 = AddEvent("avvik"); var a2 = AddEvent("avvik"); var t1 = AddEvent("tiltak"); var t2 = AddEvent("tiltak");
        var plan = await _svc.PlanAsync(Sheet(
            ReviewRow(a1, "avvik", paired: $"{t1}"), ReviewRow(t1, "tiltak", paired: $"{a1}"),   // both ends
            ReviewRow(a2, "avvik", paired: $"{t2}"), ReviewRow(t2, "tiltak")));                    // one end

        Assert.Equal(2, plan.NewPairs.Count);
        Assert.Equal(1, plan.CompletedFromOneEnd);
        Assert.Contains((a1, t1), plan.NewPairs);
        Assert.Contains((a2, t2), plan.NewPairs);
    }

    [Fact]
    public async Task Plan_TiltakStatusAndProposalsAreIgnoredWithAWarning_AndIRIsNotAStatus()
    {
        var t = AddEvent("tiltak"); var a = AddEvent("avvik");
        var plan = await _svc.PlanAsync(Sheet(ReviewRow(t, "tiltak", proposed: "Forslag", status: "Nei"), ReviewRow(a, "avvik", status: "I/R")));

        Assert.All(plan.Rows, r => { Assert.Equal(StatusAction.None, r.Status); });
        Assert.Null(plan.Rows.Single(r => r.EventId == t).ProposedSolutions);
        Assert.Equal(3, plan.Issues.Count(i => i.Severity == ImportSeverity.Warning)); // tiltak status, tiltak proposal, I/R on an avvik
    }

    [Fact]
    public async Task Plan_SameIdOnTwoRows_Blocks()
    {
        var a = AddEvent("avvik");
        var plan = await _svc.PlanAsync(Sheet(ReviewRow(a, "avvik"), ReviewRow(a, "avvik")));
        Assert.True(plan.HasBlocking);
    }

    private static ReviewSheet SheetWithApproxColumn(params (int id, string? date, string? approx)[] rows)
    {
        var header = Header().Append(new Str("Løst er ca. dato")).ToList();
        var body = rows.Select(r => (IReadOnlyList<Cell?>)ReviewRow(r.id, "avvik", status: "Ja", closed: r.date is null ? null : new Str(r.date))
            .Append(r.approx is null ? null : new Str(r.approx)).ToList());
        using var ms = new MemoryStream(Build("1 Avviksregister", new[] { (IReadOnlyList<Cell?>)header }.Concat(body).ToList()));
        return ReviewSheetParser.Parse(XlsxReader.ReadSheet(ms, ReviewSheetParser.DefaultSheetName));
    }

    [Fact]
    public async Task Apply_UsesTheApproximateDateFlag_WhenTheColumnExists()
    {
        var approx = AddEvent("avvik"); var exact = AddEvent("avvik"); var unflagged = AddEvent("avvik");

        var r = await _svc.ApplyAsync(SheetWithApproxColumn((approx, "2026-10-01", "ja"), (exact, "2026-10-05", null), (unflagged, "2026-10-07", "nei")), [], "u");

        Assert.True(r.Ok, r.Error);
        _db.ChangeTracker.Clear();
        Assert.True((await _db.CaseEvents.FindAsync(approx))!.ClosedAtIsEstimate);
        Assert.False((await _db.CaseEvents.FindAsync(exact))!.ClosedAtIsEstimate);
        Assert.False((await _db.CaseEvents.FindAsync(unflagged))!.ClosedAtIsEstimate);
    }

    [Fact]
    public async Task Apply_WithoutTheApproximateColumn_TreatsEveryClosingDateAsAnEstimate()
    {
        var a = AddEvent("avvik");
        var r = await _svc.ApplyAsync(Sheet(ReviewRow(a, "avvik", status: "Ja", closed: new Str("2026-10-01"))), [], "u");
        Assert.True(r.Ok, r.Error);
        _db.ChangeTracker.Clear();
        Assert.True((await _db.CaseEvents.FindAsync(a))!.ClosedAtIsEstimate);
    }

    [Fact]
    public async Task Plan_WarnsWhenTheClosingDateIsBeforeTheEventWasRegistered()
    {
        var a = AddEvent("avvik");
        var plan = await _svc.PlanAsync(Sheet(ReviewRow(a, "avvik", status: "Ja", closed: new Str("2001-01-01"))));
        Assert.False(plan.HasBlocking);
        Assert.Contains(plan.Issues, i => i.Severity == ImportSeverity.Warning && i.Message.Contains("før hendelsen ble registrert"));
    }

    [Fact]
    public async Task Plan_BothOldNamesForAllCommonAreasMeanTheFellesarealerFolder()
    {
        var a = AddEvent("avvik");
        AddValue("area", "Fellesarealer"); AddValue("area", "Kjeller");

        var plan = await _svc.PlanAsync(Sheet(ReviewRow(a, "avvik", area: "Fellesareal (alt!), fellesareal, Kjeller")));

        Assert.Empty(plan.UnknownValues);
        Assert.Equal(2, plan.Rows.Single().Classification["area"].Distinct().Count()); // the folder once, plus Kjeller
    }

    // --- Apply ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Apply_SetsStatusClassificationProposalAndPairs_AndIsRepeatable()
    {
        var closed = AddEvent("avvik"); var recurring = AddEvent("avvik"); var open = AddEvent("avvik"); var t = AddEvent("tiltak");
        AddValue("area", "Område A"); AddValue("area", "Område B"); AddValue("facility", "Anlegg A"); AddValue("category", "Kategori A");

        var sheet = Sheet(
            ReviewRow(closed, "avvik", area: "Område A, Område B", facility: "Anlegg A", kategori: "Kategori A", proposed: "Forslag", paired: $"{t}", status: "Ja", closed: new Str("2025-03-01")),
            ReviewRow(recurring, "avvik", status: "Gjentagende"),
            ReviewRow(open, "avvik", status: "Nei"),
            ReviewRow(t, "tiltak", area: "Område A"));

        var r = await _svc.ApplyAsync(sheet, [], "user-a");
        Assert.True(r.Ok, r.Error);
        Assert.Equal((4, 1, 2, 2, 1), (r.Rows, r.Closed, r.Opened, r.Classified, r.PairsAdded));

        _db.ChangeTracker.Clear();
        var c = await _db.CaseEvents.FindAsync(closed);
        Assert.Equal((CaseEventStatuses.Closed, new DateOnly(2025, 3, 1), true, "user-a"), (c!.Status, c.ClosedAt, c.ClosedAtIsEstimate, c.ClosedByUserId));
        Assert.Equal("Forslag", c.ProposedSolutions);
        Assert.True((await _db.CaseEvents.FindAsync(recurring))!.IsRecurring);
        Assert.False((await _db.CaseEvents.FindAsync(open))!.IsRecurring);
        Assert.Equal(CaseEventStatuses.Open, (await _db.CaseEvents.FindAsync(open))!.Status);
        Assert.Equal(2, await _db.CaseEventClassifications.CountAsync(x => x.CaseEventId == closed && x.ClassificationValue.Dimension == "area"));
        Assert.Single(await _db.CaseEventRelations.ToListAsync());

        // A second run changes nothing and adds no duplicate pair
        var again = await _svc.ApplyAsync(sheet, [], "user-a");
        Assert.True(again.Ok);
        Assert.Equal(0, again.PairsAdded);
        _db.ChangeTracker.Clear();
        Assert.Single(await _db.CaseEventRelations.ToListAsync());
        Assert.Equal(2, await _db.CaseEventClassifications.CountAsync(x => x.CaseEventId == closed && x.ClassificationValue.Dimension == "area"));
    }

    [Fact]
    public async Task Apply_WhileSomethingBlocks_ChangesNothing()
    {
        var good = AddEvent("avvik"); var bad = AddEvent("avvik");
        var r = await _svc.ApplyAsync(Sheet(ReviewRow(good, "avvik", status: "Gjentagende"), ReviewRow(bad, "avvik", status: "Ja")), [], "u");

        Assert.False(r.Ok);
        _db.ChangeTracker.Clear();
        Assert.False((await _db.CaseEvents.FindAsync(good))!.IsRecurring);
    }

    [Fact]
    public async Task Apply_CreatesUnknownValuesOnlyWhenAskedTo()
    {
        var a = AddEvent("avvik"); var b = AddEvent("avvik");
        var sheet = Sheet(ReviewRow(a, "avvik", area: "Nytt område"), ReviewRow(b, "avvik", area: "Annet nytt"));

        var r = await _svc.ApplyAsync(sheet, [("area", "Nytt område")], "u");

        Assert.True(r.Ok);
        Assert.Equal(1, r.ValuesCreated);
        _db.ChangeTracker.Clear();
        Assert.Equal(["Nytt område"], await _db.ClassificationValues.Select(v => v.Name).ToListAsync());
        Assert.Equal(1, await _db.CaseEventClassifications.CountAsync(x => x.CaseEventId == a));
        Assert.Equal(0, await _db.CaseEventClassifications.CountAsync(x => x.CaseEventId == b)); // not created, so not set
    }

    [Fact]
    public async Task Apply_OnlyReplacesDimensionsTheSheetNamesKnownValuesFor()
    {
        var a = AddEvent("avvik");
        AddValue("area", "Område A"); AddValue("facility", "Anlegg A");
        await _wf.SetClassificationAsync(a, "facility", [_db.ClassificationValues.Single(v => v.Name == "Anlegg A").Id]);

        var r = await _svc.ApplyAsync(Sheet(ReviewRow(a, "avvik", area: "Område A")), [], "u"); // no Anlegg in the sheet

        Assert.True(r.Ok);
        _db.ChangeTracker.Clear();
        Assert.Equal(1, await _db.CaseEventClassifications.CountAsync(x => x.CaseEventId == a && x.ClassificationValue.Dimension == "facility"));
    }
}

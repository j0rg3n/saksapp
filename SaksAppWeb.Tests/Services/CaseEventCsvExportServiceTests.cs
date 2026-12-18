using System.Text;
using Microsoft.EntityFrameworkCore;
using Moq;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using SaksAppWeb.Services;
using Xunit;

namespace SaksAppWeb.Tests.Services;

public class CaseEventCsvExportServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly CaseEventCsvExportService _svc;
    private readonly string _dbPath;

    public CaseEventCsvExportServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.db");
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;
        _db = new ApplicationDbContext(options);
        _db.Database.EnsureCreated();

        var display = new Mock<IUserDisplayService>();
        display.Setup(x => x.GetDisplayNamesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, string> { ["user-a"] = "Person A" });
        _svc = new CaseEventCsvExportService(_db, display.Object);
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private async Task<(byte[] Raw, string Text)> Export()
    {
        var raw = await _svc.ExportAvvikAndTiltakAsync(CancellationToken.None);
        return (raw, Encoding.UTF8.GetString(raw).TrimStart('﻿'));
    }

    [Fact]
    public async Task Export_HasBomHeaderAndOnlyAvvikAndTiltak()
    {
        _db.CaseEvents.AddRange(
            new CaseEvent { Category = "avvik", Content = "Avvik A" },
            new CaseEvent { Category = "tiltak", Content = "Tiltak A" },
            new CaseEvent { Category = "general", Content = "Generelt A" },
            new CaseEvent { Category = "meeting", Content = "Møte A" });
        await _db.SaveChangesAsync();

        var (raw, text) = await Export();

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, raw.Take(3).ToArray());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Id;Category;CreatedAt;CreatedByUserId;CreatedByName;Content;", lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.Contains("Avvik A", text);
        Assert.Contains("Tiltak A", text);
        Assert.DoesNotContain("Generelt A", text);
        Assert.DoesNotContain("Møte A", text);
    }

    [Fact]
    public async Task Export_QuotesMultilineSemicolonAndQuoteContent_AndNamesCreator()
    {
        _db.CaseEvents.Add(new CaseEvent
        {
            Category = "avvik",
            Content = "linje 1\nlinje 2; med \"sitat\"",
            CreatedByUserId = "user-a"
        });
        await _db.SaveChangesAsync();

        var (_, text) = await Export();

        Assert.Contains("\"linje 1\nlinje 2; med \"\"sitat\"\"\"", text);
        Assert.Contains(";user-a;Person A;", text);
    }

    [Fact]
    public async Task Export_NeutralisesFormulaInjection()
    {
        _db.CaseEvents.Add(new CaseEvent { Category = "avvik", Content = "=1+1" });
        await _db.SaveChangesAsync();

        var (_, text) = await Export();

        Assert.Contains(";'=1+1;", text);
    }

    [Fact]
    public async Task Export_IncludesSoftDeletedEventsMarked_AndEventsWithoutCaseOrAttachment()
    {
        _db.CaseEvents.Add(new CaseEvent
        {
            Category = "tiltak",
            Content = "Slettet tiltak",
            IsDeleted = true,
            DeletedAt = DateTimeOffset.Parse("2026-03-01T10:00:00+00:00"),
            DeletedByUserId = "user-a"
        });
        await _db.SaveChangesAsync();

        var (_, text) = await Export();
        var row = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[1].Split(';');

        Assert.Equal("true", row[9]);
        Assert.Equal("2026-03-01T10:00:00+00:00", row[10]);
        Assert.Equal("user-a", row[11]);
        // The case and attachment columns (12-18) are empty; later columns (status and so on) have their own tests.
        Assert.All(row.Skip(12).Take(7), cell => Assert.Equal("", cell));
    }

    [Fact]
    public async Task Export_ListsCasesAndAttachmentMetadata_WithoutContent_SkippingDeletedLinks()
    {
        var c1 = new BoardCase { CaseNumber = 2, Title = "Eksempelsak B" };
        var c2 = new BoardCase { CaseNumber = 1, Title = "Eksempelsak A" };
        var cDel = new BoardCase { CaseNumber = 3, Title = "Slettet sak", IsDeleted = true };
        var ev = new CaseEvent { Category = "avvik", Content = "Avvik" };
        var att = new Attachment
        {
            OriginalFileName = "vedlegg-a.pdf",
            ContentType = "application/pdf",
            SizeBytes = 11,
            Content = Encoding.ASCII.GetBytes("SECRETBYTES")
        };
        var attDel = new Attachment { OriginalFileName = "vedlegg-b.pdf", ContentType = "application/pdf", IsDeleted = true };
        _db.CaseEvents.Add(ev);
        _db.BoardCases.AddRange(c1, c2, cDel);
        _db.Attachments.AddRange(att, attDel);
        await _db.SaveChangesAsync();
        _db.CaseEventCases.AddRange(
            new CaseEventCase { CaseEventId = ev.Id, BoardCaseId = c1.Id },
            new CaseEventCase { CaseEventId = ev.Id, BoardCaseId = c2.Id },
            new CaseEventCase { CaseEventId = ev.Id, BoardCaseId = cDel.Id });
        _db.CaseEventAttachments.AddRange(
            new CaseEventAttachment { CaseEventId = ev.Id, AttachmentId = att.Id },
            new CaseEventAttachment { CaseEventId = ev.Id, AttachmentId = attDel.Id });
        await _db.SaveChangesAsync();

        var (_, text) = await Export();
        var row = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[1].Split(';');

        Assert.Equal($"{c2.Id}|{c1.Id}", row[12]);
        Assert.Equal("1|2", row[13]);
        Assert.Equal("Eksempelsak A|Eksempelsak B", row[14]);
        Assert.Equal($"{att.Id}", row[15]);
        Assert.Equal("vedlegg-a.pdf", row[16]);
        Assert.Equal("application/pdf", row[17]);
        Assert.Equal("11", row[18]);
        Assert.DoesNotContain("SECRETBYTES", text);
        Assert.DoesNotContain("Slettet sak", text);
    }

    // --- Status, classification and pairing columns -----------------------------------------------------------

    private static string[] Row(string text, int index) =>
        text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[index].Split(';');

    private static int Col(string text, string name) =>
        Array.IndexOf(text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[0].Split(';'), name);

    [Fact]
    public async Task Export_CarriesStatusClassificationProposalAndLinkedIds()
    {
        var area1 = new ClassificationValue { Dimension = "area", Name = "Område B", SortOrder = 2 };
        var area2 = new ClassificationValue { Dimension = "area", Name = "Område A", SortOrder = 1 };
        var facility = new ClassificationValue { Dimension = "facility", Name = "Anlegg A" };
        var kategori = new ClassificationValue { Dimension = "category", Name = "Kategori A" };
        _db.ClassificationValues.AddRange(area1, area2, facility, kategori);

        var avvik = new CaseEvent { Category = "avvik", Content = "Avvik", IsRecurring = true, ProposedSolutions = "Ide",
            Status = "closed", ClosedAt = new DateOnly(2025, 3, 1), ClosedAtIsEstimate = true, ClosedByUserId = "user-a" };
        var t1 = new CaseEvent { Category = "tiltak", Content = "Tiltak 1" };
        var t2 = new CaseEvent { Category = "tiltak", Content = "Tiltak 2" };
        _db.CaseEvents.AddRange(avvik, t1, t2);
        await _db.SaveChangesAsync();

        _db.CaseEventClassifications.AddRange(
            new CaseEventClassification { CaseEventId = avvik.Id, ClassificationValueId = area1.Id },
            new CaseEventClassification { CaseEventId = avvik.Id, ClassificationValueId = area2.Id },
            new CaseEventClassification { CaseEventId = avvik.Id, ClassificationValueId = facility.Id },
            new CaseEventClassification { CaseEventId = avvik.Id, ClassificationValueId = kategori.Id });
        _db.CaseEventRelations.AddRange(
            new CaseEventRelation { AvvikEventId = avvik.Id, TiltakEventId = t2.Id },
            new CaseEventRelation { AvvikEventId = avvik.Id, TiltakEventId = t1.Id });
        await _db.SaveChangesAsync();

        var (_, text) = await Export();
        var row = Row(text, 1);

        Assert.Equal("closed", row[Col(text, "Status")]);
        Assert.Equal("2025-03-01", row[Col(text, "ClosedAt")]);
        Assert.Equal("true", row[Col(text, "ClosedAtIsEstimate")]);
        Assert.Equal("user-a", row[Col(text, "ClosedByUserId")]);
        Assert.Equal("true", row[Col(text, "IsRecurring")]);
        Assert.Equal("Ide", row[Col(text, "ProposedSolutions")]);
        Assert.Equal("Område A|Område B", row[Col(text, "AreaNames")]);              // list order, not insertion order
        Assert.Equal($"{area2.Id}|{area1.Id}", row[Col(text, "AreaIds")]);
        Assert.Equal("Anlegg A", row[Col(text, "FacilityNames")]);
        Assert.Equal($"{facility.Id}", row[Col(text, "FacilityIds")]);
        Assert.Equal("Kategori A", row[Col(text, "ClassCategoryNames")]);
        Assert.Equal($"{t1.Id},{t2.Id}", row[Col(text, "LinkedEventIds")]);          // ',' separated, ascending

        // Seen from the other end, and tiltak carry no status
        var tiltakRow = Row(text, 2);
        Assert.Equal($"{avvik.Id}", tiltakRow[Col(text, "LinkedEventIds")]);
        Assert.Equal("", tiltakRow[Col(text, "Status")]);
        Assert.Equal("", tiltakRow[Col(text, "ClosedAt")]);
    }

    [Fact]
    public async Task Export_NewColumns_AreEmptyForEventsWithoutThem_AndFormulaTextIsNeutralised()
    {
        _db.CaseEvents.Add(new CaseEvent { Category = "avvik", Content = "Avvik", ProposedSolutions = "=1+1" });
        await _db.SaveChangesAsync();

        var (_, text) = await Export();
        var row = Row(text, 1);

        Assert.Equal("open", row[Col(text, "Status")]);
        Assert.Equal("", row[Col(text, "AreaNames")]);
        Assert.Equal("", row[Col(text, "LinkedEventIds")]);
        Assert.Equal("false", row[Col(text, "IsRecurring")]);
        Assert.Equal("'=1+1", row[Col(text, "ProposedSolutions")]);
    }

    [Fact]
    public async Task Export_KeepsLinksToSoftDeletedEvents_LikeTheOtherSoftDeletedData()
    {
        var a = new CaseEvent { Category = "avvik", Content = "Avvik" };
        var t = new CaseEvent { Category = "tiltak", Content = "Tiltak" };
        _db.CaseEvents.AddRange(a, t);
        await _db.SaveChangesAsync();
        _db.CaseEventRelations.Add(new CaseEventRelation { AvvikEventId = a.Id, TiltakEventId = t.Id });
        t.IsDeleted = true;
        await _db.SaveChangesAsync();

        var (_, text) = await Export();
        Assert.Equal($"{t.Id}", Row(text, 1)[Col(text, "LinkedEventIds")]);
    }
}

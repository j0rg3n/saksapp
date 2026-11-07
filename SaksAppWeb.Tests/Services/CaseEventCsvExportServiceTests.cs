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
        Assert.All(row.Skip(12), cell => Assert.Equal("", cell));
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
}

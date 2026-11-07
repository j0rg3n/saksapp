using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

public interface ICaseEventCsvExportService
{
    /// <summary>CSV (UTF-8 with BOM, ';' delimited) of every avvik and tiltak event.</summary>
    Task<byte[]> ExportAvvikAndTiltakAsync(CancellationToken ct);
}

public class CaseEventCsvExportService : ICaseEventCsvExportService
{
    private const char Delimiter = ';';
    private const string ListSeparator = "|";

    private static readonly string[] Header =
    [
        "Id", "Category", "CreatedAt", "CreatedByUserId", "CreatedByName", "Content",
        "Source", "SourceGroupId", "SourceSenderId",
        "IsDeleted", "DeletedAt", "DeletedByUserId",
        "CaseIds", "CaseNumbers", "CaseTitles",
        "AttachmentIds", "AttachmentFileNames", "AttachmentContentTypes", "AttachmentSizes"
    ];

    private readonly ApplicationDbContext _db;
    private readonly IUserDisplayService _userDisplay;

    public CaseEventCsvExportService(ApplicationDbContext db, IUserDisplayService userDisplay)
    {
        _db = db;
        _userDisplay = userDisplay;
    }

    public async Task<byte[]> ExportAvvikAndTiltakAsync(CancellationToken ct)
    {
        var categories = new[] { CaseEventCategories.Avvik, CaseEventCategories.Tiltak };

        var events = await _db.CaseEvents.IgnoreQueryFilters().AsNoTracking()
            .Where(e => categories.Contains(e.Category))
            .OrderBy(e => e.Id)
            .ToListAsync(ct);

        var eventIds = events.Select(e => e.Id).ToList();

        // Projections only: never load Attachment.Content.
        // BoardCase and Attachment have soft-delete query filters; the link rows do not.
        var caseLinks = await _db.CaseEventCases.AsNoTracking()
            .Where(l => !l.IsDeleted && eventIds.Contains(l.CaseEventId) && !l.BoardCase.IsDeleted)
            .Select(l => new { l.CaseEventId, l.BoardCase.Id, l.BoardCase.CaseNumber, l.BoardCase.Title })
            .ToListAsync(ct);

        var attachmentLinks = await _db.CaseEventAttachments.AsNoTracking()
            .Where(l => !l.IsDeleted && eventIds.Contains(l.CaseEventId) && !l.Attachment.IsDeleted)
            .Select(l => new
            {
                l.CaseEventId,
                l.Attachment.Id,
                l.Attachment.OriginalFileName,
                l.Attachment.ContentType,
                l.Attachment.SizeBytes
            })
            .ToListAsync(ct);

        var userIds = events
            .Select(e => e.CreatedByUserId)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .Distinct()
            .ToList();
        var names = await _userDisplay.GetDisplayNamesAsync(userIds, ct);

        var casesByEvent = caseLinks.ToLookup(x => x.CaseEventId);
        var attachmentsByEvent = attachmentLinks.ToLookup(x => x.CaseEventId);

        var sb = new StringBuilder();
        AppendRow(sb, Header);

        foreach (var e in events)
        {
            var cases = casesByEvent[e.Id].OrderBy(x => x.CaseNumber).ThenBy(x => x.Id).ToList();
            var attachments = attachmentsByEvent[e.Id].OrderBy(x => x.Id).ToList();

            string? creatorName = null;
            if (e.CreatedByUserId is not null)
                names.TryGetValue(e.CreatedByUserId, out creatorName);

            AppendRow(sb,
            [
                Num(e.Id),
                Text(e.Category),
                Text(Iso(e.CreatedAt)),
                Text(e.CreatedByUserId),
                Text(creatorName),
                Text(e.Content),
                Text(e.Source),
                Text(e.SourceGroupId),
                Text(e.SourceSenderId),
                e.IsDeleted ? "true" : "false",
                Text(e.DeletedAt is { } d ? Iso(d) : null),
                Text(e.DeletedByUserId),
                Join(cases.Select(x => Num(x.Id))),
                Join(cases.Select(x => Num(x.CaseNumber))),
                Join(cases.Select(x => Text(x.Title))),
                Join(attachments.Select(x => Num(x.Id))),
                Join(attachments.Select(x => Text(x.OriginalFileName))),
                Join(attachments.Select(x => Text(x.ContentType))),
                Join(attachments.Select(x => Num(x.SizeBytes)))
            ]);
        }

        var preamble = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var result = new byte[preamble.Length + body.Length];
        preamble.CopyTo(result, 0);
        body.CopyTo(result, preamble.Length);
        return result;
    }

    private static string Iso(DateTimeOffset value) =>
        value.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture);

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Join(IEnumerable<string> values) => string.Join(ListSeparator, values);

    /// <summary>Free text: neutralised against spreadsheet formula injection.</summary>
    private static string Text(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;
    }

    private static void AppendRow(StringBuilder sb, IReadOnlyList<string> cells)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0) sb.Append(Delimiter);
            sb.Append(Quote(cells[i]));
        }
        sb.Append("\r\n");
    }

    private static string Quote(string cell)
    {
        if (cell.IndexOfAny([Delimiter, '"', '\r', '\n']) < 0) return cell;
        return "\"" + cell.Replace("\"", "\"\"") + "\"";
    }
}

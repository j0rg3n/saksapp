using System.Globalization;
using System.Text.RegularExpressions;

namespace SaksAppWeb.Services;

/// <summary>One data row of the review spreadsheet, read but not yet checked against the database.</summary>
public sealed class ReviewRow
{
    public int SheetRow { get; init; }
    public int? EventId { get; init; }
    public string? Category { get; init; }
    public List<string> Areas { get; init; } = new();
    public List<string> Facilities { get; init; } = new();
    public List<string> Kategorier { get; init; } = new();
    public string? ProposedSolutions { get; init; }
    public List<int> PairedIds { get; init; } = new();
    public string? PairedProblem { get; init; }

    /// <summary>The status cell as written: Ja, Nei, Gjentagende or I/R.</summary>
    public string? StatusText { get; init; }

    public DateOnly? ClosedAt { get; init; }
    public string? ClosedAtRaw { get; init; }
    public string? ClosedAtProblem { get; init; }

    /// <summary>Set when the closing date was only a year or a month and has been read as the first day.</summary>
    public string? ClosedAtNote { get; init; }

    /// <summary>
    /// The "Løst er ca. dato" flag. Null when the file has no such column (then every closing date is treated as an estimate).
    /// </summary>
    public bool? ClosedAtIsApproximate { get; init; }
}

public sealed class ReviewSheet
{
    public List<ReviewRow> Rows { get; } = new();

    /// <summary>Problems that make the whole file unusable, such as a missing column.</summary>
    public List<string> Problems { get; } = new();
}

/// <summary>Reads the review spreadsheet (the CSV export with the reviewers' extra columns) by header text.</summary>
public static class ReviewSheetParser
{
    public const string DefaultSheetName = "1 Avviksregister";

    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm:ss", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy"];

    public static ReviewSheet Parse(XlsxSheet sheet)
    {
        var result = new ReviewSheet();
        var header = sheet.Rows.FirstOrDefault();
        if (header is null) { result.Problems.Add("Arket er tomt."); return result; }

        int? Find(Func<string, bool> match) =>
            header.Cells.Where(c => match(Normalize(c.Value.Text))).Select(c => (int?)c.Key).FirstOrDefault();

        var id = Find(h => h.Equals("Id", StringComparison.OrdinalIgnoreCase));
        var category = Find(h => h.Equals("Category", StringComparison.OrdinalIgnoreCase));
        var area = Find(h => h.Equals("Område", StringComparison.OrdinalIgnoreCase));
        var facility = Find(h => h.Equals("Anlegg", StringComparison.OrdinalIgnoreCase));
        var kategori = Find(h => h.Equals("Kategori", StringComparison.OrdinalIgnoreCase));
        var proposed = Find(h => h.StartsWith("Løsninger som bør vurderes", StringComparison.OrdinalIgnoreCase));
        var pairing = Find(h => h.StartsWith("Tiltak (", StringComparison.OrdinalIgnoreCase) || h.Contains("eller avvik", StringComparison.OrdinalIgnoreCase));
        // The reviewers' header has a typo ("Fullstending"); match both spellings.
        var status = Find(h => Regex.IsMatch(h, @"^Fullstend(ig|ing) løst pr", RegexOptions.IgnoreCase));
        var closedAt = Find(h => h.StartsWith("Fullstendig løst dato", StringComparison.OrdinalIgnoreCase));
        var approx = Find(h => h.StartsWith("Løst er ca", StringComparison.OrdinalIgnoreCase)); // optional column

        void Require(int? column, string name)
        {
            if (column is null) result.Problems.Add($"Fant ikke kolonnen «{name}» i arket.");
        }
        Require(id, "Id");
        Require(area, "Område"); Require(facility, "Anlegg"); Require(kategori, "Kategori");
        Require(proposed, "Løsninger som bør vurderes …");
        Require(pairing, "Tiltak (gjelder avvik) eller avvik (gjelder tiltak)");
        Require(status, "Fullstendig løst pr. idag? …");
        Require(closedAt, "Fullstendig løst dato …");
        if (result.Problems.Count > 0) return result;

        foreach (var row in sheet.Rows.Skip(1))
        {
            XlsxCell? Cell(int? column) => column is { } c && row.Cells.TryGetValue(c, out var cell) ? cell : null;
            string? Text(int? column) => Cell(column)?.Text.Trim() is { Length: > 0 } t ? t : null;

            var dataColumns = new[] { area, facility, kategori, proposed, pairing, status, closedAt };
            var hasReviewData = dataColumns.Any(c => Cell(c) is not null);

            var eventId = ParseId(Cell(id));
            if (eventId is null && !hasReviewData) continue; // not a data row

            var (paired, pairedProblem) = ParseIds(Text(pairing));
            var (date, dateRaw, dateProblem, dateNote) = ParseDate(sheet, Cell(closedAt));

            result.Rows.Add(new ReviewRow
            {
                SheetRow = row.RowNumber,
                EventId = eventId,
                Category = Text(category),
                Areas = Split(Text(area)),
                Facilities = Split(Text(facility)),
                Kategorier = Split(Text(kategori)),
                ProposedSolutions = Text(proposed),
                PairedIds = paired,
                PairedProblem = pairedProblem,
                StatusText = Text(status),
                ClosedAt = date,
                ClosedAtRaw = dateRaw,
                ClosedAtProblem = dateProblem,
                ClosedAtNote = dateNote,
                ClosedAtIsApproximate = approx is null ? null : IsYes(Text(approx)),
            });
        }
        return result;
    }

    private static bool IsYes(string? text) =>
        text is not null && text.Trim().ToLowerInvariant() is "ja" or "j" or "yes" or "true" or "x" or "1" or "ca" or "ca.";

    private static string Normalize(string s) => Regex.Replace(s.Trim(), @"\s+", " ");

    /// <summary>Ids are numbers in the file, so they may read "339.0"; only whole numbers are accepted.</summary>
    private static int? ParseId(XlsxCell? cell)
    {
        if (cell is null) return null;
        return double.TryParse(cell.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
               && d > 0 && d == Math.Floor(d) && d < int.MaxValue ? (int)d : null;
    }

    /// <summary>Several ids may be written in one cell, separated by comma, semicolon, bar or whitespace.</summary>
    private static (List<int> ids, string? problem) ParseIds(string? text)
    {
        var ids = new List<int>();
        if (text is null) return (ids, null);
        var bad = new List<string>();
        foreach (var token in Regex.Split(text, @"[,;|\s]+").Where(t => t.Length > 0))
        {
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                && d > 0 && d == Math.Floor(d) && d < int.MaxValue)
            {
                if (!ids.Contains((int)d)) ids.Add((int)d);
            }
            else bad.Add(token);
        }
        return (ids, bad.Count == 0 ? null : $"Kan ikke tolke «{string.Join("», «", bad)}» som hendelses-Id.");
    }

    /// <summary>Multi-value cells are sets of names, separated by comma, semicolon, bar or line break.</summary>
    private static List<string> Split(string? text) => text is null
        ? new()
        : Regex.Split(text, @"[,;|\r\n]+").Select(p => p.Trim()).Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static (DateOnly? date, string? raw, string? problem, string? note) ParseDate(XlsxSheet sheet, XlsxCell? cell)
    {
        if (cell is null) return (null, null, null, null);
        var raw = cell.Text.Trim();

        if (cell.IsDate && cell.Number is { } serial)
            return (DateOnly.FromDateTime(sheet.ToDate(serial)), raw, null, null);

        if (DateTime.TryParseExact(raw, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return (DateOnly.FromDateTime(dt), raw, null, null);

        // Best-effort dates: a year or a month alone is read as the first day of it, and the report says so.
        if (Regex.IsMatch(raw, @"^\d{4}$") && int.Parse(raw, CultureInfo.InvariantCulture) is >= 1900 and <= 2100)
            return (new DateOnly(int.Parse(raw, CultureInfo.InvariantCulture), 1, 1), raw, null, $"«{raw}» er lest som 01.01.{raw}.");

        var month = Regex.Match(raw, @"^(?:(\d{1,2})\.(\d{4})|(\d{4})-(\d{1,2}))$");
        if (month.Success)
        {
            var (y, m) = month.Groups[1].Success
                ? (int.Parse(month.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(month.Groups[1].Value, CultureInfo.InvariantCulture))
                : (int.Parse(month.Groups[3].Value, CultureInfo.InvariantCulture), int.Parse(month.Groups[4].Value, CultureInfo.InvariantCulture));
            if (m is >= 1 and <= 12 && y is >= 1900 and <= 2100)
                return (new DateOnly(y, m, 1), raw, null, $"«{raw}» er lest som 01.{m:00}.{y}.");
        }

        return (null, raw, $"Kan ikke tolke «{raw}» som dato.", null);
    }
}

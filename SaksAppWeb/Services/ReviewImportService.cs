using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

public enum ImportSeverity { Blocking, Warning, Info }

public record ImportIssue(ImportSeverity Severity, int? SheetRow, int? EventId, string Message);

/// <summary>A name in the sheet that is not in the admin list; created only if an admin asks for it.</summary>
public record UnknownValue(string Dimension, string Name, int Rows);

public enum StatusAction { None, Close, Open, OpenRecurring }

public sealed class RowPlan
{
    public int SheetRow { get; init; }
    public int EventId { get; init; }
    public StatusAction Status { get; init; }
    public DateOnly? ClosedAt { get; init; }
    public bool ClosedAtIsEstimate { get; init; } = true;
    public string? ProposedSolutions { get; init; }

    /// <summary>Known values per dimension; a dimension is only replaced when the sheet names at least one known value.</summary>
    public Dictionary<string, List<int>> Classification { get; init; } = new();
}

public sealed class ReviewImportPlan
{
    public int SheetRows { get; set; }
    public int MatchedRows => Rows.Count;
    public List<RowPlan> Rows { get; } = new();
    public List<ImportIssue> Issues { get; } = new();
    public List<UnknownValue> UnknownValues { get; } = new();

    /// <summary>(avvik id, tiltak id) pairs that do not exist yet; each is stored once.</summary>
    public List<(int Avvik, int Tiltak)> NewPairs { get; } = new();
    public int AlreadyLinked { get; set; }
    public int CompletedFromOneEnd { get; set; }

    public bool HasBlocking => Issues.Any(i => i.Severity == ImportSeverity.Blocking);
    public int ToClose => Rows.Count(r => r.Status == StatusAction.Close);
    public int ToOpen => Rows.Count(r => r.Status is StatusAction.Open or StatusAction.OpenRecurring);
    public int Recurring => Rows.Count(r => r.Status == StatusAction.OpenRecurring);
    public int Classified => Rows.Count(r => r.Classification.Count > 0);
    public int WithProposals => Rows.Count(r => r.ProposedSolutions is not null);
}

public sealed record ReviewImportResult(bool Ok, string? Error, int Rows, int Closed, int Opened, int Classified, int PairsAdded,
    int ValuesCreated, List<string> Warnings);

/// <summary>
/// One-time import of the spreadsheet review (SPEC: Import of review spreadsheet): status, classification,
/// proposed solutions and avvik–tiltak pairs, matched on event Id. Always planned first (dry run); applying
/// plans again against the current database inside a transaction.
/// </summary>
public class ReviewImportService
{
    private readonly ApplicationDbContext _db;
    private readonly CaseEventWorkflowService _workflow;
    private readonly ClassificationListService _lists;

    public ReviewImportService(ApplicationDbContext db, CaseEventWorkflowService workflow, ClassificationListService lists)
    {
        _db = db;
        _workflow = workflow;
        _lists = lists;
    }

    private sealed record EventInfo(int Id, string Category, string? Status, DateOnly? ClosedAt, DateTimeOffset CreatedAt);

    public async Task<ReviewImportPlan> PlanAsync(ReviewSheet sheet, CancellationToken ct = default)
    {
        var plan = new ReviewImportPlan { SheetRows = sheet.Rows.Count };

        foreach (var problem in sheet.Problems)
            plan.Issues.Add(new(ImportSeverity.Blocking, null, null, problem));
        if (sheet.Problems.Count > 0) return plan;

        var wantedIds = sheet.Rows.Where(r => r.EventId is not null).Select(r => r.EventId!.Value)
            .Concat(sheet.Rows.SelectMany(r => r.PairedIds)).Distinct().ToList();
        var events = (await _db.CaseEvents.AsNoTracking().Where(e => wantedIds.Contains(e.Id))
                .Select(e => new EventInfo(e.Id, e.Category, e.Status, e.ClosedAt, e.CreatedAt)).ToListAsync(ct))
            .ToDictionary(e => e.Id);

        var values = await _db.ClassificationValues.AsNoTracking().ToListAsync(ct);
        var existingPairs = (await _db.CaseEventRelations.AsNoTracking()
                .Select(r => new { r.AvvikEventId, r.TiltakEventId }).ToListAsync(ct))
            .Select(r => (r.AvvikEventId, r.TiltakEventId)).ToHashSet();

        var duplicates = sheet.Rows.Where(r => r.EventId is not null).GroupBy(r => r.EventId!.Value).Where(g => g.Count() > 1).ToList();
        foreach (var g in duplicates)
            plan.Issues.Add(new(ImportSeverity.Blocking, null, g.Key,
                $"Id {g.Key} står på flere rader ({string.Join(", ", g.Select(r => r.SheetRow))}). Hver hendelse kan bare stå én gang."));
        var duplicateIds = duplicates.Select(g => g.Key).ToHashSet();

        var unknown = new Dictionary<(string, string), (string Name, int Rows)>();
        var declaredPairs = new Dictionary<(int Avvik, int Tiltak), int>(); // pair -> number of ends that declared it

        foreach (var row in sheet.Rows)
        {
            void Issue(ImportSeverity s, string message) => plan.Issues.Add(new(s, row.SheetRow, row.EventId, message));

            if (row.EventId is null) { Issue(ImportSeverity.Warning, "Raden mangler gyldig Id og er hoppet over."); continue; }
            if (duplicateIds.Contains(row.EventId.Value)) continue;
            if (!events.TryGetValue(row.EventId.Value, out var ev)) { Issue(ImportSeverity.Warning, $"Hendelse {row.EventId} finnes ikke i appen; raden er hoppet over."); continue; }

            if (row.Category is not null && !string.Equals(row.Category, ev.Category, StringComparison.OrdinalIgnoreCase))
                Issue(ImportSeverity.Warning, $"Arket sier «{row.Category}», appen har «{ev.Category}». Appens type brukes.");

            var isAvvik = ev.Category == CaseEventCategories.Avvik;
            var isTiltak = ev.Category == CaseEventCategories.Tiltak;
            if (!isAvvik && !isTiltak)
            {
                Issue(ImportSeverity.Warning, $"Hendelsen er «{ev.Category}», ikke avvik eller tiltak; raden er hoppet over.");
                continue;
            }

            // --- Status -------------------------------------------------------------------------------------
            var action = StatusAction.None;
            DateOnly? closeDate = null;
            var status = row.StatusText?.Trim();
            if (status is not null)
            {
                switch (status.ToLowerInvariant())
                {
                    case "i/r":
                        if (isAvvik) Issue(ImportSeverity.Warning, "«I/R» (ikke relevant) gjelder tiltak; statusen for avviket er ikke endret.");
                        break;
                    case "ja" or "nei" or "gjentagende" when !isAvvik:
                        Issue(ImportSeverity.Warning, "Tiltak har ikke status; statuskolonnen er ignorert.");
                        break;
                    case "ja":
                        if (row.ClosedAtProblem is not null) Issue(ImportSeverity.Blocking, row.ClosedAtProblem);
                        else if (row.ClosedAt is null) Issue(ImportSeverity.Blocking, "Status «Ja» (lukket) uten lukkedato. Fyll inn dato i arket, gjerne som beste anslag.");
                        else
                        {
                            action = StatusAction.Close;
                            closeDate = row.ClosedAt;
                            if (ev.Status == CaseEventStatuses.Closed && ev.ClosedAt != row.ClosedAt)
                                Issue(ImportSeverity.Warning, $"Avviket er allerede lukket i appen ({ev.ClosedAt:yyyy-MM-dd}); lukkedatoen settes til {row.ClosedAt:yyyy-MM-dd} fra arket.");
                            if (row.ClosedAt < DateOnly.FromDateTime(ev.CreatedAt.LocalDateTime))
                                Issue(ImportSeverity.Warning, $"Lukkedatoen {row.ClosedAt:yyyy-MM-dd} er før hendelsen ble registrert ({ev.CreatedAt:yyyy-MM-dd}).");
                            if (row.ClosedAtNote is not null) Issue(ImportSeverity.Info, row.ClosedAtNote);
                        }
                        break;
                    case "nei" or "gjentagende":
                        action = status.Equals("nei", StringComparison.OrdinalIgnoreCase) ? StatusAction.Open : StatusAction.OpenRecurring;
                        if (ev.Status == CaseEventStatuses.Closed)
                            Issue(ImportSeverity.Warning, "Avviket er lukket i appen, men arket sier at det er åpent; det gjenåpnes.");
                        break;
                    default: Issue(ImportSeverity.Warning, $"Ukjent status «{status}» (forventet Ja, Nei, Gjentagende eller I/R); statusen er ikke endret."); break;
                }
            }
            else if (row.ClosedAtProblem is not null && isAvvik)
                Issue(ImportSeverity.Warning, row.ClosedAtProblem);

            if (row.ClosedAt is not null && action != StatusAction.Close && status is not null && !status.Equals("ja", StringComparison.OrdinalIgnoreCase))
                Issue(ImportSeverity.Warning, "Lukkedato er oppgitt, men status er ikke «Ja»; datoen er ignorert.");

            // --- Proposed solutions (avvik) -----------------------------------------------------------------
            string? proposed = null;
            if (row.ProposedSolutions is not null)
            {
                if (isAvvik) proposed = row.ProposedSolutions;
                else Issue(ImportSeverity.Warning, "Løsningsforslag gjelder avvik; teksten på tiltaket er ignorert.");
            }

            // --- Classification -----------------------------------------------------------------------------
            var classification = new Dictionary<string, List<int>>();
            void Classify(string dimension, List<string> names)
            {
                if (names.Count == 0) return;
                var known = new List<int>();
                foreach (var written in names)
                {
                    var name = AreaNameAliases.Resolve(dimension, written);
                    var v = values.FirstOrDefault(x => x.Dimension == dimension && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (v is not null) { known.Add(v.Id); continue; }
                    var key = (dimension, name.ToLowerInvariant());
                    unknown[key] = unknown.TryGetValue(key, out var u) ? (u.Name, u.Rows + 1) : (name, 1);
                    Issue(ImportSeverity.Warning, $"{ClassificationDimensions.Label(dimension)}: «{name}» finnes ikke i listen og er ikke satt på hendelsen.");
                }
                if (known.Count > 0) classification[dimension] = known;
            }
            Classify(ClassificationDimensions.Area, row.Areas);
            Classify(ClassificationDimensions.Facility, row.Facilities);
            Classify(ClassificationDimensions.Category, row.Kategorier);

            plan.Rows.Add(new RowPlan
            {
                SheetRow = row.SheetRow, EventId = ev.Id, Status = action, ClosedAt = closeDate,
                ProposedSolutions = proposed, Classification = classification,
                ClosedAtIsEstimate = row.ClosedAtIsApproximate ?? true,
            });

            // --- Pairs --------------------------------------------------------------------------------------
            if (row.PairedProblem is not null) Issue(ImportSeverity.Warning, row.PairedProblem);
            foreach (var otherId in row.PairedIds)
            {
                if (otherId == ev.Id) { Issue(ImportSeverity.Warning, "Hendelsen er koblet til seg selv; koblingen er hoppet over."); continue; }
                if (!events.TryGetValue(otherId, out var other)) { Issue(ImportSeverity.Warning, $"Koblingen til {otherId} er hoppet over: hendelsen finnes ikke."); continue; }

                (EventInfo a, EventInfo t)? pair = (ev.Category, other.Category) switch
                {
                    (CaseEventCategories.Avvik, CaseEventCategories.Tiltak) => (ev, other),
                    (CaseEventCategories.Tiltak, CaseEventCategories.Avvik) => (other, ev),
                    _ => null,
                };
                if (pair is null)
                {
                    Issue(ImportSeverity.Warning, $"Koblingen til {otherId} er hoppet over: bare avvik–tiltak kan kobles ({ev.Category} + {other.Category}).");
                    continue;
                }
                var key = (pair.Value.a.Id, pair.Value.t.Id);
                declaredPairs[key] = declaredPairs.GetValueOrDefault(key) + 1;
            }
        }

        foreach (var (pair, ends) in declaredPairs.OrderBy(p => p.Key.Avvik).ThenBy(p => p.Key.Tiltak))
        {
            if (existingPairs.Contains(pair)) { plan.AlreadyLinked++; continue; }
            plan.NewPairs.Add(pair);
            if (ends == 1) plan.CompletedFromOneEnd++;
        }

        plan.UnknownValues.AddRange(unknown.OrderBy(u => u.Key.Item1).ThenBy(u => u.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Select(u => new UnknownValue(u.Key.Item1, u.Value.Name, u.Value.Rows)));

        if (plan.MatchedRows == 0 && !plan.HasBlocking)
            plan.Issues.Add(new(ImportSeverity.Blocking, null, null, "Ingen rader i arket passer med hendelser i appen."));

        return plan;
    }

    /// <summary>
    /// Creates the values an admin chose to add (unknown names are never created otherwise), plans again against
    /// the current data, and applies everything in one transaction. Nothing is applied while anything blocks.
    /// </summary>
    public async Task<ReviewImportResult> ApplyAsync(ReviewSheet sheet, IEnumerable<(string Dimension, string Name)> createValues,
        string? userId, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var warnings = new List<string>();

        var created = 0;
        foreach (var (dimension, name) in createValues.Distinct())
        {
            var r = await _lists.AddAsync(dimension, name, ct: ct);
            if (r.Ok) created++;
            else warnings.Add(r.Error!);
        }

        var plan = await PlanAsync(sheet, ct);
        if (plan.HasBlocking)
        {
            await tx.RollbackAsync(ct);
            return new(false, "Importen ble ikke gjennomført: " + string.Join(" ", plan.Issues.Where(i => i.Severity == ImportSeverity.Blocking).Select(i => i.Message)),
                0, 0, 0, 0, 0, 0, warnings);
        }

        _db.ChangeTracker.Clear();
        var ids = plan.Rows.Select(r => r.EventId).ToList();
        var events = await _db.CaseEvents.Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);

        int closed = 0, opened = 0, classified = 0;
        foreach (var row in plan.Rows)
        {
            var e = events[row.EventId];

            switch (row.Status)
            {
                case StatusAction.Close:
                    if (!(e.Status == CaseEventStatuses.Closed && e.ClosedAt == row.ClosedAt))
                        CaseEventWorkflowService.Close(e, row.ClosedAt, row.ClosedAtIsEstimate, userId);
                    closed++;
                    break;
                case StatusAction.Open or StatusAction.OpenRecurring:
                    if (e.Status == CaseEventStatuses.Closed) CaseEventWorkflowService.Reopen(e);
                    e.Status = CaseEventStatuses.Open;
                    e.IsRecurring = row.Status == StatusAction.OpenRecurring;
                    opened++;
                    break;
            }
            if (row.ProposedSolutions is not null) e.ProposedSolutions = row.ProposedSolutions;
        }
        await _db.SaveChangesAsync(ct);

        foreach (var row in plan.Rows)
        {
            var any = false;
            foreach (var (dimension, valueIds) in row.Classification)
            {
                var r = await _workflow.SetClassificationAsync(row.EventId, dimension, valueIds, ct);
                if (r.Ok) any = true;
                else warnings.Add($"Rad {row.SheetRow}: {r.Error}");
            }
            if (any) classified++;
        }

        var added = 0;
        foreach (var (avvik, tiltak) in plan.NewPairs)
            if (await _workflow.LinkAsync(avvik, tiltak, userId, ct) == LinkResult.Linked) added++;

        await tx.CommitAsync(ct);
        return new(true, null, plan.MatchedRows, closed, opened, classified, added, created, warnings);
    }
}

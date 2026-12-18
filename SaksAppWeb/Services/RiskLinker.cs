using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SaksAppWeb.Data;
using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

/// <summary>
/// Keeps plan item ↔ risk links in step with the plan's «Risiko-ref» text: every R-nnn in the text that
/// exists in the register becomes a link. Run by both imports, so the order they are run in does not matter.
/// </summary>
public static class RiskLinker
{
    public static IEnumerable<string> CodesIn(string? text) =>
        Regex.Matches(text ?? "", @"\bR-\d+\b", RegexOptions.IgnoreCase).Select(m => m.Value.ToUpperInvariant()).Distinct();

    /// <summary>Adds the missing links; returns how many were added. Saves.</summary>
    public static async Task<int> RelinkAsync(ApplicationDbContext db, CancellationToken ct = default)
    {
        var risks = (await db.RiskItems.AsNoTracking().Select(r => new { r.Id, r.Code }).ToListAsync(ct))
            .ToDictionary(r => r.Code.ToUpperInvariant(), r => r.Id);
        if (risks.Count == 0) return 0;

        var added = 0;
        var plans = await db.PlanItems.Include(p => p.Risks).Where(p => p.RiskRef != null).ToListAsync(ct);
        foreach (var plan in plans)
            foreach (var code in CodesIn(plan.RiskRef))
                if (risks.TryGetValue(code, out var riskId) && plan.Risks.All(l => l.RiskItemId != riskId))
                {
                    plan.Risks.Add(new PlanItemRisk { RiskItemId = riskId });
                    added++;
                }
        await db.SaveChangesAsync(ct);
        return added;
    }
}

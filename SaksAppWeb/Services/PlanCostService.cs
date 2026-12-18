using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

public record PlanCostSegment(PlanItem Item, decimal Cost);

public record PlanYearCost(int Year, decimal Total, IReadOnlyList<PlanCostSegment> Segments);

/// <summary>Pure plan arithmetic: next year and the year-by-year cost (SPEC: Vedlikeholdsplan).</summary>
public static class PlanCostService
{
    /// <summary>Interval in years (may be fractional); null when the item occurs once.</summary>
    public static decimal? IntervalYears(PlanItem item)
    {
        if (item.IntervalCount is not > 0) return null;
        return item.IntervalUnit switch
        {
            PlanLists.UnitWeeks => item.IntervalCount.Value / 52m,
            PlanLists.UnitMonths => item.IntervalCount.Value / 12m,
            _ => item.IntervalCount.Value,
        };
    }

    /// <summary>Exact occurrences per year for an interval under a year (52/n weeks, 12/n months).</summary>
    private static decimal OccurrencesPerYear(PlanItem item) =>
        (item.IntervalUnit == PlanLists.UnitWeeks ? 52m : 12m) / item.IntervalCount!.Value;

    /// <summary>Last performed + interval, never earlier than <paramref name="earliestYear"/>; null if either is unknown.</summary>
    public static int? ComputeNextYear(PlanItem item, int earliestYear)
    {
        var interval = IntervalYears(item);
        if (item.LastPerformedYear is null || interval is null) return null;
        var next = item.LastPerformedYear.Value + (int)Math.Ceiling(interval.Value);
        return Math.Max(next, earliestYear);
    }

    /// <summary>Whether the item takes part in the cost chart: has a cost and a start year, and is not done by owners.</summary>
    public static bool InChart(PlanItem item) =>
        item.CostPerTime is > 0 && item.NextYear is not null && item.PerformedBy != PlanLists.PerformedByOwner;

    public static decimal CostInYear(PlanItem item, int year)
    {
        if (!InChart(item) || year < item.NextYear!.Value) return 0m;
        var cost = item.CostPerTime!.Value;
        var interval = IntervalYears(item);
        var offset = year - item.NextYear.Value;

        if (interval is null) return offset == 0 ? cost : 0m;
        if (interval < 1m) return cost * OccurrencesPerYear(item);

        // Occurrences fall at NextYear + floor(k * interval); at most one per year since interval >= 1.
        // Integer arithmetic: 13 months is not exact as a decimal fraction of a year (13/12), so floor() would be off by one.
        var (count, perYear) = item.IntervalUnit switch
        {
            PlanLists.UnitWeeks => (item.IntervalCount!.Value, 52),
            PlanLists.UnitMonths => (item.IntervalCount!.Value, 12),
            _ => (item.IntervalCount!.Value, 1),
        };
        var k = (offset * perYear + count - 1) / count;   // ceil(offset * perYear / count)
        return (k * count) / perYear == offset ? cost : 0m;
    }

    public static IReadOnlyList<PlanYearCost> Yearly(IEnumerable<PlanItem> items, int fromYear, int toYear)
    {
        var charted = items.Where(InChart).OrderBy(i => i.Code, StringComparer.Ordinal).ToList();
        var result = new List<PlanYearCost>();
        for (var y = fromYear; y <= toYear; y++)
        {
            var segs = charted
                .Select(i => new PlanCostSegment(i, CostInYear(i, y)))
                .Where(s => s.Cost > 0)
                .ToList();
            result.Add(new PlanYearCost(y, segs.Sum(s => s.Cost), segs));
        }
        return result;
    }
}

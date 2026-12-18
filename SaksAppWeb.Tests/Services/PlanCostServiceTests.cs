using SaksAppWeb.Models;
using SaksAppWeb.Services;
using Xunit;

namespace SaksAppWeb.Tests.Services;

public class PlanCostServiceTests
{
    private static PlanItem Item(string code, int? next, decimal? cost, int? every = null, string? unit = PlanLists.UnitYears,
        string? by = "Leverandør") => new()
    {
        Code = code, Title = "Eksempeltiltak", NextYear = next, CostPerTime = cost,
        IntervalCount = every, IntervalUnit = every is null ? null : unit, PerformedBy = by,
    };

    [Fact]
    public void SingleOccurrence_WithoutInterval_CostsOnlyInNextYear()
    {
        var i = Item("V-001", 2030, 100);
        Assert.Equal(0m, PlanCostService.CostInYear(i, 2029));
        Assert.Equal(100m, PlanCostService.CostInYear(i, 2030));
        Assert.Equal(0m, PlanCostService.CostInYear(i, 2031));
    }

    [Fact]
    public void YearlyInterval_RepeatsOnMultiples()
    {
        var i = Item("V-002", 2028, 50, every: 3);
        Assert.Equal(50m, PlanCostService.CostInYear(i, 2028));
        Assert.Equal(0m, PlanCostService.CostInYear(i, 2029));
        Assert.Equal(0m, PlanCostService.CostInYear(i, 2030));
        Assert.Equal(50m, PlanCostService.CostInYear(i, 2031));
        Assert.Equal(0m, PlanCostService.CostInYear(i, 2027));
    }

    [Fact]
    public void IntervalUnderOneYear_SpreadsCostEveryYear()
    {
        var i = Item("V-003", 2027, 12, every: 6, unit: PlanLists.UnitMonths);
        Assert.Equal(24m, PlanCostService.CostInYear(i, 2027));
        Assert.Equal(24m, PlanCostService.CostInYear(i, 2040));
    }

    [Fact]
    public void WeeklyInterval_IsCostTimesFiftyTwo()
    {
        var i = Item("V-004", 2027, 1, every: 1, unit: PlanLists.UnitWeeks);
        Assert.Equal(52m, PlanCostService.CostInYear(i, 2027));
    }

    [Fact]
    public void FractionalYearInterval_FloorsOccurrenceYear()
    {
        var i = Item("V-005", 2027, 10, every: 18, unit: PlanLists.UnitMonths); // 1.5 years: 2027, 2028, 2030, 2031
        var years = Enumerable.Range(2027, 6).Where(y => PlanCostService.CostInYear(i, y) > 0).ToList();
        Assert.Equal(new[] { 2027, 2028, 2030, 2031 }, years);
    }

    [Fact]
    public void OwnerPaidAndCostlessItems_AreLeftOutOfChart()
    {
        Assert.False(PlanCostService.InChart(Item("V-006", 2027, 100, by: PlanLists.PerformedByOwner)));
        Assert.False(PlanCostService.InChart(Item("V-007", 2027, null)));
        Assert.False(PlanCostService.InChart(Item("V-008", null, 100)));
    }

    [Fact]
    public void ComputeNextYear_IsLastPlusInterval_NotBeforeEarliest()
    {
        var a = Item("V-009", null, 1, every: 10); a.LastPerformedYear = 2024;
        Assert.Equal(2034, PlanCostService.ComputeNextYear(a, 2027));
        var b = Item("V-010", null, 1, every: 5); b.LastPerformedYear = 2000;
        Assert.Equal(2027, PlanCostService.ComputeNextYear(b, 2027));
        var c = Item("V-011", null, 1); c.LastPerformedYear = 2000;
        Assert.Null(PlanCostService.ComputeNextYear(c, 2027));
    }

    [Fact]
    public void Yearly_SumsSegmentsPerYear_OrderedByCode()
    {
        var items = new[] { Item("V-020", 2027, 10), Item("V-010", 2027, 5, every: 1), Item("V-030", 2028, null) };
        var years = PlanCostService.Yearly(items, 2027, 2028);
        Assert.Equal(15m, years[0].Total);
        Assert.Equal(new[] { "V-010", "V-020" }, years[0].Segments.Select(s => s.Item.Code));
        Assert.Equal(5m, years[1].Total);
    }

    [Fact]
    public void ThirteenMonths_HitsEveryOccurrenceYear()
    {
        // 13/12 has no exact decimal form; floor(k * 13/12) must still be computed exactly
        var item = new PlanItem { CostPerTime = 10, NextYear = 2030, IntervalCount = 13, IntervalUnit = "months" };
        var hits = Enumerable.Range(2030, 20).Where(y => PlanCostService.CostInYear(item, y) > 0).ToList();
        Assert.Equal(Enumerable.Range(0, 20).Select(k => 2030 + (k * 13) / 12).Where(y => y < 2050).Distinct().ToList(), hits);
    }

    [Fact]
    public void SixtyWeeks_HitsEveryOccurrenceYear()
    {
        var item = new PlanItem { CostPerTime = 10, NextYear = 2030, IntervalCount = 60, IntervalUnit = "weeks" };
        var hits = Enumerable.Range(2030, 20).Where(y => PlanCostService.CostInYear(item, y) > 0).ToList();
        Assert.Equal(Enumerable.Range(0, 20).Select(k => 2030 + (k * 60) / 52).Where(y => y < 2050).Distinct().ToList(), hits);
    }
}

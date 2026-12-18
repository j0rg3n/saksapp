using SaksAppWeb.Data;
using SaksAppWeb.Models;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace SaksAppWeb.Tests.Security;

/// <summary>Renders the plan pages through the full pipeline (routing, auth, Razor) as a logged-in user.</summary>
public class PlanPagesIntegrationTests : IClassFixture<PentestWebApplicationFactory>
{
    private readonly PentestWebApplicationFactory _factory;

    public PlanPagesIntegrationTests(PentestWebApplicationFactory factory) => _factory = factory;

    private async Task<(int roof, int facade)> SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        ClassificationValue Area(string name) =>
            db.ClassificationValues.FirstOrDefault(v => v.Dimension == "area" && v.Name == name)
            ?? db.ClassificationValues.Add(new ClassificationValue { Dimension = "area", Name = name }).Entity;
        var roof = new PlanItem { Code = $"V-{Guid.NewGuid():N}"[..8], Title = "Eksempel tak", Facility = "Anlegg A",
            PerformedBy = "Leverandør", NextYear = 2028, CostPerTime = 2000, IntervalCount = 40, IntervalUnit = PlanLists.UnitYears };
        roof.Areas.Add(new PlanItemArea { ClassificationValue = Area("Område Æ") });
        var facade = new PlanItem { Code = $"V-{Guid.NewGuid():N}"[..8], Title = "Eksempel fasade",
            PerformedBy = "Leverandør", NextYear = 2029, CostPerTime = 3500, Comment = "<b>ikke html</b>" };
        facade.Areas.Add(new PlanItemArea { ClassificationValue = Area("Område B") });
        db.PlanItems.AddRange(roof, facade);
        await db.SaveChangesAsync();
        db.PlanItemDependencies.Add(new PlanItemDependency { PlanItemId = facade.Id, DependsOnPlanItemId = roof.Id });
        await db.SaveChangesAsync();
        return (roof.Id, facade.Id);
    }

    [Fact]
    public async Task PlanPages_RequireLogin()
    {
        var client = _factory.CreateClientWithCookies();
        foreach (var url in new[] { "/Plan", "/Plan/Cost", "/Plan/Details/1" })
        {
            var r = await client.GetAsync(url);
            Assert.Equal(System.Net.HttpStatusCode.Redirect, r.StatusCode);
            Assert.Contains("/Account/Login", r.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task TablePage_ShowsItemsAndOpensDetailPanelWithDependencies()
    {
        var (roof, facade) = await SeedAsync();
        var (client, _) = await _factory.CreateLoggedInClientAsync($"plan-{Guid.NewGuid():N}@example.test", "Passord1!");

        // Razor encodes non-ASCII characters in dynamic values (å → &#xE5;); browsers decode them.
        var table = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/Plan"));
        Assert.Contains("Eksempel tak", table);
        Assert.Contains("40 år", table);

        var withPanel = await client.GetStringAsync($"/Plan?id={facade}");
        Assert.Contains("Må utføres etter", withPanel);
        Assert.Contains("Eksempel tak", withPanel);
        Assert.Contains("&lt;b&gt;ikke html&lt;/b&gt;", withPanel); // comment is encoded, not rendered as markup

        var panel = await client.GetStringAsync($"/Plan/Details/{roof}");
        Assert.Contains("Må gjøres før", panel);
        Assert.DoesNotContain("<html", panel);

        var search = await client.GetStringAsync("/Plan?q=%C3%A6"); // "æ" matches "Område Æ" case-insensitively
        Assert.Contains("Eksempel tak", search);
        Assert.DoesNotContain("Eksempel fasade", search);
    }

    [Fact]
    public async Task CostPage_RendersChartWithSegmentsAndHoverData()
    {
        await SeedAsync();
        var (client, _) = await _factory.CreateLoggedInClientAsync($"plan-{Guid.NewGuid():N}@example.test", "Passord1!");

        var html = await client.GetStringAsync("/Plan/Cost");
        Assert.Contains("<svg", html);
        Assert.Contains("class=\"plan-seg\"", html);
        Assert.Contains("data-title=\"Eksempel tak\"", html);
        Assert.Contains("2028", html);

        var empty = await client.GetAsync("/Plan/Cost?from=2100&to=2100");
        Assert.True(empty.IsSuccessStatusCode);
    }
}

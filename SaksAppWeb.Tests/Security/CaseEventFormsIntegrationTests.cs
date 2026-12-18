using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SaksAppWeb.Data;
using SaksAppWeb.Models;
using Xunit;

namespace SaksAppWeb.Tests.Security;

/// <summary>The real forms, posted the way a browser does, through routing, auth, binding and Razor.</summary>
public class CaseEventFormsIntegrationTests : IClassFixture<PentestWebApplicationFactory>
{
    private readonly PentestWebApplicationFactory _factory;

    public CaseEventFormsIntegrationTests(PentestWebApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task CreateThenEdit_RoundTripsClassificationStatusAndLinks()
    {
        int a1, a2, f1;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var tag = Guid.NewGuid().ToString("N")[..6];
            var v1 = new ClassificationValue { Dimension = "area", Name = $"Område A {tag}" };
            var v2 = new ClassificationValue { Dimension = "area", Name = $"Område B {tag}" };
            var v3 = new ClassificationValue { Dimension = "facility", Name = $"Anlegg A {tag}" };
            db.ClassificationValues.AddRange(v1, v2, v3);
            await db.SaveChangesAsync();
            (a1, a2, f1) = (v1.Id, v2.Id, v3.Id);
        }

        var (client, _) = await _factory.CreateLoggedInClientAsync($"ev-{Guid.NewGuid():N}@example.test", "Passord1!");

        async Task<HttpResponseMessage> Post(string url, string formPage, params (string k, string v)[] fields)
        {
            var token = PentestWebApplicationFactory.ExtractAntiForgeryToken(await client.GetStringAsync(formPage));
            return await client.PostAsync(url, new FormUrlEncodedContent(
                fields.Select(f => new KeyValuePair<string, string>(f.k, f.v)).Append(new("__RequestVerificationToken", token))));
        }

        // The create form renders the pick-lists
        var createPage = WebUtility.HtmlDecode(await client.GetStringAsync("/CaseEvents/Create?category=avvik"));
        Assert.Contains($"name=\"AreaIds\" value=\"{a1}\"", createPage);
        Assert.Contains("Løsninger som bør vurderes", createPage);

        // Create an avvik with two areas and a facility
        var created = await Post("/CaseEvents/Create", "/CaseEvents/Create",
            ("Category", "avvik"), ("Content", "Eksempel-avvik"), ("AreaIds", a1.ToString()), ("AreaIds", a2.ToString()),
            ("FacilityIds", f1.ToString()), ("ProposedSolutions", "Ide"), ("IsRecurring", "true"));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        int avvikId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var e = await db.CaseEvents.Include(x => x.Classifications).OrderByDescending(x => x.Id).FirstAsync();
            avvikId = e.Id;
            Assert.Equal("open", e.Status);
            Assert.True(e.IsRecurring);
            Assert.Equal(3, e.Classifications.Count);
        }

        // Closing without a date is refused (the form comes back with an error), with one it works
        var editUrl = $"/CaseEvents/Edit/{avvikId}";
        var refused = await Post("/CaseEvents/Edit", editUrl,
            ("Id", avvikId.ToString()), ("Category", "avvik"), ("Content", "Eksempel-avvik"), ("Status", "closed"));
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("Lukkedato må oppgis", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()));

        var closed = await Post("/CaseEvents/Edit", editUrl,
            ("Id", avvikId.ToString()), ("Category", "avvik"), ("Content", "Eksempel-avvik"), ("Status", "closed"),
            ("ClosedAt", "2025-03-01"), ("ClosedAtIsEstimate", "true"), ("AreaIds", a1.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);

        // A tiltak, linked from the avvik's edit page
        await Post("/CaseEvents/Create", "/CaseEvents/Create", ("Category", "tiltak"), ("Content", "Eksempel-tiltak"));
        int tiltakId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            tiltakId = (await db.CaseEvents.OrderByDescending(x => x.Id).FirstAsync()).Id;
            var e = await db.CaseEvents.Include(x => x.Classifications).FirstAsync(x => x.Id == avvikId);
            Assert.Equal("closed", e.Status);
            Assert.Equal(new DateOnly(2025, 3, 1), e.ClosedAt);
            Assert.True(e.ClosedAtIsEstimate);
            Assert.Single(e.Classifications); // the set was replaced
        }

        Assert.Equal(HttpStatusCode.Redirect, (await Post("/CaseEvents/LinkEvent", editUrl, ("id", avvikId.ToString()), ("otherId", tiltakId.ToString()))).StatusCode);

        var avvikPage = WebUtility.HtmlDecode(await client.GetStringAsync(editUrl));
        Assert.Contains($"#{tiltakId}", avvikPage);
        Assert.Contains("Fjern kobling", avvikPage);
        Assert.Contains($"confirm('Fjerne koblingen mellom #{avvikId} og #{tiltakId}?')", avvikPage); // removing a link asks first
        var tiltakPage = WebUtility.HtmlDecode(await client.GetStringAsync($"/CaseEvents/Edit/{tiltakId}"));
        Assert.Contains($"#{avvikId}", tiltakPage); // visible from the other end

        var log = WebUtility.HtmlDecode(await client.GetStringAsync("/CaseEvents"));
        Assert.Contains("Lukket 01.03.2025 ~", log);
    }

    /// <summary>
    /// Which blocks an edit form shows is decided by the server, so it is right without JavaScript:
    /// avvik get everything, tiltak get classification only, other events get neither.
    /// </summary>
    [Theory]
    [InlineData("avvik", true, true)]
    [InlineData("tiltak", true, false)]
    [InlineData("general", false, false)]
    public async Task EditForm_ShowsOnlyTheFieldsThatApplyToTheEventType(string category, bool classified, bool avvikOnly)
    {
        int id;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var e = new CaseEvent { Category = category, Content = "Eksempel" };
            db.CaseEvents.Add(e);
            await db.SaveChangesAsync();
            id = e.Id;
        }
        var (client, _) = await _factory.CreateLoggedInClientAsync($"ev-{Guid.NewGuid():N}@example.test", "Passord1!");

        var html = await client.GetStringAsync($"/CaseEvents/Edit/{id}");

        bool Hidden(string attribute)
        {
            var tags = System.Text.RegularExpressions.Regex.Matches(html, $@"<div[^>]*{attribute}[^>]*>")
                .Select(m => m.Value).ToList();
            Assert.NotEmpty(tags);
            return tags.All(t => t.Contains("d-none"));
        }

        Assert.Equal(!classified, Hidden("data-classified-only"));
        Assert.Equal(!avvikOnly, Hidden("data-avvik-only")); // includes the Status block, which comes after the shared partial
    }
}

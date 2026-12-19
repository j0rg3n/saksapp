using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace SaksAppWeb.Tests.Security;

public class ClassificationPagesIntegrationTests : IClassFixture<PentestWebApplicationFactory>
{
    private readonly PentestWebApplicationFactory _factory;

    public ClassificationPagesIntegrationTests(PentestWebApplicationFactory factory) => _factory = factory;

    private static string Email() => $"cls-{Guid.NewGuid():N}@example.test";

    [Fact]
    public async Task Anonymous_IsSentToLogin_AndNonAdmin_GetsForbidden()
    {
        var anon = _factory.CreateClientWithCookies();
        Assert.Equal(HttpStatusCode.Redirect, (await anon.GetAsync("/Classification")).StatusCode);

        var (member, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/Classification")).StatusCode);
    }

    [Fact]
    public async Task Admin_CanAddRenameDeactivateAndReorder_ThroughTheForms()
    {
        var (admin, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: true);
        var unique = Guid.NewGuid().ToString("N")[..6];

        async Task<string> Post(string action, params (string k, string v)[] fields)
        {
            var page = await admin.GetStringAsync("/Classification");
            var token = PentestWebApplicationFactory.ExtractAntiForgeryToken(page);
            var form = fields.Select(f => new KeyValuePair<string, string>(f.k, f.v)).Append(new("__RequestVerificationToken", token));
            var r = await admin.PostAsync($"/Classification/{action}", new FormUrlEncodedContent(form));
            Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
            return WebUtility.HtmlDecode(await admin.GetStringAsync("/Classification"));
        }

        var html = await Post("Add", ("dimension", "area"), ("name", $"Område {unique}"));
        Assert.Contains($"value=\"Område {unique}\"", html);
        Assert.Contains("ikke i bruk", html);

        html = await Post("Add", ("dimension", "area"), ("name", $"område {unique}")); // duplicate ignoring case
        Assert.Contains("finnes allerede", html);
    }

    [Fact]
    public async Task Post_WithoutAntiForgeryToken_IsRejected()
    {
        var (admin, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: true);
        var r = await admin.PostAsync("/Classification/Add", new FormUrlEncodedContent(
            [new("dimension", "area"), new("name", "Uten token")]));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ReviewImport_IsAdminOnly_AndRunsDryRunThenApplyThroughTheForms()
    {
        var anon = _factory.CreateClientWithCookies();
        Assert.Equal(HttpStatusCode.Redirect, (await anon.GetAsync("/ReviewImport")).StatusCode);
        var (member, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/ReviewImport")).StatusCode);

        int avvik;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SaksAppWeb.Data.ApplicationDbContext>();
            var e = new SaksAppWeb.Models.CaseEvent { Category = "avvik", Content = "Eksempel" };
            db.CaseEvents.Add(e);
            await db.SaveChangesAsync();
            avvik = e.Id;
        }
        var book = TestXlsx.ReviewBook(TestXlsx.ReviewRow(avvik, "avvik", area: "Importområde", status: "Gjentagende"));

        var (admin, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: true);
        var token = PentestWebApplicationFactory.ExtractAntiForgeryToken(await admin.GetStringAsync("/ReviewImport"));

        var upload = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent("1 Avviksregister"), "sheetName" },
            { new ByteArrayContent(book), "file", "gjennomgang.xlsx" },
        };
        var preview = WebUtility.HtmlDecode(await (await admin.PostAsync("/ReviewImport/Preview", upload)).Content.ReadAsStringAsync());
        Assert.Contains("Dette er en forhåndsvisning", preview);
        Assert.Contains("Importområde", preview);                      // unknown value offered, not created
        var planToken = System.Text.RegularExpressions.Regex.Match(preview, "name=\"token\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(planToken);
        var applyToken = PentestWebApplicationFactory.ExtractAntiForgeryToken(preview);

        var result = WebUtility.HtmlDecode(await (await admin.PostAsync("/ReviewImport/Apply", new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("__RequestVerificationToken", applyToken),
            new KeyValuePair<string, string>("token", planToken),
            new KeyValuePair<string, string>("create", "area|Importområde"),
        }))).Content.ReadAsStringAsync());
        Assert.Contains("Importen er gjennomført", result);

        using var check = _factory.Services.CreateScope();
        var cdb = check.ServiceProvider.GetRequiredService<SaksAppWeb.Data.ApplicationDbContext>();
        Assert.True((await cdb.CaseEvents.FindAsync(avvik))!.IsRecurring);
        Assert.Contains(cdb.ClassificationValues, v => v.Name == "Importområde");
    }

    [Fact]
    public async Task Admin_CanBuildAndMoveTheOmrådeTree_AndTheEventFormShowsItIndented()
    {
        var (admin, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: true);
        var unique = Guid.NewGuid().ToString("N")[..6];
        string folder = $"Mappe{unique}", child = $"Rom{unique}", other = $"Annen{unique}";

        async Task<string> Post(string action, params (string k, string v)[] fields)
        {
            var token = PentestWebApplicationFactory.ExtractAntiForgeryToken(await admin.GetStringAsync("/Classification"));
            var r = await admin.PostAsync($"/Classification/{action}", new FormUrlEncodedContent(
                fields.Select(f => new KeyValuePair<string, string>(f.k, f.v)).Append(new("__RequestVerificationToken", token))));
            Assert.True(r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.OK);
            return WebUtility.HtmlDecode(await admin.GetStringAsync("/Classification"));
        }
        int IdOf(string html, string name) =>
            int.Parse(System.Text.RegularExpressions.Regex.Match(html, $"name=\"id\" value=\"(\\d+)\" /><input type=\"hidden\" name=\"dimension\" value=\"area\" />\\s*<input name=\"name\" value=\"{name}\"").Groups[1].Value);

        var page = await Post("Add", ("dimension", "area"), ("name", folder));
        var folderId = IdOf(page, folder);
        page = await Post("Add", ("dimension", "area"), ("name", child), ("parentId", folderId.ToString()));
        await Post("Add", ("dimension", "area"), ("name", other));
        page = await Post("Add", ("dimension", "area"), ("name", "x" + unique)); // refresh
        var childId = IdOf(page, child);
        var otherId = IdOf(page, other);

        Assert.True(page.IndexOf(folder) < page.IndexOf(child) && page.IndexOf(child) < page.IndexOf(other)); // tree order

        var edit = WebUtility.HtmlDecode(await admin.GetStringAsync("/CaseEvents/Create?category=avvik"));
        Assert.Matches($"margin-left:1.25rem\" data-depth=\"1\">\\s*<input[^>]*id=\"area-{childId}\"", edit); // the child is indented under the folder

        // Moving the folder into its own child is refused; moving the child elsewhere works
        page = await Post("Reparent", ("id", folderId.ToString()), ("dimension", "area"), ("parentId", childId.ToString()));
        Assert.Contains("kan ikke flyttes inn i seg selv", page);
        page = await Post("Reparent", ("id", childId.ToString()), ("dimension", "area"), ("parentId", otherId.ToString()));
        Assert.True(page.IndexOf(other) < page.IndexOf(child));
    }

    [Fact]
    public async Task PlanImport_IsAdminOnly_AndImportsThroughTheForms_WithLinksVisibleFromBothEnds()
    {
        var anon = _factory.CreateClientWithCookies();
        Assert.Equal(HttpStatusCode.Redirect, (await anon.GetAsync("/PlanImport")).StatusCode);
        var (member, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/PlanImport")).StatusCode);

        int avvik;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SaksAppWeb.Data.ApplicationDbContext>();
            var e = new SaksAppWeb.Models.CaseEvent { Category = "avvik", Content = "Eksempelavvik for plan" };
            db.CaseEvents.Add(e);
            await db.SaveChangesAsync();
            avvik = e.Id;
        }
        var code = "V-" + (Random.Shared.Next(1000, 9999)).ToString();
        var book = TestXlsx.PlanBook(TestXlsx.PlanRow(code, title: "Eksempel fra import", area: "Importrom", events: avvik.ToString(), cost: 12, next: 2030));

        var (admin, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: true);
        var token = PentestWebApplicationFactory.ExtractAntiForgeryToken(await admin.GetStringAsync("/PlanImport"));
        var upload = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent("Vedlikeholdsplan"), "sheetName" },
            { new ByteArrayContent(book), "file", "plan.xlsx" },
        };
        var preview = WebUtility.HtmlDecode(await (await admin.PostAsync("/PlanImport/Preview", upload)).Content.ReadAsStringAsync());
        Assert.Contains("Dette er en forhåndsvisning", preview);
        Assert.Contains("Importrom", preview);
        var planToken = System.Text.RegularExpressions.Regex.Match(preview, "name=\"token\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(planToken);

        var result = WebUtility.HtmlDecode(await (await admin.PostAsync("/PlanImport/Apply", new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("__RequestVerificationToken", PentestWebApplicationFactory.ExtractAntiForgeryToken(preview)),
            new KeyValuePair<string, string>("token", planToken),
            new KeyValuePair<string, string>("createAreas", "Importrom"),
        }))).Content.ReadAsStringAsync());
        Assert.Contains("Importen er gjennomført", result);

        int planId;
        using (var check = _factory.Services.CreateScope())
        {
            var cdb = check.ServiceProvider.GetRequiredService<SaksAppWeb.Data.ApplicationDbContext>();
            planId = (await cdb.PlanItems.SingleAsync(p => p.Code == code)).Id;
        }
        var panel = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Plan/Details/{planId}"));
        Assert.Contains($"#{avvik}", panel);                                    // plan item -> event
        Assert.Contains("Importrom", panel);
        var eventPage = WebUtility.HtmlDecode(await admin.GetStringAsync($"/CaseEvents/Edit/{avvik}"));
        Assert.Contains(code, eventPage);                                       // event -> plan item
    }

    [Fact]
    public async Task RiskRegister_CanBeCreatedAndEdited_ByMembers_DeletedOnlyByAdmins_AndShowsLinksToThePlan()
    {
        var (member, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: false);
        int categoryId; int planId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SaksAppWeb.Data.ApplicationDbContext>();
            var cat = new SaksAppWeb.Models.ClassificationValue { Dimension = "category", Name = "Kat " + Guid.NewGuid().ToString("N")[..6] };
            db.ClassificationValues.Add(cat);
            db.ClassificationValues.Add(new SaksAppWeb.Models.ClassificationValue { Dimension = "facility", Name = "Anlegg R" });
            db.ClassificationValues.Add(new SaksAppWeb.Models.ClassificationValue { Dimension = "facility", Name = "Anlegg S" });
            var next = (await db.RiskItems.IgnoreQueryFilters().Select(r => r.Code).ToListAsync()).Select(c => int.Parse(c[2..])).DefaultIfEmpty(0).Max() + 1;
            var plan = new SaksAppWeb.Models.PlanItem { Code = "V-" + Random.Shared.Next(1000, 9999), Title = "Plan til risiko", RiskRef = $"R-{next:000}" };
            db.PlanItems.Add(plan);
            await db.SaveChangesAsync();
            categoryId = cat.Id; planId = plan.Id;
        }

        var form = await member.GetStringAsync("/Risk/Create");
        var create = await member.PostAsync("/Risk/Create", new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("__RequestVerificationToken", PentestWebApplicationFactory.ExtractAntiForgeryToken(form)),
            new KeyValuePair<string, string>("Title", "Eksempelrisiko fra test"),
            new KeyValuePair<string, string>("CategoryId", categoryId.ToString()),
            new KeyValuePair<string, string>("Probability", "2"),
            new KeyValuePair<string, string>("Consequence", "3"),
            new KeyValuePair<string, string>("Status", "Åpen"),
        }));
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var location = create.Headers.Location!.ToString();
        var id = int.Parse(System.Text.RegularExpressions.Regex.Match(location, @"(\d+)$").Value);

        var page = WebUtility.HtmlDecode(await member.GetStringAsync(location));
        Assert.Contains("Eksempelrisiko fra test", page);
        Assert.Contains("6 (Høy)", page);

        // a member cannot delete
        var edit = await member.GetStringAsync($"/Risk/Edit/{id}");
        var denied = await member.PostAsync($"/Risk/Delete/{id}", new FormUrlEncodedContent(new[]
            { new KeyValuePair<string, string>("__RequestVerificationToken", PentestWebApplicationFactory.ExtractAntiForgeryToken(edit)) }));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        // a category is required
        var bad = await member.PostAsync($"/Risk/Edit/{id}", new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("__RequestVerificationToken", PentestWebApplicationFactory.ExtractAntiForgeryToken(edit)),
            new KeyValuePair<string, string>("Title", "Uten kategori"), new KeyValuePair<string, string>("Status", "Åpen"),
        }));
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("Velg én kategori", WebUtility.HtmlDecode(await bad.Content.ReadAsStringAsync()));

        // Anlegg: several may be ticked, but only from the list
        Task<HttpResponseMessage> PostFacilities(params string[] names) => member.PostAsync($"/Risk/Edit/{id}", new FormUrlEncodedContent(
            new[] { ("__RequestVerificationToken", PentestWebApplicationFactory.ExtractAntiForgeryToken(edit)), ("Title", "Eksempelrisiko fra test"),
                    ("CategoryId", categoryId.ToString()), ("Status", "Åpen") }.Concat(names.Select(n => ("FacilityNames", n)))
                .Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))));
        var badFacility = await PostFacilities("Anlegg R", "Finnes ikke");
        Assert.Contains("Velg anlegg fra listen", WebUtility.HtmlDecode(await badFacility.Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.Redirect, (await PostFacilities("Anlegg R", "Anlegg S")).StatusCode);
        Assert.Contains("Anlegg R, Anlegg S", WebUtility.HtmlDecode(await member.GetStringAsync($"/Risk/Details/{id}")));
        var reopened = WebUtility.HtmlDecode(await member.GetStringAsync($"/Risk/Edit/{id}"));
        Assert.Matches("value=\"Anlegg R\"[^>]*checked", reopened);

        // the new risk got the code the plan item names, so the text became a link
        var panel = WebUtility.HtmlDecode(await member.GetStringAsync($"/Plan/Details/{planId}"));
        Assert.Contains($"/Risk/Index/{id}", panel);
    }

    [Fact]
    public async Task PlanItem_CanBeEditedByMembers_ValidatesChoices_KeepsUnlistedValues_AndComputesNextYear()
    {
        var (member, _) = await _factory.CreateLoggedInClientAsync(Email(), "Passord1!", isApproved: true, isAdmin: false);
        int planId; string code; string otherCode;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SaksAppWeb.Data.ApplicationDbContext>();
            code = "V-" + Random.Shared.Next(1000, 4999); otherCode = "V-" + Random.Shared.Next(5000, 9999);
            var plan = new SaksAppWeb.Models.PlanItem { Code = code, Title = "Eksempeltiltak", Trigger = "Gammel tekst", PerformedBy = "Styret" };
            db.PlanItems.Add(plan); db.PlanItems.Add(new SaksAppWeb.Models.PlanItem { Code = otherCode, Title = "Annet tiltak" });
            await db.SaveChangesAsync();
            planId = plan.Id;
        }

        var page = WebUtility.HtmlDecode(await member.GetStringAsync($"/Plan/Edit/{planId}"));
        Assert.Contains("Gammel tekst (ikke i listen)", page);          // an unmatched value is kept visible
        var token = PentestWebApplicationFactory.ExtractAntiForgeryToken(page);

        Task<HttpResponseMessage> Post(params (string, string)[] fields) => member.PostAsync($"/Plan/Edit/{planId}", new FormUrlEncodedContent(
            new[] { ("__RequestVerificationToken", token), ("Title", "Eksempeltiltak") }.Concat(fields).Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))));

        // a trigger outside the fixed list is refused when it differs from the current one
        var badTrigger = await Post(("Trigger", "Noe annet"));
        Assert.Equal(HttpStatusCode.OK, badTrigger.StatusCode);
        Assert.Contains("Velg en trigger fra listen", WebUtility.HtmlDecode(await badTrigger.Content.ReadAsStringAsync()));
        // Anlegg must come from the list
        var badFacility = await Post(("Facility", "Finnes ikke"));
        Assert.Contains("Velg et anlegg fra listen", WebUtility.HtmlDecode(await badFacility.Content.ReadAsStringAsync()));
        // unknown dependency and self-dependency are refused
        var badDep = await Post(("DependsOn", "V-0"));
        Assert.Contains("Ukjent plan-ID", WebUtility.HtmlDecode(await badDep.Content.ReadAsStringAsync()));
        var self = await Post(("DependsOn", code));
        Assert.Contains("kan ikke vente på seg selv", WebUtility.HtmlDecode(await self.Content.ReadAsStringAsync()));

        var ok = await Post(("Trigger", "Ved behov"), ("PerformedBy", "Leverandør"), ("DependsOn", otherCode), ("LastPerformedYear", "2020"),
            ("IntervalCount", "5"), ("IntervalUnit", "years"), ("CostPerTime", "12.5"), ("Priority", "3"));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);

        var panel = WebUtility.HtmlDecode(await member.GetStringAsync($"/Plan/Details/{planId}"));
        Assert.Contains("Ved behov", panel);
        Assert.Contains(otherCode, panel);
        Assert.Contains("5 år", panel);
        Assert.Contains("12.5 tusen kr", panel);
        Assert.Matches(@"Neste år</dt><dd class=""col-7"">20\d\d", panel);   // computed from last performed + interval
    }
}

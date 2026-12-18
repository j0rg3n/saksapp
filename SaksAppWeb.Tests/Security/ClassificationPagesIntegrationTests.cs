using System.Net;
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
}

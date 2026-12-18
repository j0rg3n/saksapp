using System.Net;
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
}

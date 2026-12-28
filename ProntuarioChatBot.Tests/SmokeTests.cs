using System.Net;

namespace ProntuarioChatBot.Tests;

/// <summary>Percorre as telas principais como administrador: nenhuma pode falhar (500/404) e todas usam o layout compartilhado.</summary>
public class SmokeTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public SmokeTests(MvcFactory f) => _f = f;

    public static IEnumerable<object[]> Pages => new[]
    {
        "/", "/Patients", "/Patients/Create", "/Appointments", "/Appointments/Create", "/Anamnesis", "/Anamnesis/Forms", "/Anamnesis/Invite",
        "/Users", "/Users/Create", "/WhatsApp", "/WhatsApp/Create", "/Knowledge", "/Knowledge/Create", "/Ai",
        "/Settings", "/Settings/Professional", "/Settings/Platform", "/Settings/Ollama", "/Settings/Evolution", "/Settings/Smtp",
    }.Select(p => new object[] { p });

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Admin_can_open_every_main_page(string url)
    {
        var (admin, _) = await _f.LoginAsync();
        var response = await admin.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} -> {(int)response.StatusCode}");
        Assert.Contains("class=\"sidebar", html);
        Assert.DoesNotContain("Exception", html);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Anonymous_users_never_see_the_pages(string url)
    {
        var response = await _f.NewClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Navigation_hides_administrative_modules_from_assistants()
    {
        var (assistant, _) = await _f.LoginAsync(UserRole.Assistant);
        var html = await assistant.GetStringAsync("/");
        Assert.DoesNotContain("href=\"/Users\"", html);
        Assert.DoesNotContain("href=\"/Settings\"", html);
        Assert.DoesNotContain("href=\"/WhatsApp\"", html);
        Assert.Contains("/Account/AccessDenied", (await assistant.GetAsync("/Settings")).Headers.Location!.OriginalString);
    }
}

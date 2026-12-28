using System.Net;

namespace ProntuarioChatBot.Tests;

/// <summary>Tour do sistema: abre sozinho até a pessoa ver ou pular, mostra só o que ela pode usar e continua no botão Ajuda.</summary>
public class TourTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public TourTests(MvcFactory f) => _f = f;

    [Fact]
    public async Task Tour_opens_by_itself_only_until_seen()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        Assert.Contains("data-auto=\"1\"", await client.GetHtmlAsync("/"));
        Assert.Contains("data-auto=\"0\"", await client.GetHtmlAsync("/Patients")); // só no painel

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostFormAsync("/Home/TourSeen", new { }, "/")).StatusCode);

        var html = await client.GetHtmlAsync("/");
        Assert.Contains("data-auto=\"0\"", html);
        Assert.Contains("id=\"tour-open\"", html);

        var (other, _) = await _f.LoginAsync(UserRole.Professional);
        Assert.Contains("data-auto=\"1\"", await other.GetHtmlAsync("/")); // cada pessoa vê uma vez
    }

    [Theory]
    [InlineData("/Patients"), InlineData("/Patients/Create"), InlineData("/Appointments"), InlineData("/Appointments/Create")]
    [InlineData("/Anamnesis"), InlineData("/Anamnesis/Invite"), InlineData("/Ai")]
    public async Task Everyday_screens_explain_themselves(string path)
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        await client.PostFormAsync("/Anamnesis/CreateStandard", new { }, "/Anamnesis/Forms"); // sem ficha não há o que enviar
        var html = await client.GetHtmlAsync(path);
        Assert.Matches("data-help=\"[^\"]+\"", html);
        Assert.Contains("data-tour=", html[html.IndexOf("id=\"content\"", StringComparison.Ordinal)..]);
    }

    [Fact]
    public async Task Tour_only_mentions_what_the_user_can_access()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Assistant, Permission.ViewPatients);
        var html = await client.GetHtmlAsync("/");
        Assert.Contains("data-tour-title=\"Pacientes\"", html);
        Assert.DoesNotContain("data-tour-title=\"Assistente de IA\"", html);
        Assert.DoesNotContain("data-tour-title=\"Administração\"", html);
    }
}

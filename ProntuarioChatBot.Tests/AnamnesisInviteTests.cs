using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ProntuarioChatBot.Tests;

/// <summary>Link para o paciente responder a anamnese sem login (<c>/f/{token}</c>).</summary>
public partial class AnamnesisInviteTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public AnamnesisInviteTests(MvcFactory f) => _f = f;

    [GeneratedRegex("id=\"invite-link\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex LinkRegex();

    private sealed record Scenario(HttpClient Staff, Patient Patient, AnamnesisForm Form, AnamnesisQuestion Required, AnamnesisQuestion Optional);

    private async Task<Scenario> NewScenarioAsync()
    {
        var (staff, _) = await _f.LoginAsync(UserRole.Professional);
        return _f.Run((db, _) =>
        {
            var now = DateTime.UtcNow;
            var patient = new Patient { FullName = $"Paciente Sigiloso {Guid.NewGuid():N}", CreatedAt = now, UpdatedAt = now };
            var required = new AnamnesisQuestion { Text = "O que te trouxe aqui?", Type = QuestionType.LongText, IsRequired = true, Order = 1 };
            var optional = new AnamnesisQuestion { Text = "Dorme bem?", Type = QuestionType.YesNo, Order = 2 };
            var form = new AnamnesisForm
            {
                Name = $"Ficha {Guid.NewGuid():N}", CreatedAt = now, UpdatedAt = now,
                Categories = { new AnamnesisCategory { Name = "Geral", Order = 1, Questions = { required, optional } } },
            };
            db.AddRange(patient, form);
            db.SaveChanges();
            return new Scenario(staff, patient, form, required, optional);
        });
    }

    /// <summary>Gera o link pela tela da equipe e devolve só o caminho (<c>/f/...</c>).</summary>
    private static async Task<string> CreateLinkAsync(Scenario s)
    {
        var page = $"/Anamnesis/Invite?patientId={s.Patient.Id}";
        var created = await s.Staff.PostFormAsync("/Anamnesis/Invite", new { patientId = s.Patient.Id, formId = s.Form.Id }, page);
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var link = LinkRegex().Match(await s.Staff.GetHtmlAsync(created.Headers.Location!.OriginalString)).Groups[1].Value;
        Assert.StartsWith("http://localhost/f/", link);
        return new Uri(link).AbsolutePath;
    }

    private static List<KeyValuePair<string, string>> Answers(Scenario s, string text = "Ansiedade no trabalho", bool consent = true)
    {
        var data = new List<KeyValuePair<string, string>> { new($"q_{s.Required.Id}", text), new($"q_{s.Optional.Id}", "Não") };
        if (consent) data.Add(new("consent", "true"));
        return data;
    }

    private Task<HttpResponseMessage> SubmitAsync(string path, List<KeyValuePair<string, string>> data) =>
        _f.NewClient().PostFormAsync(path, data, tokenPage: null);

    private int Fillings(Scenario s) => _f.Run((db, _) => db.AnamnesisFillings.Count(x => x.PatientId == s.Patient.Id));

    [Fact]
    public async Task Patient_answers_without_login_and_staff_reviews()
    {
        var s = await NewScenarioAsync();
        var path = await CreateLinkAsync(s);

        var anonymous = _f.NewClient();
        var opened = await anonymous.GetAsync(path);
        var html = await opened.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        Assert.Contains("O que te trouxe aqui?", html);
        Assert.DoesNotContain(s.Patient.FullName, html);
        Assert.False(opened.Headers.Contains("Set-Cookie"));
        Assert.Contains("no-store", opened.Headers.CacheControl!.ToString());
        Assert.Equal("no-referrer", opened.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal(0, Fillings(s)); // abrir não cria nada

        var sent = await SubmitAsync(path, Answers(s));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Contains("Respostas enviadas", await sent.Content.ReadAsStringAsync());

        var filling = _f.Run((db, _) => db.AnamnesisFillings.Include(x => x.Answers).Single(x => x.PatientId == s.Patient.Id));
        Assert.Equal(FillingStatus.Submitted, filling.Status);
        Assert.Equal("Ansiedade no trabalho", filling.Answers.Single(a => a.QuestionId == s.Required.Id).Value);
        var invite = _f.Run((db, _) => db.AnamnesisInvites.Single(i => i.PatientId == s.Patient.Id));
        Assert.Equal(filling.Id, invite.FillingId);
        Assert.Equal(AnamnesisInviteService.ConsentVersion, invite.ConsentVersion);

        var review = await s.Staff.GetHtmlAsync($"/Anamnesis/Filling/{filling.Id}");
        Assert.Contains("Ansiedade no trabalho", review);
        Assert.Contains("Respondida pelo paciente", review);
        Assert.Contains("Respondido", await s.Staff.GetHtmlAsync($"/Anamnesis/Invite?patientId={s.Patient.Id}"));

        var done = await s.Staff.PostFormAsync($"/Anamnesis/Fill/{filling.Id}",
            Answers(s).Append(new("intent", "complete")), $"/Anamnesis/Fill/{filling.Id}");
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        Assert.Equal(FillingStatus.Completed, _f.Run((db, _) => db.AnamnesisFillings.Single(x => x.Id == filling.Id).Status));
    }

    [Fact]
    public async Task Link_works_only_once()
    {
        var s = await NewScenarioAsync();
        var path = await CreateLinkAsync(s);
        await SubmitAsync(path, Answers(s));

        var again = await SubmitAsync(path, Answers(s, "Outra pessoa"));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        var reopened = await _f.NewClient().GetHtmlAsync(path, HttpStatusCode.NotFound);
        Assert.DoesNotContain("Ansiedade", reopened); // não devolve o que já foi respondido
        Assert.Equal(1, Fillings(s));
    }

    [Fact]
    public async Task Simultaneous_submissions_keep_only_the_first()
    {
        var s = await NewScenarioAsync();
        await CreateLinkAsync(s);
        using var a = _f.Services.CreateScope();
        using var b = _f.Services.CreateScope();
        var (dbA, dbB) = (a.ServiceProvider.GetRequiredService<AppDbContext>(), b.ServiceProvider.GetRequiredService<AppDbContext>());
        // Os dois envios leram o convite ainda aberto.
        var inviteA = dbA.AnamnesisInvites.Single(i => i.PatientId == s.Patient.Id);
        var inviteB = dbB.AnamnesisInvites.Single(i => i.PatientId == s.Patient.Id);
        inviteA.UsedAt = DateTime.UtcNow;
        inviteB.UsedAt = DateTime.UtcNow.AddSeconds(1);
        dbA.SaveChanges();
        Assert.ThrowsAny<DbUpdateException>(() => dbB.SaveChanges());
    }

    [Fact]
    public async Task Missing_answer_or_consent_keeps_the_link_and_what_was_typed()
    {
        var s = await NewScenarioAsync();
        var path = await CreateLinkAsync(s);

        var noConsent = await (await SubmitAsync(path, Answers(s, "Texto digitado", consent: false))).Content.ReadAsStringAsync();
        Assert.Contains("preciso aceitar o uso dos dados", noConsent);
        Assert.Contains("Texto digitado", noConsent);

        var noRequired = await (await SubmitAsync(path, Answers(s, ""))).Content.ReadAsStringAsync();
        Assert.Contains("resposta obrigatória", noRequired);

        var tooLong = await SubmitAsync(path, Answers(s, new string('a', 4001)));
        Assert.Contains("máximo de 4000", await tooLong.Content.ReadAsStringAsync());
        Assert.Equal(0, Fillings(s));

        Assert.Contains("Respostas enviadas", await (await SubmitAsync(path, Answers(s, new string('a', 4000)))).Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("inactive-patient")]
    [InlineData("inactive-form")]
    public async Task Link_that_no_longer_applies_is_refused(string reason)
    {
        var s = await NewScenarioAsync();
        var path = await CreateLinkAsync(s);
        if (reason == "revoked")
        {
            var id = _f.Run((db, _) => db.AnamnesisInvites.Single(i => i.PatientId == s.Patient.Id).Id);
            await s.Staff.PostFormAsync($"/Anamnesis/InviteCancel/{id}", new { patientId = s.Patient.Id }, $"/Anamnesis/Invite?patientId={s.Patient.Id}");
        }
        else _f.Run((db, _) =>
        {
            if (reason == "expired") db.AnamnesisInvites.Single(i => i.PatientId == s.Patient.Id).ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            if (reason == "inactive-patient") db.Patients.Single(p => p.Id == s.Patient.Id).Status = PatientStatus.Inactive;
            if (reason == "inactive-form") db.AnamnesisForms.Single(f => f.Id == s.Form.Id).IsActive = false;
            return db.SaveChanges();
        });

        await _f.NewClient().GetHtmlAsync(path, HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.NotFound, (await SubmitAsync(path, Answers(s))).StatusCode);
        Assert.Equal(0, Fillings(s));
    }

    [Fact]
    public async Task New_link_replaces_the_open_one_and_only_the_hash_is_stored()
    {
        var s = await NewScenarioAsync();
        var first = await CreateLinkAsync(s);
        var second = await CreateLinkAsync(s);
        await _f.NewClient().GetHtmlAsync(first, HttpStatusCode.NotFound);
        await _f.NewClient().GetHtmlAsync(second);

        var token = second["/f/".Length..];
        Assert.Equal(43, token.Length);
        Assert.DoesNotContain(_f.Run((db, _) => db.AnamnesisInvites.Select(i => i.TokenHash).ToList()), h => h.Contains(token));
        // O link aparece uma única vez.
        Assert.DoesNotContain("invite-link", await s.Staff.GetHtmlAsync($"/Anamnesis/Invite?patientId={s.Patient.Id}"));
    }

    [Fact]
    public async Task Answers_to_questions_of_another_form_are_ignored()
    {
        var s = await NewScenarioAsync();
        var other = await NewScenarioAsync();
        var path = await CreateLinkAsync(s);
        await SubmitAsync(path, Answers(s).Append(new($"q_{other.Required.Id}", "invasor")).ToList());
        Assert.False(_f.Run((db, _) => db.AnamnesisAnswers.Any(a => a.QuestionId == other.Required.Id)));
        Assert.Equal(0, Fillings(other));
    }

    [Fact]
    public async Task Creating_a_link_requires_edit_permission()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Assistant, Permission.ViewAnamnesis);
        Assert.Contains("/Account/AccessDenied", (await client.GetAsync("/Anamnesis/Invite")).Headers.Location!.OriginalString);
        Assert.Contains("/Account/Login", (await _f.NewClient().GetAsync("/Anamnesis/Invite")).Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Public_form_is_rate_limited_per_address()
    {
        async Task<HttpStatusCode> GetFrom(string ip)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/f/inexistente");
            request.Headers.Add("X-Forwarded-For", ip);
            return (await _f.NewClient().SendAsync(request)).StatusCode;
        }
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 130; i++) codes.Add(await GetFrom("203.0.113.9")); // cobre a virada de uma janela
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
        Assert.Equal(HttpStatusCode.NotFound, await GetFrom("203.0.113.10"));
    }
}

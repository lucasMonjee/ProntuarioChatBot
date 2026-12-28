using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace ProntuarioChatBot.Tests;

/// <summary>Ficha de Terapias Integrativas pelo link: tabela da família, escala, seção da terapeuta e registro da sessão.</summary>
public class IntegrativeFormTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public IntegrativeFormTests(MvcFactory f) => _f = f;

    private async Task<(HttpClient Staff, Guid PatientId, string Path, Dictionary<string, AnamnesisQuestion> Questions)> OpenAsync()
    {
        var (staff, _) = await _f.LoginAsync(UserRole.Professional);
        await staff.PostFormAsync("/Anamnesis/CreateStandard", new { }, "/Anamnesis/Forms"); // só a 1ª chamada cria
        var (patientId, formId, questions) = _f.Run((db, _) =>
        {
            var p = new Patient { FullName = "Paciente Integrativa", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            db.Patients.Add(p);
            db.SaveChanges();
            var form = db.AnamnesisForms.Include(f => f.Categories).ThenInclude(c => c.Questions).Single(f => f.Name == AnamnesisTemplates.IntegrativeTherapiesName);
            return (p.Id, form.Id, form.Categories.SelectMany(c => c.Questions).ToDictionary(q => q.Text));
        });
        var created = await staff.PostFormAsync("/Anamnesis/Invite", new { patientId, formId }, "/Anamnesis/Invite");
        var html = await staff.GetHtmlAsync(created.Headers.Location!.OriginalString);
        var link = Regex.Match(html, "id=\"invite-link\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        return (staff, patientId, new Uri(link).AbsolutePath, questions);
    }

    /// <summary>As 40 células na ordem da tela; só as informadas são preenchidas.</summary>
    private static IEnumerable<KeyValuePair<string, string>> Family(AnamnesisQuestion q, params (int Row, int Column, string Value)[] cells) =>
        Enumerable.Range(0, 40).Select(i => new KeyValuePair<string, string>($"q_{q.Id}",
            cells.FirstOrDefault(c => c.Row * 4 + c.Column == i).Value ?? ""));

    private AnamnesisFilling? Filling(Guid patientId) =>
        _f.Run((db, _) => db.AnamnesisFillings.Include(x => x.Answers).SingleOrDefault(x => x.PatientId == patientId));

    [Fact]
    public async Task Family_table_and_scale_are_saved_shown_and_editable()
    {
        var (staff, patientId, path, q) = await OpenAsync();
        var family = q["Sua família"];
        var data = Family(family, (0, 0, "José"), (0, 2, "Não"), (0, 3, "Infarto"), (9, 0, "Rita")).ToList();
        data.Add(new($"q_{q["Incômodo hoje"].Id}", "7"));

        // Erro (sem aceite): o que foi digitado na tabela continua na tela.
        var retry = await (await _f.NewClient().PostFormAsync(path, data, tokenPage: null)).Content.ReadAsStringAsync();
        Assert.Contains("value=\"Infarto\"", retry);

        data.Add(new("consent", "true"));
        var sent = await _f.NewClient().PostFormAsync(path, data, tokenPage: null);
        Assert.Contains("Respostas enviadas", await sent.Content.ReadAsStringAsync());

        var filling = Filling(patientId)!;
        var stored = filling.Answers.Single(a => a.QuestionId == family.Id).Value;
        Assert.Equal("Pai\tJosé\t\tNão\tInfarto\nCompanheiro(a)\tRita\t\t\t", stored);
        var view = await staff.GetHtmlAsync($"/Anamnesis/Filling/{filling.Id}");
        Assert.Contains("Pai — Nome: José; Vivo(a): Não; Saúde / causa da morte: Infarto", view);
        var edit = await staff.GetHtmlAsync($"/Anamnesis/Fill/{filling.Id}");
        Assert.Contains("value=\"Rita\"", edit);
        Assert.Contains("Observações da primeira sessão", edit); // a equipe vê a seção dela
    }

    [Fact]
    public async Task Staff_section_is_neither_shown_nor_accepted_on_the_patient_link()
    {
        var (_, patientId, path, q) = await OpenAsync();
        var html = await _f.NewClient().GetHtmlAsync(path);
        Assert.DoesNotContain("Observações da primeira sessão", html);
        Assert.DoesNotContain("Avaliação da terapeuta", html);

        await _f.NewClient().PostFormAsync(path, new List<KeyValuePair<string, string>>
        {
            new("consent", "true"), new($"q_{q["Profissão"].Id}", "Professora"),
            new($"q_{q["Observações da primeira sessão"].Id}", "forjado"),
        }, tokenPage: null);
        Assert.Equal("Professora", Assert.Single(Filling(patientId)!.Answers).Value);
    }

    [Fact]
    public async Task Invalid_scale_and_table_values_are_rejected()
    {
        var (_, patientId, path, q) = await OpenAsync();
        async Task<string> Send(IEnumerable<KeyValuePair<string, string>> data) =>
            await (await _f.NewClient().PostFormAsync(path, data.Append(new("consent", "true")), tokenPage: null)).Content.ReadAsStringAsync();

        Assert.Contains("0 a 10", await Send([new($"q_{q["Incômodo hoje"].Id}", "11")]));
        Assert.Contains("escolha Sim ou Não", await Send(Family(q["Sua família"], (0, 2, "Talvez"))));
        Assert.Contains("máximo de 200", await Send(Family(q["Sua família"], (0, 0, new string('a', 201)))));
        Assert.Contains("pela tela da ficha", await Send([new($"q_{q["Sua família"].Id}", "solto")]));
        Assert.Null(Filling(patientId));
    }

    [Fact]
    public async Task Unused_form_is_deleted_but_a_used_one_is_kept()
    {
        var (staff, _, path, q) = await OpenAsync(); // só o link gerado já conta como uso
        var (used, unused) = _f.Run((db, _) =>
        {
            var form = AnamnesisTemplates.IntegrativeTherapies(DateTime.UtcNow);
            form.Name = $"Ficha sem uso {Guid.NewGuid():N}";
            db.AnamnesisForms.Add(form);
            db.SaveChanges();
            var id = q["Sono"].CategoryId;
            return (db.AnamnesisCategories.Single(c => c.Id == id).FormId, form.Id);
        });

        await staff.PostFormAsync($"/Anamnesis/FormDelete/{used}", new { }, "/Anamnesis/Forms");
        Assert.Contains("não pode ser excluída", await staff.GetHtmlAsync("/Anamnesis/Forms"));
        await _f.NewClient().GetHtmlAsync(path); // o link do paciente continua valendo

        await staff.PostFormAsync($"/Anamnesis/FormDelete/{unused}", new { }, "/Anamnesis/Forms");
        Assert.Contains("Ficha excluída", await staff.GetHtmlAsync("/Anamnesis/Forms"));
        Assert.False(_f.Run((db, _) => db.AnamnesisForms.Any(f => f.Id == unused)));
        Assert.False(_f.Run((db, _) => db.AnamnesisCategories.Any(c => c.FormId == unused)));
        Assert.True(_f.Run((db, _) => db.AnamnesisForms.Any(f => f.Id == used)));

        var (viewer, _) = await _f.LoginAsync(UserRole.Assistant, Permission.ViewAnamnesis);
        var denied = await viewer.PostFormAsync($"/Anamnesis/FormDelete/{used}", new { }, "/Anamnesis");
        Assert.Contains("/Account/AccessDenied", denied.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Session_record_is_saved_with_its_number()
    {
        var (staff, _) = await _f.LoginAsync(UserRole.Professional);
        var patientId = _f.Run((db, _) =>
        {
            var p = new Patient { FullName = "Paciente Sessão", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            db.Patients.Add(p);
            db.SaveChanges();
            return p.Id;
        });
        async Task<HttpResponseMessage> Create(string when, string before) => await staff.PostFormAsync("/Appointments/Create",
            new Dictionary<string, string>
            {
                ["Input.PatientId"] = patientId.ToString(), ["Input.ScheduledAt"] = when, ["Input.Status"] = "Completed",
                ["Input.Description"] = "Sessão", ["Input.Therapy"] = "Auriculoterapia", ["Input.DiscomfortBefore"] = before,
                ["Input.DiscomfortAfter"] = "3", ["Input.Technique"] = "Ponto Shen Men",
            }.Select(kv => kv), "/Appointments/Create");

        Assert.Equal(HttpStatusCode.Redirect, (await Create("2026-10-01T10:00", "9")).StatusCode);
        var second = await Create("2026-10-08T10:00", "8");
        var html = await staff.GetHtmlAsync(second.Headers.Location!.OriginalString);
        Assert.Matches(@"Sessão nº</dt><dd>2<", html);
        Assert.Contains("Auriculoterapia", html);
        Assert.Contains("Antes: 8 · Depois: 3", html);
        Assert.Contains("Ponto Shen Men", html);

        var invalid = await Create("2026-10-15T10:00", "11");
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("Use de 0 a 10", await invalid.Content.ReadAsStringAsync());
    }
}

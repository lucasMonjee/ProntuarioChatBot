using System.Net;
using Microsoft.EntityFrameworkCore;

namespace ProntuarioChatBot.Tests;

public class AnamnesisMvcTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public AnamnesisMvcTests(MvcFactory f) => _f = f;

    private Patient NewPatient(string name = "Paciente Anamnese") => _f.Run((db, _) =>
    {
        var p = new Patient { FullName = name, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        db.Patients.Add(p);
        db.SaveChanges();
        return p;
    });

    private async Task<AnamnesisForm> SampleFormAsync(HttpClient admin)
    {
        var name = AnamnesisTemplates.IntegrativeTherapiesName;
        if (!_f.Run((db, _) => db.AnamnesisForms.Any(f => f.Name == name)))
        {
            var response = await admin.PostFormAsync("/Anamnesis/CreateStandard", new { }, "/Anamnesis/Forms");
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }
        return _f.Run((db, _) => db.AnamnesisForms.Single(f => f.Name == name));
    }

    [Fact]
    public async Task User_without_anamnesis_permission_is_denied()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Assistant, Permission.ViewPatients);
        var response = await client.GetAsync("/Anamnesis");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Viewer_can_read_but_not_fill_or_configure()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Assistant, Permission.ViewAnamnesis);
        await client.GetHtmlAsync("/Anamnesis");
        Assert.Contains("/Account/AccessDenied", (await client.GetAsync("/Anamnesis/Start")).Headers.Location!.OriginalString);
        Assert.Contains("/Account/AccessDenied", (await client.GetAsync("/Anamnesis/Forms")).Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Standard_form_is_created_with_categories_and_designer_renders_it()
    {
        var (admin, _) = await _f.LoginAsync();
        var form = await SampleFormAsync(admin);

        var full = _f.Run((db, _) => db.AnamnesisForms.Include(f => f.Categories).ThenInclude(c => c.Questions).Single(f => f.Id == form.Id));
        Assert.Equal(9, full.Categories.Count);
        Assert.Equal("Avaliação da terapeuta", Assert.Single(full.Categories, c => c.StaffOnly).Name);
        Assert.DoesNotContain(AnamnesisTemplates.IntegrativeTherapies(DateTime.UtcNow).Categories.SelectMany(c => c.Questions), q => q.IsRequired); // o termo permite não responder
        var html = await admin.GetHtmlAsync($"/Anamnesis/Design/{form.Id}");
        Assert.Contains("Queixa principal", html);
        Assert.Contains("O que trouxe você até aqui?", html);
        Assert.Contains(AnamnesisTemplates.IntegrativeTherapiesName, await admin.GetHtmlAsync("/Anamnesis/Forms"));
    }

    [Fact]
    public async Task Professional_configures_a_form_with_categories_and_questions()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        var create = await client.PostFormAsync("/Anamnesis/FormCreate",
            new { Name = $"Formulário {Guid.NewGuid():N}", IsActive = "true" }, "/Anamnesis/FormCreate");
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var form = _f.Run((db, _) => db.AnamnesisForms.OrderByDescending(f => f.CreatedAt).First());

        var cat = await client.PostFormAsync($"/Anamnesis/CategoryCreate?formId={form.Id}",
            new Dictionary<string, string> { ["Input.Name"] = "Sono" }.Select(kv => kv), $"/Anamnesis/CategoryCreate?formId={form.Id}");
        Assert.Equal(HttpStatusCode.Redirect, cat.StatusCode);
        var category = _f.Run((db, _) => db.AnamnesisCategories.Single(c => c.FormId == form.Id));

        var bad = await client.PostFormAsync($"/Anamnesis/QuestionCreate?categoryId={category.Id}",
            new Dictionary<string, string> { ["Input.Text"] = "Como dorme?", ["Input.Type"] = "SingleChoice", ["Input.Options"] = "Bem", ["Input.IsActive"] = "true" }.Select(kv => kv),
            $"/Anamnesis/QuestionCreate?categoryId={category.Id}");
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("ao menos duas opções", await bad.Content.ReadAsStringAsync());

        var ok = await client.PostFormAsync($"/Anamnesis/QuestionCreate?categoryId={category.Id}",
            new Dictionary<string, string> { ["Input.Text"] = "Como dorme?", ["Input.Type"] = "SingleChoice", ["Input.Options"] = "Bem\r\nMal", ["Input.IsActive"] = "true", ["Input.IsRequired"] = "true" }.Select(kv => kv),
            $"/Anamnesis/QuestionCreate?categoryId={category.Id}");
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        var q = _f.Run((db, _) => db.AnamnesisQuestions.Single(x => x.CategoryId == category.Id));
        Assert.Equal("Bem\nMal", q.Options);
        Assert.True(q.IsRequired);
        Assert.Contains("Como dorme?", await client.GetHtmlAsync($"/Anamnesis/Design/{form.Id}"));
    }

    [Fact]
    public async Task Filling_requires_mandatory_answers_to_complete_but_allows_a_draft()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        var form = await SampleFormAsync(client);
        var patient = NewPatient();

        var start = await client.PostFormAsync("/Anamnesis/Start", new { patientId = patient.Id, formId = form.Id }, "/Anamnesis/Start");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var filling = _f.Run((db, _) => db.AnamnesisFillings.Single(x => x.PatientId == patient.Id));
        Assert.Equal(FillingStatus.Pending, filling.Status);
        await client.GetHtmlAsync($"/Anamnesis/Fill/{filling.Id}");

        var required = _f.Run((db, _) =>
        {
            var q = db.AnamnesisQuestions.Single(q => q.Text.StartsWith("O que trouxe você"));
            q.IsRequired = true;
            db.SaveChanges();
            return q;
        });
        var sleep = _f.Run((db, _) => db.AnamnesisQuestions.Single(q => q.Text == "Sono"));
        var habits = _f.Run((db, _) => db.AnamnesisQuestions.Single(q => q.Text.StartsWith("Emoções mais")));

        // Concluir sem a obrigatória é rejeitado e mantém o que foi digitado.
        var rejected = await client.PostFormAsync($"/Anamnesis/Fill/{filling.Id}", new List<KeyValuePair<string, string>>
        {
            new("intent", "complete"), new($"q_{sleep.Id}", "Bom"),
        }, $"/Anamnesis/Fill/{filling.Id}");
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        var html = await rejected.Content.ReadAsStringAsync();
        Assert.Contains("resposta obrigatória", html);

        // Rascunho salva parcial e vira "em andamento".
        var draft = await client.PostFormAsync($"/Anamnesis/Fill/{filling.Id}", new List<KeyValuePair<string, string>>
        {
            new("intent", "save"), new($"q_{sleep.Id}", "Bom"), new($"q_{habits.Id}", "Ansiedade"), new($"q_{habits.Id}", "Medo"),
        }, $"/Anamnesis/Fill/{filling.Id}");
        Assert.Equal(HttpStatusCode.Redirect, draft.StatusCode);
        Assert.Equal(FillingStatus.InProgress, _f.Run((db, _) => db.AnamnesisFillings.Single(x => x.Id == filling.Id).Status));
        Assert.Equal("Ansiedade\nMedo", _f.Run((db, _) => db.AnamnesisAnswers.Single(a => a.FillingId == filling.Id && a.QuestionId == habits.Id).Value));

        // Concluir com tudo certo.
        var done = await client.PostFormAsync($"/Anamnesis/Fill/{filling.Id}", new List<KeyValuePair<string, string>>
        {
            new("intent", "complete"), new($"q_{required.Id}", "Ansiedade"), new($"q_{sleep.Id}", "Bom"),
        }, $"/Anamnesis/Fill/{filling.Id}");
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        var finished = _f.Run((db, _) => db.AnamnesisFillings.Single(x => x.Id == filling.Id));
        Assert.Equal(FillingStatus.Completed, finished.Status);
        Assert.NotNull(finished.CompletedAt);

        var view = await client.GetHtmlAsync($"/Anamnesis/Filling/{filling.Id}");
        Assert.Contains("Ansiedade", view);
        Assert.Contains("Concluída", view);
        Assert.Contains("Paciente Anamnese", await client.GetHtmlAsync($"/Anamnesis?patientId={patient.Id}"));
    }

    [Fact]
    public async Task Invalid_choice_value_is_rejected()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        var form = await SampleFormAsync(client);
        var patient = NewPatient("Paciente Opção");
        await client.PostFormAsync("/Anamnesis/Start", new { patientId = patient.Id, formId = form.Id }, "/Anamnesis/Start");
        var filling = _f.Run((db, _) => db.AnamnesisFillings.Single(x => x.PatientId == patient.Id));
        var sleep = _f.Run((db, _) => db.AnamnesisQuestions.Single(q => q.Text == "Sono"));

        var response = await client.PostFormAsync($"/Anamnesis/Fill/{filling.Id}", new List<KeyValuePair<string, string>>
        {
            new("intent", "save"), new($"q_{sleep.Id}", "Opção inexistente"),
        }, $"/Anamnesis/Fill/{filling.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("opção inválida", await response.Content.ReadAsStringAsync());
        Assert.Empty(_f.Run((db, _) => db.AnamnesisAnswers.Where(a => a.FillingId == filling.Id).ToList()));
    }

    [Fact]
    public async Task Answered_question_is_deactivated_instead_of_deleted_and_history_survives()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        var form = await SampleFormAsync(client);
        var patient = NewPatient("Paciente Histórico Ficha");
        await client.PostFormAsync("/Anamnesis/Start", new { patientId = patient.Id, formId = form.Id }, "/Anamnesis/Start");
        var filling = _f.Run((db, _) => db.AnamnesisFillings.Single(x => x.PatientId == patient.Id));
        var q = _f.Run((db, _) => db.AnamnesisQuestions.Single(x => x.Text.StartsWith("Quem criou")));
        await client.PostFormAsync($"/Anamnesis/Fill/{filling.Id}", new List<KeyValuePair<string, string>>
            { new("intent", "save"), new($"q_{q.Id}", "Com a família") }, $"/Anamnesis/Fill/{filling.Id}");

        var delete = await client.PostFormAsync($"/Anamnesis/QuestionDelete/{q.Id}", new { }, $"/Anamnesis/Design/{form.Id}");

        Assert.Equal(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.False(_f.Run((db, _) => db.AnamnesisQuestions.Single(x => x.Id == q.Id).IsActive));
        Assert.Contains("Com a família", await client.GetHtmlAsync($"/Anamnesis/Filling/{filling.Id}"));
    }

    [Fact]
    public async Task Patient_status_and_unknown_ids_are_handled()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        await client.GetHtmlAsync($"/Anamnesis/Filling/{Guid.NewGuid()}", HttpStatusCode.NotFound);
        await client.GetHtmlAsync($"/Anamnesis/Design/{Guid.NewGuid()}", HttpStatusCode.NotFound);

        var response = await client.PostFormAsync("/Anamnesis/Start", new { }, "/Anamnesis/Start");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Selecione o paciente e o formulário.", await response.Content.ReadAsStringAsync());
    }
}

using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace ProntuarioChatBot.Tests;

public class AiMvcTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public AiMvcTests(MvcFactory f) => _f = f;

    private Patient NewPatient(AppUser user, bool read = true, bool write = false, string name = "Paciente IA") => _f.Run((db, _) =>
    {
        var p = new Patient { FullName = name, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        db.Patients.Add(p);
        if (read || write)
            db.UserPatientAccesses.Add(new UserPatientAccess { UserId = user.Id, PatientId = p.Id, CanRead = true, CanWrite = write, CreatedAt = DateTime.UtcNow });
        db.SaveChanges();
        return p;
    });

    private static async Task<Guid> OpenChatAsync(HttpClient client, Guid patientId)
    {
        var response = await client.PostFormAsync("/Ai/New", new { patientId }, "/Ai");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        return Guid.Parse(location[(location.LastIndexOf('/') + 1)..]);
    }

    private static async Task<JsonElement> SendAsync(HttpClient client, Guid chatId, string text, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.PostJsonAsync($"/Ai/Send/{chatId}", new { text }, $"/Ai/Chat/{chatId}");
        Assert.Equal(expected, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    [Fact]
    public async Task User_without_ai_permission_is_denied()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Assistant);
        var response = await client.GetAsync("/Ai");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Chat_with_an_accessible_patient_answers_and_is_persisted_with_sources()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, name: "Maria Contexto");
        await client.GetHtmlAsync("/Ai");
        var chatId = await OpenChatAsync(client, patient.Id);

        _f.Ollama.CallTool("get_patient", new { patientId = patient.Id }).Say("Maria está em acompanhamento.");
        var json = await SendAsync(client, chatId, "Quem é este paciente?");

        var message = json.GetProperty("messages")[0];
        Assert.Equal("Assistant", message.GetProperty("role").GetString());
        Assert.Equal("Maria está em acompanhamento.", message.GetProperty("content").GetString());
        Assert.Contains("Cadastro do paciente", message.GetProperty("sources").EnumerateArray().Select(x => x.GetString()));

        // O modelo recebeu o paciente em foco e a pergunta; nada de dados de outros pacientes.
        var firstCall = _f.Ollama.Calls[^2];
        Assert.Contains("Maria Contexto", firstCall[0]["content"]!.GetValue<string>());
        Assert.Equal("Quem é este paciente?", firstCall[^1]["content"]!.GetValue<string>());

        var page = await client.GetHtmlAsync($"/Ai/Chat/{chatId}");
        Assert.Contains("Maria está em acompanhamento.", page);
        Assert.Contains("Fontes utilizadas", page);
        Assert.Contains("Quem é este paciente?", page);
    }

    [Fact]
    public async Task Chat_cannot_be_opened_for_a_patient_without_access()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var stranger = NewPatient(user, read: false, name: "Sem Acesso");

        var response = await client.PostFormAsync("/Ai/New", new { patientId = stranger.Id }, "/Ai");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith("/Ai", response.Headers.Location!.OriginalString);
        Assert.Contains("não tem acesso", await client.GetHtmlAsync("/Ai"));
        Assert.Empty(_f.Run((db, _) => db.AiChats.Where(c => c.PatientId == stranger.Id).ToList()));
    }

    [Fact]
    public async Task Revoked_access_blocks_further_messages_and_hides_the_patient_context()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, name: "Acesso Revogado");
        var chatId = await OpenChatAsync(client, patient.Id);

        _f.Run((db, _) => { db.UserPatientAccesses.RemoveRange(db.UserPatientAccesses.Where(a => a.PatientId == patient.Id)); db.SaveChanges(); return 0; });

        var json = await SendAsync(client, chatId, "Oi", HttpStatusCode.BadRequest);
        Assert.Contains("acesso", json.GetProperty("error").GetString());
        var page = await client.GetHtmlAsync($"/Ai/Chat/{chatId}");
        Assert.DoesNotContain("Acesso Revogado", page.Replace("Análise", ""));
        Assert.Contains("somente para leitura", page);
    }

    [Fact]
    public async Task Sensitive_write_waits_for_confirmation_and_only_runs_after_the_user_confirms()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, write: true, name: "Paciente Gravação");
        var chatId = await OpenChatAsync(client, patient.Id);

        _f.Ollama.CallTool("add_record_entry", new { patientId = patient.Id, content = "Paciente relatou melhora do sono." }).Say("Vou registrar, aguarde a confirmação.");
        var json = await SendAsync(client, chatId, "Registre: paciente relatou melhora do sono.");

        var confirm = json.GetProperty("messages").EnumerateArray().Single(m => m.TryGetProperty("confirmation", out var c) && c.ValueKind == JsonValueKind.Object);
        var confirmationId = confirm.GetProperty("confirmation").GetProperty("id").GetGuid();
        Assert.Empty(_f.Run((db, _) => db.RecordEntries.Where(r => r.PatientId == patient.Id).ToList())); // nada gravado ainda

        var decision = await client.PostJsonAsync($"/Ai/Decide/{chatId}", new { confirmationId, approve = true }, $"/Ai/Chat/{chatId}");
        Assert.Equal(HttpStatusCode.OK, decision.StatusCode);
        var entry = Assert.Single(_f.Run((db, _) => db.RecordEntries.Where(r => r.PatientId == patient.Id).ToList()));
        Assert.Equal(user.Id, entry.AuthorUserId);
        Assert.Contains("Paciente relatou melhora do sono.", entry.Content);

        // O mesmo pedido não pode ser reaproveitado.
        var again = await client.PostJsonAsync($"/Ai/Decide/{chatId}", new { confirmationId, approve = true }, $"/Ai/Chat/{chatId}");
        var againText = JsonDocument.Parse(await again.Content.ReadAsStringAsync()).RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Contains("expirou ou já foi respondida", againText);
        Assert.Single(_f.Run((db, _) => db.RecordEntries.Where(r => r.PatientId == patient.Id).ToList()));
    }

    [Fact]
    public async Task Declined_confirmation_changes_nothing()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, write: true, name: "Paciente Recusa");
        var chatId = await OpenChatAsync(client, patient.Id);

        _f.Ollama.CallTool("add_record_entry", new { patientId = patient.Id, content = "Não gravar." }).Say("Aguardando.");
        var json = await SendAsync(client, chatId, "Registre algo");
        var confirmationId = json.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("confirmation"))
            .First(c => c.ValueKind == JsonValueKind.Object).GetProperty("id").GetGuid();

        var decision = await client.PostJsonAsync($"/Ai/Decide/{chatId}", new { confirmationId, approve = false }, $"/Ai/Chat/{chatId}");

        var decisionText = JsonDocument.Parse(await decision.Content.ReadAsStringAsync()).RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Contains("cancelada", decisionText);
        Assert.Empty(_f.Run((db, _) => db.RecordEntries.Where(r => r.PatientId == patient.Id).ToList()));
    }

    [Fact]
    public async Task Write_tool_is_denied_without_write_access_and_asks_for_no_confirmation()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, write: false, name: "Somente Leitura");
        var chatId = await OpenChatAsync(client, patient.Id);

        _f.Ollama.CallTool("add_record_entry", new { patientId = patient.Id, content = "x" }).Say("Não consegui gravar.");
        var json = await SendAsync(client, chatId, "Grave algo");

        Assert.DoesNotContain(json.GetProperty("messages").EnumerateArray(), m => m.GetProperty("confirmation").ValueKind == JsonValueKind.Object);
        Assert.Empty(_f.Run((db, _) => db.PendingConfirmations.Where(c => c.SessionId == chatId).ToList()));
        Assert.Empty(_f.Run((db, _) => db.RecordEntries.Where(r => r.PatientId == patient.Id).ToList()));
    }

    [Fact]
    public async Task Another_users_chat_is_not_found()
    {
        var (owner, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user);
        var chatId = await OpenChatAsync(owner, patient.Id);

        var (intruder, _) = await _f.LoginAsync(UserRole.Professional);
        await intruder.GetHtmlAsync($"/Ai/Chat/{chatId}", HttpStatusCode.NotFound);
        var response = await intruder.PostJsonAsync($"/Ai/Send/{chatId}", new { text = "oi" }, "/Ai");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Analysis_creates_a_structured_chat_listed_among_previous_analyses()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, name: "Paciente Análise");
        _f.Ollama.CallTool("get_patient_records", new { patientId = patient.Id }).Say("1) Resumo do caso: ...");

        var response = await client.PostFormAsync("/Ai/StartAnalysis", new { patientId = patient.Id }, "/Ai");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var chat = _f.Run((db, _) => db.AiChats.Single(c => c.PatientId == patient.Id));
        Assert.Equal(ChatKind.Analysis, chat.Kind);
        var html = await client.GetHtmlAsync($"/Ai/Chat/{chat.Id}");
        Assert.Contains("Resumo do caso", html);
        Assert.Contains("Anotações do prontuário", html); // fonte utilizada
        Assert.Contains("Análises anteriores", html);
    }

    [Fact]
    public async Task Analysis_receives_the_record_even_if_the_model_consults_nothing()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, name: "Paciente Dados");
        var other = NewPatient(user, name: "Outro Paciente");
        _f.Run((db, _) =>
        {
            var now = DateTime.UtcNow;
            var question = new AnamnesisQuestion { Text = "Motivo da consulta?", Type = QuestionType.LongText, Order = 1 };
            var form = new AnamnesisForm
            {
                Name = $"Ficha {Guid.NewGuid():N}", CreatedAt = now, UpdatedAt = now,
                Categories = { new AnamnesisCategory { Name = "Geral", Order = 1, Questions = { question } } },
            };
            db.Add(form);
            db.Add(new AnamnesisFilling
            {
                PatientId = patient.Id, FormId = form.Id, AuthorUserId = user.Id, Status = FillingStatus.Submitted, CreatedAt = now, UpdatedAt = now,
                Answers = { new AnamnesisAnswer { QuestionId = question.Id, Value = "Insônia há dois meses" } },
            });
            db.Add(new Appointment
            {
                PatientId = patient.Id, ProfessionalUserId = user.Id, ScheduledAt = DateTime.Today, Description = "Primeira sessão",
                Evolution = "Dormiu melhor", CreatedAt = now, UpdatedAt = now,
            });
            db.Add(new RecordEntry { PatientId = patient.Id, AuthorUserId = user.Id, Content = "Anotação do paciente", CreatedAt = now });
            db.Add(new RecordEntry { PatientId = other.Id, AuthorUserId = user.Id, Content = "Segredo alheio", CreatedAt = now });
            return db.SaveChanges();
        });
        _f.Ollama.Say("1) Resumo do caso: insônia.");

        await client.PostFormAsync("/Ai/StartAnalysis", new { patientId = patient.Id }, "/Ai");

        var system = _f.Ollama.Calls[^1][0]["content"]!.GetValue<string>();
        Assert.Contains("Insônia há dois meses", system);
        Assert.Contains("Dormiu melhor", system);
        Assert.Contains("Anotação do paciente", system);
        Assert.DoesNotContain("Segredo alheio", system);
        Assert.DoesNotContain("[id:", system);
        var sources = _f.Run((db, _) => db.AiChatMessages.Single(m => m.Role == MessageRole.Assistant
            && db.AiChats.Any(c => c.Id == m.ChatId && c.PatientId == patient.Id)).SourcesJson)!;
        Assert.Contains("Anamnese do paciente", JsonSerializer.Deserialize<List<string>>(sources)!);
    }

    [Fact]
    public async Task Observation_is_saved_only_with_write_access()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var writable = NewPatient(user, write: true, name: "Escrita");
        var readOnly = NewPatient(user, write: false, name: "Leitura");
        var c1 = await OpenChatAsync(client, writable.Id);
        var c2 = await OpenChatAsync(client, readOnly.Id);

        await client.PostFormAsync($"/Ai/AddObservation/{c1}", new { patientId = writable.Id, text = "Observação do profissional." }, $"/Ai/Chat/{c1}");
        await client.PostFormAsync($"/Ai/AddObservation/{c2}", new { patientId = readOnly.Id, text = "Não deve gravar." }, $"/Ai/Chat/{c2}");

        Assert.Single(_f.Run((db, _) => db.RecordEntries.Where(r => r.PatientId == writable.Id).ToList()));
        Assert.Empty(_f.Run((db, _) => db.RecordEntries.Where(r => r.PatientId == readOnly.Id).ToList()));
    }

    [Fact]
    public async Task Disabled_assistant_rejects_messages()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, name: "Desligado");
        var chatId = await OpenChatAsync(client, patient.Id);
        var admin = _f.Services.GetRequiredService<ISettingsAdmin>();
        var runtime = _f.Services.GetRequiredService<IRuntimeSettings>();
        var original = await runtime.GetOllamaAsync();
        try
        {
            original.Enabled = false;
            await admin.SaveAsync("Ollama", original);
            var json = await SendAsync(client, chatId, "Oi", HttpStatusCode.BadRequest);
            Assert.Contains("desligado", json.GetProperty("error").GetString());
        }
        finally
        {
            original.Enabled = true;
            await admin.SaveAsync("Ollama", original);
        }
    }

    [Fact]
    public async Task Error_reply_is_not_sent_back_to_the_model_as_its_own_answer()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var chatId = await OpenChatAsync(client, NewPatient(user).Id);
        _f.Ollama.Fail();
        var failed = await SendAsync(client, chatId, "Primeira pergunta");
        var error = failed.GetProperty("messages")[0].GetProperty("content").GetString()!;

        _f.Ollama.Say("Agora sim.");
        await SendAsync(client, chatId, "Segunda pergunta");

        var sent = _f.Ollama.Calls[^1].Select(m => m["content"]!.GetValue<string>()).ToList();
        Assert.DoesNotContain(error, sent);
        Assert.Contains("Primeira pergunta", sent);
        Assert.Contains(error, await client.GetHtmlAsync($"/Ai/Chat/{chatId}")); // a pessoa continua vendo o aviso
    }

    [Fact]
    public async Task Model_failure_returns_the_configured_error_reply_without_leaking_details()
    {
        var (client, user) = await _f.LoginAsync(UserRole.Professional);
        var patient = NewPatient(user, name: "Falha Modelo");
        var chatId = await OpenChatAsync(client, patient.Id);

        _f.Ollama.Fail();
        var json = await SendAsync(client, chatId, "Oi");

        var text = json.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Contains("Não consegui processar", text);
        Assert.DoesNotContain("ollama fora do ar", text);
    }
}

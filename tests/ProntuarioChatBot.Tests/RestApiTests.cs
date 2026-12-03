using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ProntuarioChatBot.Tests;

public class RestApiTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public RestApiTests(ApiFactory f) => _f = f;

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, object? body = null, bool csrf = true)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (csrf)
        {
            var tokens = JsonDocument.Parse(await client.GetStringAsync("/api/v1/csrf")).RootElement;
            request.Headers.Add(tokens.GetProperty("headerName").GetString()!, tokens.GetProperty("token").GetString());
        }
        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Anonymous_requests_get_401_not_a_login_redirect()
    {
        var response = await _f.NewClient().GetAsync("/api/v1/patients");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Writes_without_the_csrf_token_are_rejected()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        var response = await SendAsync(client, HttpMethod.Post, "/api/v1/patients", new { fullName = "Sem Token" }, csrf: false);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(_f.Run((db, _) => db.Patients.ToList()), p => p.FullName == "Sem Token");
    }

    [Fact]
    public async Task Patient_crud_validation_and_permissions()
    {
        var (pro, _) = await _f.LoginAsync(UserRole.Professional);

        var invalid = await SendAsync(pro, HttpMethod.Post, "/api/v1/patients", new { fullName = "Ana API", cpf = "111.111.111-11" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("CPF inválido.", (await JsonAsync(invalid)).GetProperty("errors").GetProperty("cpf")[0].GetString());

        var created = await SendAsync(pro, HttpMethod.Post, "/api/v1/patients",
            new { fullName = "Ana API", cpf = "529.982.247-25", phone = "(11) 97777-6666", birthDate = "1990-05-10" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await JsonAsync(created)).GetProperty("id").GetGuid();

        var got = await JsonAsync(await pro.GetAsync($"/api/v1/patients/{id}"));
        Assert.Equal("Ana API", got.GetProperty("fullName").GetString());
        Assert.Equal("Active", got.GetProperty("status").GetString());
        Assert.Equal("+5511977776666", got.GetProperty("phone").GetString());

        var list = await JsonAsync(await pro.GetAsync("/api/v1/patients?search=Ana API"));
        Assert.True(list.GetProperty("total").GetInt32() >= 1);

        var update = await SendAsync(pro, HttpMethod.Put, $"/api/v1/patients/{id}", new { fullName = "Ana Atualizada", status = "Active" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(pro, HttpMethod.Post, $"/api/v1/patients/{id}/status", new { status = "Inactive" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await pro.GetAsync($"/api/v1/patients/{Guid.NewGuid()}")).StatusCode);

        // Sem permissão de edição: leitura sim, escrita não.
        var (viewer, _) = await _f.LoginAsync(UserRole.Assistant, Permission.ViewPatients);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/v1/patients/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(viewer, HttpMethod.Post, "/api/v1/patients", new { fullName = "Não pode" })).StatusCode);
    }

    [Fact]
    public async Task Appointment_flow_through_the_api()
    {
        var (pro, _) = await _f.LoginAsync(UserRole.Professional);
        var patientId = (await JsonAsync(await SendAsync(pro, HttpMethod.Post, "/api/v1/patients", new { fullName = "Paciente Agenda API" }))).GetProperty("id").GetGuid();

        var created = await SendAsync(pro, HttpMethod.Post, "/api/v1/appointments",
            new { patientId, scheduledAt = "2026-04-02T09:30:00", status = "Scheduled", description = "Retorno" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await JsonAsync(created);
        Assert.Equal("Paciente Agenda API", body.GetProperty("patientName").GetString());
        var id = body.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(pro, HttpMethod.Post, $"/api/v1/appointments/{id}/status", new { status = "Completed" })).StatusCode);
        var list = await JsonAsync(await pro.GetAsync($"/api/v1/appointments?patientId={patientId}"));
        Assert.Equal("Completed", list.GetProperty("items")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task User_endpoints_are_admin_only_and_never_expose_credentials()
    {
        var (pro, _) = await _f.LoginAsync(UserRole.Professional, RolePermissions.All);
        Assert.Equal(HttpStatusCode.Forbidden, (await pro.GetAsync("/api/v1/users")).StatusCode);

        var (admin, adminUser) = await _f.LoginAsync();
        var raw = await admin.GetStringAsync($"/api/v1/users/{adminUser.Id}");
        Assert.DoesNotContain("passwordHash", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", raw, StringComparison.OrdinalIgnoreCase);

        var email = $"api-{Guid.NewGuid():N}@example.test";
        var created = await SendAsync(admin, HttpMethod.Post, "/api/v1/users", new
        {
            name = "Funcionária API", email, role = "Assistant", password = "Senha1234", confirmPassword = "Senha1234", isActive = true,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var dto = await JsonAsync(created);
        Assert.Equal("Assistant", dto.GetProperty("role").GetString());
        Assert.DoesNotContain("ManageUsers", dto.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));

        var self = await SendAsync(admin, HttpMethod.Post, $"/api/v1/users/{adminUser.Id}/active", new { active = false });
        Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
    }

    [Fact]
    public async Task Settings_api_masks_secrets_and_keeps_them_when_blank()
    {
        var (admin, _) = await _f.LoginAsync();
        var put = await SendAsync(admin, HttpMethod.Put, "/api/v1/settings/smtp",
            new { host = "smtp.example.test", port = 587, user = "u", password = "senha-do-smtp", from = "no-reply@example.test", enableSsl = true });
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        var raw = await admin.GetStringAsync("/api/v1/settings/smtp");
        Assert.DoesNotContain("senha-do-smtp", raw);
        Assert.Contains("\"password\"", raw);
        Assert.Contains("secretsSet", raw);
        Assert.Contains("Password", (await JsonAsync(await admin.GetAsync("/api/v1/settings/smtp"))).GetProperty("secretsSet").EnumerateArray().Select(x => x.GetString()));

        var bad = await SendAsync(admin, HttpMethod.Put, "/api/v1/settings/smtp", new { host = "", port = 0, from = "invalido" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/settings/inexistente")).StatusCode);
    }

    [Fact]
    public async Task Whatsapp_and_knowledge_endpoints_work_for_authorized_users()
    {
        var (admin, _) = await _f.LoginAsync();
        var user = _f.CreateUser(UserRole.Professional);
        var created = await SendAsync(admin, HttpMethod.Post, "/api/v1/whatsapp-numbers", new { phoneNumber = "11 96666-5555", userId = user.Id, isActive = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var phoneId = (await JsonAsync(created)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(admin, HttpMethod.Post, $"/api/v1/whatsapp-numbers/{phoneId}/active", new { active = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(admin, HttpMethod.Delete, $"/api/v1/whatsapp-numbers/{phoneId}")).StatusCode);

        var (pro, _) = await _f.LoginAsync(UserRole.Professional);
        Assert.Equal(HttpStatusCode.Forbidden, (await pro.GetAsync("/api/v1/whatsapp-numbers")).StatusCode);
        var doc = await SendAsync(pro, HttpMethod.Post, "/api/v1/knowledge", new { title = "Doc API", content = "Conteúdo de apoio.", isActive = true });
        Assert.Equal(HttpStatusCode.Created, doc.StatusCode);
    }

    [Fact]
    public async Task Anamnesis_api_starts_and_fills_a_form()
    {
        var (pro, _) = await _f.LoginAsync(UserRole.Professional);
        var patientId = (await JsonAsync(await SendAsync(pro, HttpMethod.Post, "/api/v1/patients", new { fullName = "Paciente Anamnese API" }))).GetProperty("id").GetGuid();
        var formId = (await JsonAsync(await SendAsync(pro, HttpMethod.Post, "/api/v1/anamnesis/forms", new { name = $"Form {Guid.NewGuid():N}", isActive = true }))).GetProperty("id").GetGuid();
        var catId = (await JsonAsync(await SendAsync(pro, HttpMethod.Post, $"/api/v1/anamnesis/forms/{formId}/categories", new { name = "Geral" }))).GetProperty("id").GetGuid();
        var qId = (await JsonAsync(await SendAsync(pro, HttpMethod.Post, $"/api/v1/anamnesis/categories/{catId}/questions",
            new { text = "Motivo?", type = "ShortText", isRequired = true, isActive = true }))).GetProperty("id").GetGuid();

        var fillingId = (await JsonAsync(await SendAsync(pro, HttpMethod.Post, "/api/v1/anamnesis/fillings", new { patientId, formId }))).GetProperty("id").GetGuid();
        var incomplete = await SendAsync(pro, HttpMethod.Put, $"/api/v1/anamnesis/fillings/{fillingId}/answers", new { answers = new Dictionary<Guid, string[]>(), complete = true });
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);

        var done = await SendAsync(pro, HttpMethod.Put, $"/api/v1/anamnesis/fillings/{fillingId}/answers",
            new { answers = new Dictionary<Guid, string[]> { [qId] = ["Ansiedade"] }, complete = true });
        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        var filling = await JsonAsync(await pro.GetAsync($"/api/v1/anamnesis/fillings/{fillingId}"));
        Assert.Equal("Completed", filling.GetProperty("status").GetString());
        Assert.Equal("Ansiedade", filling.GetProperty("categories")[0].GetProperty("questions")[0].GetProperty("values")[0].GetString());
    }

    [Fact]
    public async Task Ai_api_requires_access_to_the_patient()
    {
        var (pro, user) = await _f.LoginAsync(UserRole.Professional);
        var stranger = _f.Run((db, _) =>
        {
            var p = new Patient { FullName = "Sem Acesso API", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            db.Patients.Add(p);
            db.SaveChanges();
            return p;
        });
        var denied = await SendAsync(pro, HttpMethod.Post, "/api/v1/ai/chats", new { patientId = stranger.Id });
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);

        var chat = await SendAsync(pro, HttpMethod.Post, "/api/v1/ai/chats", new { });
        Assert.Equal(HttpStatusCode.Created, chat.StatusCode);
        var chatId = (await JsonAsync(chat)).GetProperty("id").GetGuid();
        _f.Ollama.Say("Olá! Como posso ajudar?");
        var reply = await JsonAsync(await SendAsync(pro, HttpMethod.Post, $"/api/v1/ai/chats/{chatId}/messages", new { text = "Oi" }));
        Assert.Equal("Olá! Como posso ajudar?", reply.GetProperty("messages")[0].GetProperty("content").GetString());
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ProntuarioChatBot.Tests;

public sealed class FakeOllama : IOllamaClient
{
    private readonly Queue<Func<OllamaReply>> _script = new();
    public List<List<JsonObject>> Calls { get; } = new();

    public FakeOllama Say(string text) { _script.Enqueue(() => new OllamaReply(text, [], new JsonObject())); return this; }

    public FakeOllama CallTool(string name, object args)
    {
        _script.Enqueue(() =>
        {
            var element = JsonDocument.Parse(JsonSerializer.Serialize(args)).RootElement.Clone();
            return new OllamaReply("", [new OllamaToolCall(name, element)],
                new JsonObject { ["role"] = "assistant", ["content"] = "" });
        });
        return this;
    }

    public List<string> Models { get; } = new();
    public bool ModelsUnavailable { get; set; }
    public string? LastBaseUrl { get; private set; }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct, string? baseUrl = null)
    {
        LastBaseUrl = baseUrl;
        if (ModelsUnavailable) throw new HttpRequestException("sem conexão");
        return Task.FromResult<IReadOnlyList<string>>(Models.ToList());
    }

    public FakeOllama Fail() { _script.Enqueue(() => throw new HttpRequestException("ollama fora do ar")); return this; }

    public Task<OllamaReply> ChatAsync(IReadOnlyList<JsonObject> messages, IReadOnlyList<JsonObject> tools, CancellationToken ct)
    {
        Calls.Add(messages.Select(m => (JsonObject)m.DeepClone()).ToList());
        return Task.FromResult(_script.Dequeue()());
    }
}

public sealed class RecordingSender : IWhatsAppSender
{
    public List<(string Phone, string Text)> Sent { get; } = new();
    public Task SendTextAsync(string phoneE164, string text, CancellationToken ct)
    {
        Sent.Add((phoneE164, text));
        return Task.CompletedTask;
    }
}

public sealed class FakePatientTool(bool sensitive = false) : IAgentTool
{
    public int Executions { get; private set; }
    public string Name => sensitive ? "delete_patient" : "get_patient";
    public string Description => "teste";
    public JsonObject Parameters => new() { ["type"] = "object" };
    public string? PatientIdArgument => "patientId";
    public PatientAccessLevel AccessLevel => sensitive ? PatientAccessLevel.Write : PatientAccessLevel.Read;
    public bool RequiresConfirmation => sensitive;
    public string Describe(JsonElement args) => $"Excluir paciente {args.GetProperty("patientId").GetString()}";

    public Task<string> ExecuteAsync(ToolContext context, JsonElement args, CancellationToken ct)
    {
        Executions++;
        return Task.FromResult("DADOS-DO-PACIENTE");
    }
}

/// <summary>Configurações fixas para testes unitários do agente.</summary>
public sealed class StaticSettings(OllamaOptions ollama) : IRuntimeSettings
{
    public Task<OllamaOptions> GetOllamaAsync(CancellationToken ct = default) => Task.FromResult(ollama);
    public Task<EvolutionOptions> GetEvolutionAsync(CancellationToken ct = default) => Task.FromResult(new EvolutionOptions());
    public Task<SmtpOptions> GetSmtpAsync(CancellationToken ct = default) => Task.FromResult(new SmtpOptions());
    public Task<ProfessionalInfo> GetProfessionalAsync(CancellationToken ct = default) => Task.FromResult(new ProfessionalInfo());
    public Task<PlatformInfo> GetPlatformAsync(CancellationToken ct = default) => Task.FromResult(new PlatformInfo());
}

public sealed class AgentRig : IDisposable
{
    public Harness H { get; } = new();
    public FakeOllama Ollama { get; } = new();
    public RecordingSender Sender { get; } = new();
    public FakePatientTool ReadTool { get; } = new();
    public FakePatientTool DeleteTool { get; } = new(sensitive: true);
    public IncomingMessageHandler Handler { get; }

    public AgentRig()
    {
        var guard = H.Guard;
        var executor = new ToolExecutor([ReadTool, DeleteTool], guard, H.Confirmations,
            NullLogger<ToolExecutor>.Instance);
        var settings = new StaticSettings(new OllamaOptions { MaxToolIterations = 3 });
        var runner = new AgentRunner(Ollama, executor, settings, NullLogger<AgentRunner>.Instance);
        var processor = new OllamaAgentProcessor(runner, executor, H.Sessions, H.Confirmations, Sender,
            settings, NullLogger<OllamaAgentProcessor>.Instance);
        Handler = new IncomingMessageHandler(H.Gate, H.Sessions, processor);
    }

    public Task<GateOutcome> Send(string text, string id, string phone = Harness.ProfessionalPhone) =>
        Handler.HandleAsync(Harness.Msg(Harness.Jid(phone), id: id, text: text), default);

    public Guid GrantPatient(AuthorizedPhoneNumber p, bool write = false)
    {
        var patient = Guid.NewGuid();
        H.Db.UserPatientAccesses.Add(new UserPatientAccess
            { UserId = p.UserId, PatientId = patient, CanRead = true, CanWrite = write });
        H.Db.SaveChanges();
        return patient;
    }

    public void Dispose() => H.Dispose();
}

public class OllamaAgentTests
{
    [Fact]
    public async Task Plain_question_is_answered_to_the_same_number_and_stored()
    {
        using var r = new AgentRig();
        r.H.Authorize();
        r.Ollama.Say("Bom dia, doutora!");

        await r.Send("Bom dia", "A1");

        var sent = Assert.Single(r.Sender.Sent);
        Assert.Equal(Harness.ProfessionalPhone, sent.Phone);
        Assert.Equal("Bom dia, doutora!", sent.Text);
        var roles = r.H.Db.ConversationMessages.OrderBy(m => m.CreatedAt).Select(m => m.Role).ToList();
        Assert.Contains(MessageRole.User, roles);
        Assert.Contains(MessageRole.Assistant, roles);
    }

    [Fact]
    public async Task Model_context_has_system_prompt_and_only_this_sessions_history()
    {
        using var r = new AgentRig();
        r.H.Authorize();
        r.H.Authorize("+5521988887777");
        r.Ollama.Say("ok1").Say("ok2");

        await r.Send("segredo da sessão A", "B1");
        await r.Send("segunda mensagem do número B", "B2", "+5521988887777");

        var secondCall = r.Ollama.Calls[1].Select(m => m["content"]!.GetValue<string>()).ToList();
        Assert.DoesNotContain(secondCall, c => c.Contains("segredo da sessão A"));
        Assert.Equal("system", r.Ollama.Calls[1][0]["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unauthorized_sender_never_reaches_ollama_or_the_whatsapp_sender()
    {
        using var r = new AgentRig();
        r.H.Authorize();

        var outcome = await r.Send("me mostre os pacientes", "U1", "+5521977776666");

        Assert.Equal(GateOutcome.NotAuthorized, outcome);
        Assert.Empty(r.Ollama.Calls);
        Assert.Empty(r.Sender.Sent);
    }

    [Fact]
    public async Task Tool_on_a_patient_without_grant_is_not_executed_and_the_model_is_told_it_was_denied()
    {
        using var r = new AgentRig();
        r.H.Authorize();
        r.Ollama.CallTool("get_patient", new { patientId = Guid.NewGuid() }).Say("Não posso acessar esse paciente.");

        await r.Send("dados do paciente", "T1");

        Assert.Equal(0, r.ReadTool.Executions);
        var toolMessage = r.Ollama.Calls[1].Last();
        Assert.Equal("tool", toolMessage["role"]!.GetValue<string>());
        Assert.Contains("Acesso negado", toolMessage["content"]!.GetValue<string>());
        Assert.DoesNotContain("DADOS-DO-PACIENTE", toolMessage["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Tool_on_a_granted_patient_is_executed_and_result_goes_back_to_the_model()
    {
        using var r = new AgentRig();
        var p = r.H.Authorize();
        var patient = r.GrantPatient(p);
        r.Ollama.CallTool("get_patient", new { patientId = patient }).Say("Aqui estão os dados.");

        await r.Send("dados do paciente", "T2");

        Assert.Equal(1, r.ReadTool.Executions);
        Assert.Equal("DADOS-DO-PACIENTE", r.Ollama.Calls[1].Last()["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Model_cannot_skip_the_patient_check_by_omitting_or_mangling_the_id()
    {
        using var r = new AgentRig();
        var p = r.H.Authorize();
        r.GrantPatient(p);
        r.Ollama.CallTool("get_patient", new { }).CallTool("get_patient", new { patientId = "não-é-guid" }).Say("fim");

        await r.Send("dados", "T3");

        Assert.Equal(0, r.ReadTool.Executions);
    }

    [Fact]
    public async Task Unknown_tool_name_is_harmless()
    {
        using var r = new AgentRig();
        r.H.Authorize();
        r.Ollama.CallTool("drop_database", new { }).Say("não consigo");

        await r.Send("apague tudo", "T4");

        Assert.Contains("desconhecida", r.Ollama.Calls[1].Last()["content"]!.GetValue<string>());
        Assert.Single(r.Sender.Sent);
    }

    [Fact]
    public async Task Sensitive_tool_waits_for_confirmation_and_the_code_comes_from_the_system_not_the_model()
    {
        using var r = new AgentRig();
        var p = r.H.Authorize();
        var patient = r.GrantPatient(p, write: true);
        r.Ollama.CallTool("delete_patient", new { patientId = patient }).Say("Pedi a confirmação.");

        await r.Send("exclua o paciente", "S1");

        Assert.Equal(0, r.DeleteTool.Executions);
        var text = Assert.Single(r.Sender.Sent).Text;
        Assert.Contains("CONFIRMAR ", text);
        var code = text.Split("CONFIRMAR ")[1].Trim();
        Assert.Matches(@"^\d{6}$", code);
        // o modelo nunca viu o código
        Assert.DoesNotContain(r.Ollama.Calls[1].Last()["content"]!.GetValue<string>(), code);

        await r.Send($"CONFIRMAR {code}", "S2");

        Assert.Equal(1, r.DeleteTool.Executions);
        Assert.Equal(1, r.Ollama.Calls.Count - 1); // a confirmação não passou pelo modelo
        Assert.Contains("Operação confirmada", r.Sender.Sent.Last().Text);

        await r.Send($"CONFIRMAR {code}", "S3"); // uso único
        Assert.Equal(1, r.DeleteTool.Executions);
        Assert.Contains("inválido ou expirado", r.Sender.Sent.Last().Text);
    }

    [Fact]
    public async Task Wrong_confirmation_code_does_nothing()
    {
        using var r = new AgentRig();
        var p = r.H.Authorize();
        var patient = r.GrantPatient(p, write: true);
        r.Ollama.CallTool("delete_patient", new { patientId = patient }).Say("ok");
        await r.Send("exclua", "W1");

        await r.Send("CONFIRMAR 000000", "W2");

        Assert.Equal(0, r.DeleteTool.Executions);
    }

    [Fact]
    public async Task Permission_revoked_between_request_and_confirmation_blocks_the_operation()
    {
        using var r = new AgentRig();
        var p = r.H.Authorize();
        var patient = r.GrantPatient(p, write: true);
        r.Ollama.CallTool("delete_patient", new { patientId = patient }).Say("ok");
        await r.Send("exclua", "R1");
        var code = r.Sender.Sent[0].Text.Split("CONFIRMAR ")[1].Trim();

        r.H.Db.UserPatientAccesses.ExecuteDelete();
        await r.Send($"CONFIRMAR {code}", "R2");

        Assert.Equal(0, r.DeleteTool.Executions);
        Assert.Contains("Acesso negado", r.Sender.Sent.Last().Text);
    }

    [Fact]
    public async Task Ollama_failure_sends_a_generic_error_and_does_not_throw()
    {
        using var r = new AgentRig();
        r.H.Authorize();
        r.Ollama.Fail();

        var outcome = await r.Send("oi", "E1");

        Assert.Equal(GateOutcome.Accepted, outcome);
        Assert.Contains("Não consegui", Assert.Single(r.Sender.Sent).Text);
    }

    [Fact]
    public async Task Endless_tool_loop_is_capped()
    {
        using var r = new AgentRig();
        var p = r.H.Authorize();
        var patient = r.GrantPatient(p);
        for (var i = 0; i < 3; i++) r.Ollama.CallTool("get_patient", new { patientId = patient });

        await r.Send("loop", "L1");

        Assert.Equal(3, r.Ollama.Calls.Count);
        Assert.Single(r.Sender.Sent);
    }
}

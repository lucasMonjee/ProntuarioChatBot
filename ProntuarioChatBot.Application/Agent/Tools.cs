using System.Text.Json;
using System.Text.Json.Nodes;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Security;

namespace ProntuarioChatBot.Application.Agent;

/// <summary>Operação sensível aguardando confirmação. O código (WhatsApp) e o id (web) são do sistema, nunca do modelo.</summary>
public sealed record PendingAction(string Description, string Code)
{
    public Guid Id { get; init; }
}

/// <summary>Contexto da chamada: sempre o usuário e a sessão (WhatsApp) ou conversa (web) do remetente autorizado.</summary>
public sealed class ToolContext(Guid userId, Guid sessionId)
{
    public Guid UserId { get; } = userId;
    public Guid SessionId { get; } = sessionId;

    /// <summary>Confirmações pedidas nesta rodada; o código é mostrado ao usuário pelo sistema, não pelo modelo.</summary>
    public List<PendingAction> PendingConfirmations { get; } = new();

    /// <summary>Fontes consultadas nesta rodada (mostradas ao usuário junto da resposta).</summary>
    public List<string> Sources { get; } = new();

    public void AddSource(string source)
    {
        if (!string.IsNullOrWhiteSpace(source) && !Sources.Contains(source)) Sources.Add(source);
    }
}

/// <summary>
/// Ferramenta que o modelo pode chamar. Quem executa a autorização é o <see cref="ToolExecutor"/>:
/// a ferramenta só declara o que precisa e não deve (nem precisa) checar permissões por conta própria.
/// </summary>
public interface IAgentTool
{
    string Name { get; }
    string Description { get; }

    /// <summary>JSON Schema dos parâmetros.</summary>
    JsonObject Parameters { get; }

    /// <summary>
    /// Nome do argumento que carrega o id do paciente. Se informado, o executor exige permissão do usuário
    /// sobre esse paciente ANTES de executar. Ferramentas que tocam paciente DEVEM declará-lo.
    /// </summary>
    string? PatientIdArgument => null;

    /// <summary>Rótulo mostrado ao usuário como "fonte utilizada" quando a ferramenta é executada.</summary>
    string SourceLabel => Name;

    /// <summary>Use Write para qualquer ferramenta que altere dados.</summary>
    PatientAccessLevel AccessLevel => PatientAccessLevel.Read;

    /// <summary>Operações sensíveis (excluir, alterar prontuário...) só executam após o usuário confirmar o código.</summary>
    bool RequiresConfirmation => false;

    /// <summary>Texto mostrado ao usuário ao pedir confirmação.</summary>
    string Describe(JsonElement arguments) => Name;

    Task<string> ExecuteAsync(ToolContext context, JsonElement arguments, CancellationToken ct);
}

/// <summary>
/// Único caminho de execução de ferramentas (14.4). Aplica, em código e fora do alcance do modelo:
/// permissão do usuário sobre o paciente, confirmação adicional e limites de saída.
/// </summary>
public sealed class ToolExecutor(
    IEnumerable<IAgentTool> tools,
    IPatientAccessGuard guard,
    SensitiveOperationConfirmationService confirmations,
    ILogger<ToolExecutor> log)
{
    private const int MaxResultLength = 12000;
    private const string Denied = "Acesso negado ou paciente não encontrado. Informe ao usuário que não é possível acessar.";

    private readonly Dictionary<string, IAgentTool> _tools = tools.ToDictionary(t => t.Name, StringComparer.Ordinal);

    /// <param name="only">Se informado, oferece ao modelo apenas estas ferramentas.</param>
    public IReadOnlyList<JsonObject> Definitions(IReadOnlyCollection<string>? only = null) => _tools.Values.Where(t => only is null || only.Contains(t.Name)).Select(t => new JsonObject
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = t.Name,
            ["description"] = t.Description,
            ["parameters"] = t.Parameters.DeepClone(),
        },
    }).ToList();

    /// <summary>Chamada pedida pelo modelo.</summary>
    public async Task<string> ExecuteAsync(ToolContext ctx, string name, JsonElement args, CancellationToken ct)
    {
        if (!_tools.TryGetValue(name, out var tool)) return "Ferramenta desconhecida.";

        if (!await CanUseAsync(ctx, tool, args, ct)) return Denied;

        if (tool.RequiresConfirmation)
        {
            var description = tool.Describe(args);
            var (id, code) = await confirmations.RequestWithIdAsync(
                ctx.SessionId, ctx.UserId, tool.Name, description, args.GetRawText(), ct);
            ctx.PendingConfirmations.Add(new PendingAction(description, code) { Id = id });
            return "Operação sensível NÃO executada: aguarda confirmação do usuário. " +
                   "O sistema enviará o pedido de confirmação; avise apenas que a confirmação é necessária.";
        }

        return await RunAsync(ctx, tool, args, ct);
    }

    /// <summary>Execução após o usuário confirmar o código (rechecando a permissão atual).</summary>
    public async Task<string> ExecuteConfirmedAsync(ToolContext ctx, PendingConfirmation pending, CancellationToken ct)
    {
        if (!_tools.TryGetValue(pending.Operation, out var tool)) return "Operação indisponível.";

        JsonElement args;
        try { args = JsonDocument.Parse(pending.Payload).RootElement.Clone(); }
        catch (JsonException) { return "Operação inválida."; }

        // As permissões podem ter mudado entre o pedido e a confirmação.
        if (!await CanUseAsync(ctx, tool, args, ct)) return "Acesso negado.";

        return await RunAsync(ctx, tool, args, ct);
    }

    private async Task<bool> CanUseAsync(ToolContext ctx, IAgentTool tool, JsonElement args, CancellationToken ct)
    {
        if (tool.PatientIdArgument is null) return true;

        if (args.ValueKind != JsonValueKind.Object ||
            !args.TryGetProperty(tool.PatientIdArgument, out var value) ||
            value.ValueKind != JsonValueKind.String ||
            !Guid.TryParse(value.GetString(), out var patientId))
            return false;

        var allowed = await guard.CanAccessAsync(ctx.UserId, patientId, tool.AccessLevel, ct);
        if (!allowed)
            log.LogWarning("Acesso a paciente negado para a ferramenta {Tool} (usuário {UserId}).", tool.Name, ctx.UserId);
        return allowed;
    }

    private async Task<string> RunAsync(ToolContext ctx, IAgentTool tool, JsonElement args, CancellationToken ct)
    {
        try
        {
            var result = await tool.ExecuteAsync(ctx, args, ct);
            ctx.AddSource(tool.SourceLabel);
            return result.Length > MaxResultLength ? result[..MaxResultLength] + "\n[resultado truncado]" : result;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            log.LogError(ex, "Falha ao executar a ferramenta {Tool}.", tool.Name);
            return "Erro ao executar a ferramenta.";
        }
    }
}

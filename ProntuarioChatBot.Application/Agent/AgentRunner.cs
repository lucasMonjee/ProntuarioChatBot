using System.Text.Json.Nodes;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Services;

namespace ProntuarioChatBot.Application.Agent;

public enum AgentChannel { WhatsApp, Web }

/// <param name="Text">Resposta do modelo (já sem confirmações: quem apresenta o pedido de confirmação é o canal).</param>
/// <param name="Pending">Operações sensíveis aguardando o usuário; códigos/ids são gerados pelo sistema.</param>
/// <param name="Sources">Fontes consultadas pelas ferramentas nesta rodada.</param>
public sealed record AgentTurn(string Text, IReadOnlyList<PendingAction> Pending, IReadOnlyList<string> Sources);

/// <summary>
/// Motor de conversa compartilhado por WhatsApp e interface web: monta o contexto, deixa o modelo chamar
/// ferramentas (sempre via <see cref="ToolExecutor"/>, que autoriza em código) e devolve o resultado.
/// </summary>
public sealed class AgentRunner(
    IOllamaClient ollama, ToolExecutor tools, IRuntimeSettings settings, ILogger<AgentRunner> log)
{
    public async Task<AgentTurn> RunAsync(
        Guid userId, Guid sessionId, AgentChannel channel,
        IReadOnlyList<(MessageRole Role, string Content)> history, string? extraContext, CancellationToken ct,
        IReadOnlyCollection<string>? onlyTools = null)
    {
        var o = await settings.GetOllamaAsync(ct);

        var system = o.SystemPrompt + "\n" + (channel == AgentChannel.WhatsApp
            ? "Canal: WhatsApp. Respostas curtas, sem tabelas."
            : "Canal: interface web. Pode ser mais completo e organizado em tópicos.");
        if (!string.IsNullOrWhiteSpace(extraContext)) system += "\n" + extraContext;

        var messages = new List<JsonObject> { Message("system", system) };
        // Avisos de falha ficam na conversa, mas não vão ao modelo: ele os tomaria por respostas suas e os repetiria.
        messages.AddRange(history.Where(m => m.Role != MessageRole.Assistant || m.Content != o.ErrorReply).Select(m => Message(m.Role == MessageRole.Assistant ? "assistant" : "user", m.Content)));

        var definitions = tools.Definitions(onlyTools);
        var context = new ToolContext(userId, sessionId);

        for (var i = 0; i < Math.Max(1, o.MaxToolIterations); i++)
        {
            var reply = await ollama.ChatAsync(messages, definitions, ct);
            if (reply.ToolCalls.Count == 0) return Finish(reply.Content, context, o);

            messages.Add(reply.RawMessage);
            foreach (var call in reply.ToolCalls)
            {
                var result = await tools.ExecuteAsync(context, call.Name, call.Arguments, ct);
                messages.Add(new JsonObject { ["role"] = "tool", ["tool_name"] = call.Name, ["content"] = result });
            }
        }

        log.LogWarning("Limite de {Max} rodadas de ferramentas atingido na sessão {SessionId}.", o.MaxToolIterations, sessionId);
        return Finish("", context, o);
    }

    private static AgentTurn Finish(string content, ToolContext context, Configuration.OllamaOptions o)
    {
        var text = content.Trim();
        if (text.Length == 0 && context.PendingConfirmations.Count == 0) text = o.ErrorReply;
        return new AgentTurn(text, context.PendingConfirmations.ToList(), context.Sources.ToList());
    }

    private static JsonObject Message(string role, string content) => new() { ["role"] = role, ["content"] = content };
}

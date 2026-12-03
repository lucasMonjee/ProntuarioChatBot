using System.Text;
using System.Text.RegularExpressions;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Application.Sessions;

namespace ProntuarioChatBot.Application.Agent;

/// <summary>
/// Agente do WhatsApp sobre o Ollama. Só é chamado depois do <c>IncomingMessageGate</c>, então toda
/// mensagem aqui vem de um número autorizado; o destino da resposta é sempre esse mesmo número.
/// </summary>
public sealed partial class OllamaAgentProcessor(
    AgentRunner runner,
    ToolExecutor tools,
    ConversationSessionService sessions,
    SensitiveOperationConfirmationService confirmations,
    IWhatsAppSender whatsapp,
    IRuntimeSettings settings,
    ILogger<OllamaAgentProcessor> log) : IAgentProcessor
{
    // "CONFIRMAR 123456" é tratado aqui, em código: o modelo nunca vê nem decide confirmações.
    [GeneratedRegex(@"^\s*confirmar\s+(\d{6})\s*[.!]?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConfirmRegex();

    public async Task ProcessAsync(AgentRequest request, CancellationToken ct)
    {
        var o = await settings.GetOllamaAsync(ct);
        if (!o.Enabled)
        {
            log.LogWarning("Assistente de IA desativado nas configurações; mensagem da sessão {SessionId} não respondida.", request.SessionId);
            return;
        }

        string reply;
        try
        {
            var match = ConfirmRegex().Match(request.Text);
            reply = match.Success
                ? await ConfirmAsync(request, match.Groups[1].Value, ct)
                : await ChatAsync(request, o.HistoryMessages, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // Nunca registrar o conteúdo das mensagens (dados de pacientes).
            log.LogError(ex, "Falha ao processar mensagem da sessão {SessionId}.", request.SessionId);
            reply = o.ErrorReply;
        }

        try
        {
            await sessions.AppendMessageAsync(request.SessionId, request.UserId, MessageRole.Assistant, reply, ct);
            await whatsapp.SendTextAsync(request.PhoneNumber, reply, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            log.LogError(ex, "Falha ao responder na sessão {SessionId}.", request.SessionId);
        }
    }

    private async Task<string> ChatAsync(AgentRequest request, int historyMessages, CancellationToken ct)
    {
        var history = await sessions.GetHistoryAsync(request.SessionId, request.UserId, historyMessages, ct);
        var turn = await runner.RunAsync(request.UserId, request.SessionId, AgentChannel.WhatsApp,
            history.Select(m => (m.Role, m.Content)).ToList(), null, ct);

        var text = new StringBuilder(turn.Text);
        // O código de confirmação é escrito pelo sistema, não pelo modelo.
        foreach (var pending in turn.Pending)
        {
            if (text.Length > 0) text.Append("\n\n");
            text.Append($"⚠️ Confirmação necessária: {pending.Description}.\nPara confirmar, responda: CONFIRMAR {pending.Code}");
        }
        return text.ToString();
    }

    private async Task<string> ConfirmAsync(AgentRequest request, string code, CancellationToken ct)
    {
        var pending = await confirmations.TryConfirmAsync(request.SessionId, request.UserId, code, ct);
        if (pending is null) return "Código de confirmação inválido ou expirado.";

        var context = new ToolContext(request.UserId, request.SessionId);
        var result = await tools.ExecuteConfirmedAsync(context, pending, ct);
        return $"Operação confirmada: {pending.Description}\n{result}";
    }
}

namespace ProntuarioChatBot.Application.Agent;

/// <summary>
/// Contexto entregue ao agente. Contém SOMENTE mensagens já autorizadas pelo <c>IncomingMessageGate</c>.
/// O agente e todas as suas ferramentas (MCP) devem agir sempre em nome de <see cref="UserId"/>
/// e consultar <c>IPatientAccessGuard</c> antes de tocar em qualquer paciente.
/// </summary>
public sealed record AgentRequest(
    Guid UserId, Guid SessionId, Guid AuthorizedPhoneNumberId, string PhoneNumber, string Text);

/// <summary>Ponto de integração com Ollama/provedores externos/MCP (fora do escopo do controle de acesso).</summary>
public interface IAgentProcessor
{
    Task ProcessAsync(AgentRequest request, CancellationToken ct);
}

/// <summary>Implementação provisória: registra a mensagem e não responde nada.</summary>
public sealed class NoOpAgentProcessor(ILogger<NoOpAgentProcessor> log) : IAgentProcessor
{
    public Task ProcessAsync(AgentRequest request, CancellationToken ct)
    {
        log.LogWarning("Nenhum agente configurado; mensagem autorizada da sessão {SessionId} não foi processada.",
            request.SessionId);
        return Task.CompletedTask;
    }
}

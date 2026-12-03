using ProntuarioChatBot.Application.Agent;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Sessions;

namespace ProntuarioChatBot.Application.Webhook;

/// <summary>Orquestra: portão de autorização -> sessão -> agente. O agente só é chamado se o portão aceitar.</summary>
public sealed class IncomingMessageHandler(
    IncomingMessageGate gate, ConversationSessionService sessions, IAgentProcessor agent)
{
    public async Task<GateOutcome> HandleAsync(EvolutionWebhookPayload payload, CancellationToken ct)
    {
        var result = await gate.EvaluateAsync(payload, ct);
        if (result.Message is not { } m) return result.Outcome;

        var session = await sessions.GetOrCreateAsync(m.AuthorizedPhoneNumberId, m.UserId, ct);
        await sessions.AppendMessageAsync(session.Id, m.UserId, MessageRole.User, m.Text, ct);
        await agent.ProcessAsync(
            new AgentRequest(m.UserId, session.Id, m.AuthorizedPhoneNumberId, m.PhoneNumber, m.Text), ct);

        return GateOutcome.Accepted;
    }
}

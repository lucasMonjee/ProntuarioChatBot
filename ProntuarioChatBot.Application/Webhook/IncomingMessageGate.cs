using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Configuration;
using ProntuarioChatBot.Domain;

namespace ProntuarioChatBot.Application.Webhook;

public enum GateOutcome
{
    Accepted,
    IgnoredEvent,
    IgnoredInvalidPayload,
    IgnoredNotIndividual,
    IgnoredFromSelf,
    IgnoredUnidentifiedSender,
    NotAuthorized,
    UserNotAllowed,
    IgnoredNoText,
    Duplicate,
    RateLimited,
}

public sealed record AcceptedMessage(
    Guid AuthorizedPhoneNumberId, Guid UserId, string PhoneNumber, string MessageId, string Text, string? PushName);

public sealed record GateResult(GateOutcome Outcome, AcceptedMessage? Message = null);

/// <summary>
/// Portão de autorização (14.2 e 14.6). Roda no backend, antes de qualquer processamento por IA.
/// Qualquer resultado diferente de <see cref="GateOutcome.Accepted"/> significa: não responder,
/// não consultar pacientes, não acionar Ollama/provedores externos/MCP.
/// Efeitos colaterais (idempotência, limite de taxa) só ocorrem DEPOIS da autorização, para que
/// números não autorizados não consumam recursos nem deixem rastro no banco.
/// </summary>
public sealed class IncomingMessageGate(
    IAuthorizedPhoneRepository phones,
    IConversationRepository conversations,
    IMessageRateLimiter rateLimiter,
    IOptions<WebhookOptions> options,
    TimeProvider time,
    ILogger<IncomingMessageGate> log)
{
    private const int MaxTextLength = 4000;

    public async Task<GateResult> EvaluateAsync(EvolutionWebhookPayload payload, CancellationToken ct)
    {
        var o = options.Value;

        // Somente mensagens recebidas; demais eventos (status, presença, conexão...) são ignorados.
        if (!IsMessageUpsert(payload.Event)) return Ignore(GateOutcome.IgnoredEvent);

        if (!string.IsNullOrWhiteSpace(o.InstanceName) &&
            !string.Equals(payload.Instance, o.InstanceName, StringComparison.Ordinal))
            return Ignore(GateOutcome.IgnoredEvent);

        var key = payload.Data?.Key;
        if (key is null || string.IsNullOrEmpty(key.RemoteJid) || string.IsNullOrEmpty(key.Id))
            return Ignore(GateOutcome.IgnoredInvalidPayload);

        // 3. Individual ou grupo? Só conversas individuais passam (grupos, broadcast, newsletter caem fora).
        var jid = key.RemoteJid;
        var isIndividual = (jid.EndsWith("@s.whatsapp.net") || jid.EndsWith("@c.us") || jid.EndsWith("@lid"))
                           && string.IsNullOrEmpty(key.Participant);
        if (!isIndividual) return Ignore(GateOutcome.IgnoredNotIndividual);

        // 4. Mensagens do próprio número conectado (inclui as respostas do bot) são ignoradas.
        if (key.FromMe) return Ignore(GateOutcome.IgnoredFromSelf);

        // 2. Número de origem.
        var phone = PhoneNumberNormalizer.FromJid(jid)
                    ?? PhoneNumberNormalizer.FromJid(key.RemoteJidAlt)
                    ?? PhoneNumberNormalizer.FromJid(key.SenderPn);
        if (phone is null) return Ignore(GateOutcome.IgnoredUnidentifiedSender);

        var connected = PhoneNumberNormalizer.FromJid(payload.Sender)
                        ?? PhoneNumberNormalizer.Normalize(o.ConnectedNumber);
        if (connected is not null && phone == connected) return Ignore(GateOutcome.IgnoredFromSelf, phone);

        // 5-7. Número cadastrado e ativo; usuário associado ativo e com permissão de usar o agente.
        var variants = PhoneNumberNormalizer.LookupVariants(phone);
        var entry = await phones.FindForGateAsync(variants, ct);

        if (entry is null || !entry.IsActive)
        {
            log.LogWarning("Mensagem de número não autorizado ignorada ({Phone}).", PhoneNumberNormalizer.Mask(phone));
            return new GateResult(GateOutcome.NotAuthorized);
        }

        if (!entry.UserActive || !entry.CanUseAgent)
        {
            log.LogWarning("Usuário sem permissão para o agente; mensagem ignorada ({Phone}).",
                PhoneNumberNormalizer.Mask(phone));
            return new GateResult(GateOutcome.UserNotAllowed);
        }

        // A partir daqui o remetente é confiável.
        var text = ExtractText(payload.Data?.Message);
        if (text is null) return Ignore(GateOutcome.IgnoredNoText, phone);

        // Proteção contra mensagens duplicadas (reentregas do webhook). Falha real de banco propaga: falha fechada.
        if (!await conversations.TryRegisterProcessedAsync(key.Id, entry.Id, time.GetUtcNow().UtcDateTime, ct))
            return Ignore(GateOutcome.Duplicate, phone);

        // Prevenção de loops/abuso.
        if (!rateLimiter.TryAcquire(entry.Id))
        {
            log.LogWarning("Limite de mensagens por minuto excedido ({Phone}).", PhoneNumberNormalizer.Mask(phone));
            return new GateResult(GateOutcome.RateLimited);
        }

        return new GateResult(GateOutcome.Accepted,
            new AcceptedMessage(entry.Id, entry.UserId, phone, key.Id, text, payload.Data?.PushName));
    }

    private GateResult Ignore(GateOutcome outcome, string? phone = null)
    {
        log.LogDebug("Mensagem ignorada: {Outcome} ({Phone}).", outcome, PhoneNumberNormalizer.Mask(phone));
        return new GateResult(outcome);
    }

    private static bool IsMessageUpsert(string? evt) =>
        evt is not null && evt.Replace('_', '.').Equals("messages.upsert", StringComparison.OrdinalIgnoreCase);

    private static string? ExtractText(EvolutionMessageContent? message)
    {
        var text = (message?.Conversation ?? message?.ExtendedTextMessage?.Text)?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return text.Length > MaxTextLength ? text[..MaxTextLength] : text;
    }
}

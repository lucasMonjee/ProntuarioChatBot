using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Application.Sessions;

/// <summary>Expira sessões ociosas, apaga histórico antigo e limpa registros de idempotência.</summary>
public sealed class SessionMaintenance(
    IConversationRepository conversations, IOptions<ConversationSessionOptions> options, TimeProvider time)
{
    private static readonly TimeSpan ProcessedMessageRetention = TimeSpan.FromDays(7);

    public async Task RunOnceAsync(CancellationToken ct)
    {
        var o = options.Value;
        var now = time.GetUtcNow().UtcDateTime;

        await conversations.ExpireStaleAsync(
            now - TimeSpan.FromMinutes(o.IdleTimeoutMinutes), now - TimeSpan.FromMinutes(o.MaxLifetimeMinutes), now, ct);

        // Mensagens e confirmações são removidas em cascata pelo banco.
        await conversations.DeleteEndedBeforeAsync(now - TimeSpan.FromDays(o.RetentionDays), ct);
        await conversations.DeleteProcessedBeforeAsync(now - ProcessedMessageRetention, ct);
    }
}

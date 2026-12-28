using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Application.Sessions;

/// <summary>
/// Sessões de conversa isoladas por número autorizado (14.3). Toda leitura/escrita de histórico exige
/// o UserId dono da sessão, impedindo acesso cruzado entre usuários.
/// </summary>
public sealed class ConversationSessionService(
    IConversationRepository conversations, IUnitOfWork uow, IOptions<ConversationSessionOptions> options, TimeProvider time)
{
    public async Task<ConversationSession> GetOrCreateAsync(Guid phoneId, Guid userId, CancellationToken ct)
    {
        var o = options.Value;
        var now = time.GetUtcNow().UtcDateTime;

        var current = await conversations.FindActiveByPhoneAsync(phoneId, ct);
        if (current is not null)
        {
            var reason = current.ExpiryReason(userId, now, TimeSpan.FromMinutes(o.IdleTimeoutMinutes),
                TimeSpan.FromMinutes(o.MaxLifetimeMinutes));
            if (reason is null)
            {
                current.Touch(now);
                await uow.SaveChangesAsync(ct);
                return current;
            }

            current.End(reason, now);
            await uow.SaveChangesAsync(ct);
        }

        return await conversations.AddActiveSessionAsync(new ConversationSession
        {
            AuthorizedPhoneNumberId = phoneId,
            UserId = userId,
            CreatedAt = now,
            LastActivityAt = now,
        }, ct);
    }

    public async Task AppendMessageAsync(
        Guid sessionId, Guid userId, MessageRole role, string content, CancellationToken ct)
    {
        await EnsureOwnedActiveSessionAsync(sessionId, userId, ct);
        conversations.AddMessage(new ConversationMessage
        {
            SessionId = sessionId,
            Role = role,
            Content = content,
            CreatedAt = time.GetUtcNow().UtcDateTime,
        });
        await uow.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ConversationMessage>> GetHistoryAsync(
        Guid sessionId, Guid userId, int limit, CancellationToken ct)
    {
        await EnsureOwnedActiveSessionAsync(sessionId, userId, ct);
        var latest = await conversations.GetLatestMessagesAsync(sessionId, userId, limit, ct);
        latest.Reverse();
        return latest;
    }

    /// <summary>Encerra as sessões ativas de um número (ao desativar, remover ou reatribuir).</summary>
    public Task<int> EndActiveSessionsAsync(Guid phoneId, string reason, CancellationToken ct) =>
        conversations.EndActiveAsync(phoneId, reason, time.GetUtcNow().UtcDateTime, ct);

    private async Task EnsureOwnedActiveSessionAsync(Guid sessionId, Guid userId, CancellationToken ct)
    {
        if (!await conversations.IsOwnedActiveAsync(sessionId, userId, ct))
            throw new UnauthorizedAccessException("Sessão inexistente, encerrada ou de outro usuário.");
    }
}

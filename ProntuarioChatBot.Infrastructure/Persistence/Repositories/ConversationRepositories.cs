using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Infrastructure.Persistence.Repositories;

public sealed class ChatRepository(AppDbContext db) : IChatRepository
{
    public async Task<IReadOnlyList<ChatListItem>> ListAsync(Guid userId, Guid? patientId, ChatKind? kind, int take, CancellationToken ct)
    {
        var query = db.AiChats.AsNoTracking().Where(c => c.UserId == userId);
        if (patientId is { } pid) query = query.Where(c => c.PatientId == pid);
        if (kind is { } k) query = query.Where(c => c.Kind == k);
        return await (from c in query.OrderByDescending(c => c.UpdatedAt).Take(take)
                      join p in db.Patients on c.PatientId equals p.Id into pj
                      from p in pj.DefaultIfEmpty()
                      select new ChatListItem(c.Id, c.Title, c.Kind, c.PatientId, p == null ? null : p.FullName, c.UpdatedAt))
            .ToListAsync(ct);
    }

    public Task<AiChat?> GetOwnedAsync(Guid chatId, Guid userId, CancellationToken ct) =>
        db.AiChats.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chatId && c.UserId == userId, ct);

    public Task<AiChat?> FindOwnedAsync(Guid chatId, Guid userId, CancellationToken ct) =>
        db.AiChats.FirstOrDefaultAsync(c => c.Id == chatId && c.UserId == userId, ct);

    public Task<bool> IsOwnedAsync(Guid chatId, Guid userId, CancellationToken ct) =>
        db.AiChats.AsNoTracking().AnyAsync(c => c.Id == chatId && c.UserId == userId, ct);

    public Task<List<AiChatMessage>> ListMessagesAsync(Guid chatId, CancellationToken ct) =>
        db.AiChatMessages.AsNoTracking().Where(m => m.ChatId == chatId).OrderBy(m => m.CreatedAt).ToListAsync(ct);

    public async Task<List<AiChatMessage>> ListRecentMessagesAsync(Guid chatId, int take, CancellationToken ct) =>
        (await db.AiChatMessages.AsNoTracking()
            .Where(m => m.ChatId == chatId && m.ConfirmationId == null)
            .OrderByDescending(m => m.CreatedAt).Take(take).ToListAsync(ct))
        .OrderBy(m => m.CreatedAt).ToList();

    public async Task<bool> DeleteOwnedAsync(Guid chatId, Guid userId, CancellationToken ct) =>
        await db.AiChats.Where(c => c.Id == chatId && c.UserId == userId).ExecuteDeleteAsync(ct) > 0;

    public void Add(AiChat chat) => db.AiChats.Add(chat);
    public void AddMessage(AiChatMessage message) => db.AiChatMessages.Add(message);
    public void AddMessages(IEnumerable<AiChatMessage> messages) => db.AiChatMessages.AddRange(messages);
}

public sealed class ConfirmationRepository(AppDbContext db) : IConfirmationRepository
{
    public async Task<HashSet<Guid>> GetOpenIdsAsync(Guid sessionId, Guid userId, DateTime now, CancellationToken ct) =>
        (await db.PendingConfirmations.AsNoTracking()
            .Where(c => c.SessionId == sessionId && c.UserId == userId && c.ConsumedAt == null && c.ExpiresAt > now)
            .Select(c => c.Id).ToListAsync(ct)).ToHashSet();

    public Task ConsumeOpenAsync(Guid sessionId, DateTime now, CancellationToken ct) =>
        db.PendingConfirmations.Where(c => c.SessionId == sessionId && c.ConsumedAt == null)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.ConsumedAt, now), ct);

    public Task<PendingConfirmation?> FindUsableByIdAsync(Guid sessionId, Guid userId, Guid id, DateTime now, CancellationToken ct) =>
        db.PendingConfirmations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id && c.SessionId == sessionId && c.UserId == userId
                                      && c.ConsumedAt == null && c.ExpiresAt > now, ct);

    public Task<PendingConfirmation?> FindUsableByCodeAsync(Guid sessionId, Guid userId, string code, DateTime now, CancellationToken ct) =>
        db.PendingConfirmations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.SessionId == sessionId && c.UserId == userId
                                      && c.Code == code && c.ConsumedAt == null && c.ExpiresAt > now, ct);

    public async Task<bool> TryConsumeAsync(Guid id, DateTime now, CancellationToken ct) =>
        await db.PendingConfirmations.Where(c => c.Id == id && c.ConsumedAt == null)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.ConsumedAt, now), ct) == 1;

    public async Task<bool> CancelAsync(Guid sessionId, Guid userId, Guid id, DateTime now, CancellationToken ct) =>
        await db.PendingConfirmations
            .Where(c => c.Id == id && c.SessionId == sessionId && c.UserId == userId && c.ConsumedAt == null)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.ConsumedAt, now), ct) == 1;

    public Task DeleteForSessionAsync(Guid sessionId, Guid userId, CancellationToken ct) =>
        db.PendingConfirmations.Where(c => c.SessionId == sessionId && c.UserId == userId).ExecuteDeleteAsync(ct);

    public void Add(PendingConfirmation confirmation) => db.PendingConfirmations.Add(confirmation);
}

public sealed class ConversationRepository(AppDbContext db) : IConversationRepository
{
    public Task<ConversationSession?> FindActiveByPhoneAsync(Guid phoneId, CancellationToken ct) =>
        db.ConversationSessions.FirstOrDefaultAsync(s => s.AuthorizedPhoneNumberId == phoneId && s.IsActive, ct);

    public Task<bool> IsOwnedActiveAsync(Guid sessionId, Guid userId, CancellationToken ct) =>
        db.ConversationSessions.AsNoTracking().AnyAsync(s => s.Id == sessionId && s.UserId == userId && s.IsActive, ct);

    public async Task<ConversationSession> AddActiveSessionAsync(ConversationSession session, CancellationToken ct)
    {
        db.ConversationSessions.Add(session);
        try
        {
            await db.SaveChangesAsync(ct);
            return session;
        }
        catch (DbUpdateException)
        {
            // Corrida: outra requisição criou a sessão ativa deste número primeiro.
            db.ChangeTracker.Clear();
            return await db.ConversationSessions
                .FirstOrDefaultAsync(s => s.AuthorizedPhoneNumberId == session.AuthorizedPhoneNumberId && s.IsActive && s.UserId == session.UserId, ct)
                ?? throw new InvalidOperationException("Não foi possível criar a sessão de conversa.");
        }
    }

    public void AddMessage(ConversationMessage message) => db.ConversationMessages.Add(message);

    public Task<List<ConversationMessage>> GetLatestMessagesAsync(Guid sessionId, Guid userId, int limit, CancellationToken ct) =>
        db.ConversationMessages.AsNoTracking()
            .Where(m => m.SessionId == sessionId && m.Session.UserId == userId)
            .OrderByDescending(m => m.CreatedAt).Take(limit).ToListAsync(ct);

    public Task<int> EndActiveAsync(Guid phoneId, string reason, DateTime now, CancellationToken ct) =>
        db.ConversationSessions.Where(s => s.AuthorizedPhoneNumberId == phoneId && s.IsActive)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.IsActive, false)
                .SetProperty(x => x.EndedAt, now)
                .SetProperty(x => x.EndReason, reason), ct);

    public async Task<bool> TryRegisterProcessedAsync(string messageId, Guid phoneId, DateTime now, CancellationToken ct)
    {
        var record = new ProcessedWebhookMessage { MessageId = messageId, AuthorizedPhoneNumberId = phoneId, ProcessedAt = now };
        db.ProcessedWebhookMessages.Add(record);
        try
        {
            await db.SaveChangesAsync(ct);
            db.Entry(record).State = EntityState.Detached; // não depender do tempo de vida do contexto
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.ProcessedWebhookMessages.AnyAsync(m => m.MessageId == messageId, ct)) return false;
            throw; // falha real de banco: não processa (falha fechada) e deixa a Evolution reenviar.
        }
    }

    public Task ExpireStaleAsync(DateTime idleCutoff, DateTime lifetimeCutoff, DateTime now, CancellationToken ct) =>
        db.ConversationSessions
            .Where(s => s.IsActive && (s.LastActivityAt < idleCutoff || s.CreatedAt < lifetimeCutoff))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.IsActive, false)
                .SetProperty(x => x.EndedAt, now)
                .SetProperty(x => x.EndReason, "expired"), ct);

    public Task DeleteEndedBeforeAsync(DateTime cutoff, CancellationToken ct) =>
        db.ConversationSessions.Where(s => !s.IsActive && s.EndedAt < cutoff).ExecuteDeleteAsync(ct);

    public Task DeleteProcessedBeforeAsync(DateTime cutoff, CancellationToken ct) =>
        db.ProcessedWebhookMessages.Where(m => m.ProcessedAt < cutoff).ExecuteDeleteAsync(ct);
}

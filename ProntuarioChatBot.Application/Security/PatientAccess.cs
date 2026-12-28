using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Application.Security;

public enum PatientAccessLevel { Read, Write }

/// <summary>
/// Verificação obrigatória ANTES de qualquer consulta/alteração de paciente pelo agente (14.4).
/// Estar autorizado a conversar com o agente não concede acesso a pacientes.
/// </summary>
public interface IPatientAccessGuard
{
    Task<bool> CanAccessAsync(Guid userId, Guid patientId, PatientAccessLevel level, CancellationToken ct);

    /// <summary>
    /// Pacientes que o usuário pode acessar no nível pedido. Ferramentas que listam/buscam (sem um id de
    /// paciente de entrada) DEVEM restringir a consulta a este conjunto.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetAccessiblePatientIdsAsync(Guid userId, PatientAccessLevel level, CancellationToken ct);
}

/// <summary>Negado por padrão: exige usuário ativo com permissão de agente e concessão explícita no paciente.</summary>
public sealed class PatientAccessGuard(IUserRepository users, IPatientAccessRepository access) : IPatientAccessGuard
{
    public async Task<bool> CanAccessAsync(Guid userId, Guid patientId, PatientAccessLevel level, CancellationToken ct)
    {
        if (!await users.IsActiveAgentUserAsync(userId, ct)) return false;
        return await access.HasGrantAsync(userId, patientId, level == PatientAccessLevel.Write, ct);
    }

    public async Task<IReadOnlyList<Guid>> GetAccessiblePatientIdsAsync(
        Guid userId, PatientAccessLevel level, CancellationToken ct)
    {
        if (!await users.IsActiveAgentUserAsync(userId, ct)) return [];
        return await access.GetPatientIdsAsync(userId, level == PatientAccessLevel.Write, ct);
    }
}

/// <summary>
/// Confirmação adicional para operações sensíveis (14.4): o agente pede um código, o usuário o repete
/// na conversa. O código é de uso único, expira e só vale para a mesma sessão e o mesmo usuário.
/// </summary>
public sealed class SensitiveOperationConfirmationService(
    IConfirmationRepository confirmations, IConversationRepository conversations, IChatRepository chats, IUnitOfWork uow,
    IOptions<ConversationSessionOptions> options, TimeProvider time)
{
    public Task<string> RequestAsync(
        Guid sessionId, Guid userId, string operation, string description, CancellationToken ct) =>
        RequestAsync(sessionId, userId, operation, description, "{}", ct);

    public async Task<string> RequestAsync(
        Guid sessionId, Guid userId, string operation, string description, string payload, CancellationToken ct) =>
        (await RequestWithIdAsync(sessionId, userId, operation, description, payload, ct)).Code;

    /// <summary>
    /// Registra a confirmação pendente. <paramref name="sessionId"/> é a sessão de WhatsApp ativa do usuário
    /// ou uma conversa de IA da interface web (também do próprio usuário).
    /// </summary>
    public async Task<(Guid Id, string Code)> RequestWithIdAsync(
        Guid sessionId, Guid userId, string operation, string description, string payload, CancellationToken ct)
    {
        var owned = await conversations.IsOwnedActiveAsync(sessionId, userId, ct) || await chats.IsOwnedAsync(sessionId, userId, ct);
        if (!owned) throw new UnauthorizedAccessException("Sessão inexistente, encerrada ou de outro usuário.");

        var now = time.GetUtcNow().UtcDateTime;

        // Apenas uma confirmação pendente por sessão: a nova invalida as anteriores.
        await confirmations.ConsumeOpenAsync(sessionId, now, ct);

        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        var pending = new PendingConfirmation
        {
            SessionId = sessionId,
            UserId = userId,
            Operation = operation,
            Description = description,
            Payload = payload,
            Code = code,
            CreatedAt = now,
            ExpiresAt = now + TimeSpan.FromMinutes(options.Value.ConfirmationTtlMinutes),
        };
        confirmations.Add(pending);
        await uow.SaveChangesAsync(ct);
        return (pending.Id, code);
    }

    /// <summary>Confirmação pela interface web (botão): vale só para a mesma conversa e o mesmo usuário.</summary>
    public async Task<PendingConfirmation?> TryConfirmByIdAsync(
        Guid sessionId, Guid userId, Guid confirmationId, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var pending = await confirmations.FindUsableByIdAsync(sessionId, userId, confirmationId, now, ct);
        return pending is not null && await confirmations.TryConsumeAsync(pending.Id, now, ct) ? pending : null;
    }

    /// <summary>Recusa a operação pendente (consome sem executar).</summary>
    public Task<bool> CancelAsync(Guid sessionId, Guid userId, Guid confirmationId, CancellationToken ct) =>
        confirmations.CancelAsync(sessionId, userId, confirmationId, time.GetUtcNow().UtcDateTime, ct);

    /// <summary>Consome o código de forma atômica; devolve a operação confirmada ou null.</summary>
    public async Task<PendingConfirmation?> TryConfirmAsync(
        Guid sessionId, Guid userId, string code, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var pending = await confirmations.FindUsableByCodeAsync(sessionId, userId, code, now, ct);
        return pending is not null && await confirmations.TryConsumeAsync(pending.Id, now, ct) ? pending : null;
    }
}

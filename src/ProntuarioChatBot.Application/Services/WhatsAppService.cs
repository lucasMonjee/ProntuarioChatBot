using ProntuarioChatBot.Application.Sessions;

namespace ProntuarioChatBot.Application.Services;

/// <summary>Administração dos números de WhatsApp autorizados (14.2): só quem está aqui e ativo aciona o assistente.</summary>
public sealed class WhatsAppService(
    IAuthorizedPhoneRepository phones, IUserRepository users, ConversationSessionService sessions, IUnitOfWork uow,
    TimeProvider time, IActivityLogger activity)
{
    public Task<PagedResult<PhoneListItem>> SearchAsync(PhoneQuery q, CancellationToken ct = default) => phones.SearchAsync(q, ct);

    public async Task<PhoneInput?> GetInputAsync(Guid id, CancellationToken ct = default)
    {
        var a = await phones.GetAsync(id, ct);
        return a is null ? null : new PhoneInput { PhoneNumber = a.PhoneNumber, UserId = a.UserId, IsActive = a.IsActive };
    }

    /// <summary>Usuários que podem ser vinculados (ativos e com permissão de usar o assistente).</summary>
    public Task<List<(Guid Id, string Name)>> UserOptionsAsync(Guid? includeUserId, CancellationToken ct = default) =>
        users.ListAgentOptionsAsync(includeUserId, ct);

    public async Task<OpResult<AuthorizedPhoneNumber>> SaveAsync(Guid? id, PhoneInput input, Guid actorId, CancellationToken ct = default)
    {
        var result = new OpResult<AuthorizedPhoneNumber>();
        var phone = PhoneNumberNormalizer.Normalize(input.PhoneNumber);
        if (phone is null) result.Add(nameof(PhoneInput.PhoneNumber), "Número inválido. Informe DDD e número (ex.: 11 99999-8888).");
        if (input.UserId is not { } userId) result.Add(nameof(PhoneInput.UserId), "Selecione o usuário responsável.");
        else if (!await users.ExistsAsync(userId, ct)) result.Add(nameof(PhoneInput.UserId), "Usuário não encontrado.");
        if (!result.Succeeded) return result;

        var variants = PhoneNumberNormalizer.LookupVariants(phone!);
        if (await phones.VariantInUseAsync(variants, id, ct))
            return OpResult<AuthorizedPhoneNumber>.Fail("Este número já está cadastrado.", nameof(PhoneInput.PhoneNumber));

        var now = time.GetUtcNow().UtcDateTime;
        AuthorizedPhoneNumber entity;
        var revoke = false;
        if (id is null)
        {
            entity = new AuthorizedPhoneNumber { CreatedAt = now };
            phones.Add(entity);
        }
        else
        {
            var existing = await phones.FindForUpdateAsync(id.Value, ct);
            if (existing is null) return OpResult<AuthorizedPhoneNumber>.Fail("Número não encontrado.");
            entity = existing;
            revoke = entity.ChangeRevokesSession(phone!, input.UserId!.Value, input.IsActive);
        }
        entity.Update(phone!, input.UserId!.Value, input.IsActive, now);
        try { await uow.SaveChangesAsync(ct); }
        catch (DataConflictException) { return OpResult<AuthorizedPhoneNumber>.Fail("Este número já está cadastrado.", nameof(PhoneInput.PhoneNumber)); }

        // Revogação imediata: mudar número/usuário ou desativar encerra a sessão em andamento.
        if (revoke) await sessions.EndActiveSessionsAsync(entity.Id, "reauthorized", ct);
        await activity.LogAsync(actorId, id is null ? "whatsapp-number-added" : "whatsapp-number-updated",
            "AuthorizedPhoneNumber", entity.Id, id is null ? "Autorizou um número de WhatsApp" : "Atualizou um número de WhatsApp", ct);
        return OpResult<AuthorizedPhoneNumber>.Ok(entity);
    }

    public async Task<OpResult> SetActiveAsync(Guid id, bool active, Guid actorId, CancellationToken ct = default)
    {
        var entity = await phones.FindForUpdateAsync(id, ct);
        if (entity is null) return OpResult.Fail("Número não encontrado.");
        entity.SetActive(active, time.GetUtcNow().UtcDateTime);
        await uow.SaveChangesAsync(ct);
        if (!active) await sessions.EndActiveSessionsAsync(id, "deactivated", ct);
        await activity.LogAsync(actorId, active ? "whatsapp-number-activated" : "whatsapp-number-deactivated",
            "AuthorizedPhoneNumber", id, active ? "Ativou um número de WhatsApp" : "Desativou um número de WhatsApp", ct);
        return OpResult.Ok();
    }

    public async Task<OpResult> DeleteAsync(Guid id, Guid actorId, CancellationToken ct = default)
    {
        if (!await phones.DeleteAsync(id, ct)) return OpResult.Fail("Número não encontrado.");
        await activity.LogAsync(actorId, "whatsapp-number-removed", "AuthorizedPhoneNumber", id, "Removeu um número de WhatsApp", ct);
        return OpResult.Ok();
    }
}

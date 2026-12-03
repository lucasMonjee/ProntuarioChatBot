namespace ProntuarioChatBot.Application.Services;

/// <summary>Base de conhecimento: textos de apoio que o assistente de IA pode consultar (protocolos, materiais).</summary>
public sealed class KnowledgeService(IKnowledgeRepository documents, IUnitOfWork uow, TimeProvider time, IActivityLogger activity)
{
    public const int MaxContent = KnowledgeLimits.MaxContent;
    public const int MaxFileBytes = KnowledgeLimits.MaxFileBytes;

    public Task<PagedResult<KnowledgeListItem>> SearchAsync(KnowledgeQuery q, CancellationToken ct = default) =>
        documents.SearchAsync(q, ct);

    public async Task<KnowledgeInput?> GetInputAsync(Guid id, CancellationToken ct = default)
    {
        var d = await documents.GetAsync(id, ct);
        return d is null ? null : new KnowledgeInput { Title = d.Title, Category = d.Category, Content = d.Content, IsActive = d.IsActive };
    }

    public async Task<OpResult<KnowledgeDocument>> SaveAsync(Guid? id, KnowledgeInput input, Guid userId, CancellationToken ct = default)
    {
        var result = new OpResult<KnowledgeDocument>();
        var title = input.Title?.Trim();
        var content = input.Content?.Trim();
        if (string.IsNullOrWhiteSpace(title)) result.Add(nameof(KnowledgeInput.Title), "Informe o título.");
        if (string.IsNullOrWhiteSpace(content)) result.Add(nameof(KnowledgeInput.Content), "Informe o conteúdo (digite ou envie um arquivo de texto).");
        else if (content.Length > MaxContent) result.Add(nameof(KnowledgeInput.Content), "Conteúdo grande demais (máximo de 50.000 caracteres).");
        if (!result.Succeeded) return result;

        var now = time.GetUtcNow().UtcDateTime;
        KnowledgeDocument doc;
        if (id is null)
        {
            doc = new KnowledgeDocument { CreatedByUserId = userId, CreatedAt = now };
            documents.Add(doc);
        }
        else
        {
            var existing = await documents.FindForUpdateAsync(id.Value, ct);
            if (existing is null) return OpResult<KnowledgeDocument>.Fail("Documento não encontrado.");
            doc = existing;
        }
        doc.Update(title!, input.Category, content!, input.IsActive, now);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, id is null ? "knowledge-added" : "knowledge-updated", "KnowledgeDocument", doc.Id,
            id is null ? "Adicionou um documento à base de conhecimento" : "Atualizou um documento da base de conhecimento", ct);
        return OpResult<KnowledgeDocument>.Ok(doc);
    }

    public async Task<OpResult> SetActiveAsync(Guid id, bool active, Guid userId, CancellationToken ct = default)
    {
        var doc = await documents.FindForUpdateAsync(id, ct);
        if (doc is null) return OpResult.Fail("Documento não encontrado.");
        doc.IsActive = active;
        doc.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "knowledge-updated", "KnowledgeDocument", id,
            active ? "Ativou um documento da base de conhecimento" : "Desativou um documento da base de conhecimento", ct);
        return OpResult.Ok();
    }

    public async Task<OpResult> DeleteAsync(Guid id, Guid userId, CancellationToken ct = default)
    {
        if (!await documents.DeleteAsync(id, ct)) return OpResult.Fail("Documento não encontrado.");
        await activity.LogAsync(userId, "knowledge-removed", "KnowledgeDocument", id, "Removeu um documento da base de conhecimento", ct);
        return OpResult.Ok();
    }
}

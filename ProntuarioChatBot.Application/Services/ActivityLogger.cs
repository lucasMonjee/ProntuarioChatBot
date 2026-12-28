namespace ProntuarioChatBot.Application.Services;

public sealed class ActivityLogger(IActivityLogRepository logs, IUnitOfWork uow, TimeProvider time) : IActivityLogger
{
    public async Task LogAsync(Guid? userId, string action, string entityType, Guid? entityId, string description,
        CancellationToken ct = default)
    {
        logs.Add(new ActivityLog
        {
            UserId = userId, Action = action, EntityType = entityType, EntityId = entityId,
            Description = description.Length > 500 ? description[..500] : description,
            CreatedAt = time.GetUtcNow().UtcDateTime,
        });
        await uow.SaveChangesAsync(ct);
    }
}

using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Application.Abstractions;

namespace ProntuarioChatBot.Infrastructure.Persistence;

public sealed class EfUnitOfWork(AppDbContext db) : IUnitOfWork
{
    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        try { return await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) { throw new DataConflictException("Conflito ao gravar (violação de unicidade).", ex); }
    }

    public void DiscardChanges() => db.ChangeTracker.Clear();
}

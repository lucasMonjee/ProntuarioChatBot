using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Infrastructure.Persistence.Repositories;

public sealed class AnamnesisInviteRepository(AppDbContext db) : IAnamnesisInviteRepository
{
    public Task<AnamnesisInvite?> FindByHashAsync(string tokenHash, CancellationToken ct) =>
        db.AnamnesisInvites.FirstOrDefaultAsync(i => i.TokenHash == tokenHash, ct);

    public Task<AnamnesisInvite?> FindAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisInvites.FirstOrDefaultAsync(i => i.Id == id, ct);

    public Task<List<AnamnesisInvite>> FindOpenAsync(Guid patientId, Guid formId, DateTime now, CancellationToken ct) =>
        db.AnamnesisInvites.Where(i => i.PatientId == patientId && i.FormId == formId
            && i.UsedAt == null && i.RevokedAt == null && i.ExpiresAt > now).ToListAsync(ct);

    public async Task<List<InviteListItem>> ListForPatientAsync(Guid patientId, DateTime now, CancellationToken ct)
    {
        var rows = await (from i in db.AnamnesisInvites.AsNoTracking().Where(i => i.PatientId == patientId)
                          join form in db.AnamnesisForms on i.FormId equals form.Id
                          join u in db.Users on i.CreatedByUserId equals u.Id
                          orderby i.CreatedAt descending
                          select new { Invite = i, Form = form.Name, Author = u.Name }).Take(20).ToListAsync(ct);
        return rows.Select(r => new InviteListItem(r.Invite.Id, r.Form, r.Author, r.Invite.CreatedAt, r.Invite.ExpiresAt,
            r.Invite.UsedAt is not null ? InviteState.Used
            : r.Invite.RevokedAt is not null ? InviteState.Revoked
            : r.Invite.IsUsable(now) ? InviteState.Open : InviteState.Expired, r.Invite.FillingId)).ToList();
    }

    public async Task<PatientSubmission?> GetSubmissionAsync(Guid fillingId, CancellationToken ct)
    {
        var invite = await db.AnamnesisInvites.AsNoTracking().FirstOrDefaultAsync(i => i.FillingId == fillingId, ct);
        return invite is { UsedAt: { } at, ConsentVersion: { } version } ? new PatientSubmission(at, version) : null;
    }

    public void Add(AnamnesisInvite invite) => db.AnamnesisInvites.Add(invite);
}

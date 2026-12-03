using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Infrastructure.Persistence.Repositories;

public sealed class PatientRepository(AppDbContext db) : IPatientRepository
{
    public async Task<PagedResult<PatientListItem>> SearchAsync(PatientQuery q, CancellationToken ct)
    {
        var query = db.Patients.AsNoTracking().AsQueryable();
        if (q.Status is { } status) query = query.Where(p => p.Status == status);

        var term = q.Search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            var lowered = term.ToLowerInvariant();
            var digits = CpfValidator.Digits(term);
            query = query.Where(p =>
                p.FullName.ToLower().Contains(lowered) ||
                (p.Email != null && p.Email.ToLower().Contains(lowered)) ||
                (digits.Length >= 3 && ((p.Cpf != null && p.Cpf.Contains(digits)) || (p.Phone != null && p.Phone.Contains(digits)))));
        }

        query = (q.Sort?.ToLowerInvariant(), q.Desc) switch
        {
            ("created", false) => query.OrderBy(p => p.CreatedAt),
            ("created", true) => query.OrderByDescending(p => p.CreatedAt),
            ("status", false) => query.OrderBy(p => p.Status).ThenBy(p => p.FullName),
            ("status", true) => query.OrderByDescending(p => p.Status).ThenBy(p => p.FullName),
            ("phone", false) => query.OrderBy(p => p.Phone),
            ("phone", true) => query.OrderByDescending(p => p.Phone),
            ("email", false) => query.OrderBy(p => p.Email),
            ("email", true) => query.OrderByDescending(p => p.Email),
            ("name", true) => query.OrderByDescending(p => p.FullName),
            _ => query.OrderBy(p => p.FullName),
        };

        return await query
            .Select(p => new PatientListItem(p.Id, p.FullName, p.Cpf, p.Phone, p.Email, p.CreatedAt, p.Status))
            .ToPagedAsync(q, ct);
    }

    public Task<Patient?> GetAsync(Guid id, CancellationToken ct) =>
        db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<Patient?> FindForUpdateAsync(Guid id, CancellationToken ct) =>
        db.Patients.FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => db.Patients.AnyAsync(p => p.Id == id, ct);

    public Task<bool> CpfInUseAsync(string cpf, Guid? exceptId, CancellationToken ct) =>
        db.Patients.AnyAsync(p => p.Cpf == cpf && p.Id != exceptId, ct);

    public async Task<PatientStatus?> GetStatusAsync(Guid id, CancellationToken ct) =>
        await db.Patients.AsNoTracking().Where(p => p.Id == id).Select(p => (PatientStatus?)p.Status).FirstOrDefaultAsync(ct);

    public Task<string?> GetNameAsync(Guid id, CancellationToken ct) =>
        db.Patients.AsNoTracking().Where(p => p.Id == id).Select(p => p.FullName).FirstOrDefaultAsync(ct);

    public void Add(Patient patient) => db.Patients.Add(patient);

    public async Task<List<(Guid Id, string Name)>> ListOptionsAsync(Guid? includeId, CancellationToken ct)
    {
        var rows = await db.Patients.AsNoTracking()
            .Where(p => p.Status == PatientStatus.Active || p.Id == includeId)
            .OrderBy(p => p.FullName).Take(1000).Select(p => new { p.Id, p.FullName }).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.FullName)).ToList();
    }

    public async Task<List<(Guid Id, string Name)>> ListActiveByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var rows = await db.Patients.AsNoTracking().Where(p => ids.Contains(p.Id) && p.Status == PatientStatus.Active)
            .OrderBy(p => p.FullName).Select(p => new { p.Id, p.FullName }).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.FullName)).ToList();
    }

    public Task<List<Patient>> SearchAmongAsync(IReadOnlyCollection<Guid> allowedIds, string? nameTerm, int take, CancellationToken ct)
    {
        var query = db.Patients.AsNoTracking().Where(p => allowedIds.Contains(p.Id));
        if (!string.IsNullOrEmpty(nameTerm))
        {
            var lowered = nameTerm.ToLowerInvariant();
            query = query.Where(p => p.FullName.ToLower().Contains(lowered));
        }
        return query.OrderBy(p => p.FullName).Take(take).ToListAsync(ct);
    }

    public async Task<PatientOverview?> GetOverviewAsync(Guid id, CancellationToken ct)
    {
        var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (patient is null) return null;

        var appointments = db.Appointments.AsNoTracking().Where(a => a.PatientId == id);
        var recent = await appointments.OrderByDescending(a => a.ScheduledAt).Take(5)
            .Select(a => new AppointmentSummary(a.Id, a.ScheduledAt, a.Description, a.Status)).ToListAsync(ct);
        var latest = await (from f in db.AnamnesisFillings.AsNoTracking().Where(f => f.PatientId == id)
                            join form in db.AnamnesisForms on f.FormId equals form.Id
                            orderby f.UpdatedAt descending
                            select new AnamnesisSummary(f.Id, form.Name, f.Status, f.UpdatedAt)).FirstOrDefaultAsync(ct);

        return new PatientOverview(patient, await appointments.CountAsync(ct),
            await db.AnamnesisFillings.CountAsync(f => f.PatientId == id, ct), recent, latest);
    }

    public async Task<PatientTimelineData> GetTimelineDataAsync(Guid patientId, CancellationToken ct)
    {
        var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == patientId, ct);

        var appointments = await (from a in db.Appointments.AsNoTracking().Where(a => a.PatientId == patientId)
                                  join u in db.Users on a.ProfessionalUserId equals u.Id
                                  select new TimelineAppointment(a.Id, a.ScheduledAt, a.Description, a.Evolution, a.Status, u.Name))
            .ToListAsync(ct);

        var fillings = await (from f in db.AnamnesisFillings.AsNoTracking().Where(f => f.PatientId == patientId)
                              join form in db.AnamnesisForms on f.FormId equals form.Id
                              select new TimelineFilling(f.Id, f.CreatedAt, form.Name, f.Status)).ToListAsync(ct);

        var notes = await (from r in db.RecordEntries.AsNoTracking().Where(r => r.PatientId == patientId)
                           join u in db.Users on r.AuthorUserId equals u.Id
                           select new TimelineNote(r.Id, r.CreatedAt, r.Content, u.Name)).ToListAsync(ct);

        return new PatientTimelineData(patient, appointments, fillings, notes);
    }
}

public sealed class PatientAccessRepository(AppDbContext db) : IPatientAccessRepository
{
    public Task<UserPatientAccess?> FindAsync(Guid patientId, Guid userId, CancellationToken ct) =>
        db.UserPatientAccesses.FirstOrDefaultAsync(a => a.PatientId == patientId && a.UserId == userId, ct);

    public Task<List<UserPatientAccess>> ListForPatientAsync(Guid patientId, CancellationToken ct) =>
        db.UserPatientAccesses.AsNoTracking().Where(a => a.PatientId == patientId).ToListAsync(ct);

    public Task<bool> HasGrantAsync(Guid userId, Guid patientId, bool requireWrite, CancellationToken ct)
    {
        var grants = db.UserPatientAccesses.AsNoTracking().Where(a => a.UserId == userId && a.PatientId == patientId);
        return requireWrite ? grants.AnyAsync(a => a.CanWrite, ct) : grants.AnyAsync(a => a.CanRead, ct);
    }

    public async Task<IReadOnlyList<Guid>> GetPatientIdsAsync(Guid userId, bool requireWrite, CancellationToken ct)
    {
        var grants = db.UserPatientAccesses.AsNoTracking().Where(a => a.UserId == userId);
        grants = requireWrite ? grants.Where(a => a.CanWrite) : grants.Where(a => a.CanRead);
        return await grants.Select(a => a.PatientId).ToListAsync(ct);
    }

    public void Add(UserPatientAccess access) => db.UserPatientAccesses.Add(access);
    public void Remove(UserPatientAccess access) => db.UserPatientAccesses.Remove(access);
}

public sealed class RecordEntryRepository(AppDbContext db) : IRecordEntryRepository
{
    public void Add(RecordEntry entry) => db.RecordEntries.Add(entry);

    public Task<List<RecordEntry>> ListForPatientAsync(Guid patientId, int take, CancellationToken ct) =>
        db.RecordEntries.AsNoTracking().Where(e => e.PatientId == patientId)
            .OrderByDescending(e => e.CreatedAt).Take(take).ToListAsync(ct);
}

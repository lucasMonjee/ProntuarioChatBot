using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Infrastructure.Persistence.Repositories;

public sealed class AppointmentRepository(AppDbContext db) : IAppointmentRepository
{
    public async Task<PagedResult<AppointmentListItem>> SearchAsync(AppointmentQuery q, CancellationToken ct)
    {
        var query = from a in db.Appointments.AsNoTracking()
                    join p in db.Patients on a.PatientId equals p.Id
                    join u in db.Users on a.ProfessionalUserId equals u.Id
                    select new { a, PatientName = p.FullName, Professional = u.Name };

        if (q.PatientId is { } pid) query = query.Where(x => x.a.PatientId == pid);
        if (q.Status is { } st) query = query.Where(x => x.a.Status == st);
        if (q.From is { } from) { var f = from.ToDateTime(TimeOnly.MinValue); query = query.Where(x => x.a.ScheduledAt >= f); }
        if (q.To is { } to) { var t = to.AddDays(1).ToDateTime(TimeOnly.MinValue); query = query.Where(x => x.a.ScheduledAt < t); }

        var term = q.Search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(x => x.PatientName.ToLower().Contains(term) || x.a.Description.ToLower().Contains(term));

        // Padrão: do mais recente ao mais antigo (cronológico, 15.6).
        var ordered = (q.Sort?.ToLowerInvariant(), q.Desc) switch
        {
            ("patient", false) => query.OrderBy(x => x.PatientName).ThenByDescending(x => x.a.ScheduledAt),
            ("patient", true) => query.OrderByDescending(x => x.PatientName).ThenByDescending(x => x.a.ScheduledAt),
            ("status", false) => query.OrderBy(x => x.a.Status).ThenByDescending(x => x.a.ScheduledAt),
            ("status", true) => query.OrderByDescending(x => x.a.Status).ThenByDescending(x => x.a.ScheduledAt),
            ("date", false) => query.OrderBy(x => x.a.ScheduledAt),
            _ => query.OrderByDescending(x => x.a.ScheduledAt),
        };

        return await ordered
            .Select(x => new AppointmentListItem(x.a.Id, x.a.PatientId, x.PatientName, x.Professional,
                x.a.ScheduledAt, x.a.Description, x.a.Status))
            .ToPagedAsync(q, ct);
    }

    public async Task<AppointmentDetails?> GetDetailsAsync(Guid id, CancellationToken ct)
    {
        var row = await (from a in db.Appointments.AsNoTracking().Where(a => a.Id == id)
                         join p in db.Patients on a.PatientId equals p.Id
                         join u in db.Users on a.ProfessionalUserId equals u.Id
                         select new { a, Patient = p.FullName, Professional = u.Name }).FirstOrDefaultAsync(ct);
        if (row is null) return null;
        int? number = row.a.Status != AppointmentStatus.Completed ? null
            : await db.Appointments.CountAsync(a => a.PatientId == row.a.PatientId && a.Status == AppointmentStatus.Completed
                && a.ScheduledAt <= row.a.ScheduledAt, ct);
        return new AppointmentDetails(row.a, row.Patient, row.Professional, number);
    }

    public Task<Appointment?> FindForUpdateAsync(Guid id, CancellationToken ct) =>
        db.Appointments.FirstOrDefaultAsync(a => a.Id == id, ct);

    public Task<List<Appointment>> ListForPatientAsync(Guid patientId, int take, CancellationToken ct) =>
        db.Appointments.AsNoTracking().Where(a => a.PatientId == patientId)
            .OrderByDescending(a => a.ScheduledAt).Take(take).ToListAsync(ct);

    public async Task<(int Count, DateTime? Last)> GetSummaryAsync(Guid patientId, CancellationToken ct)
    {
        var appointments = db.Appointments.AsNoTracking().Where(a => a.PatientId == patientId);
        var last = await appointments.OrderByDescending(a => a.ScheduledAt).Select(a => (DateTime?)a.ScheduledAt).FirstOrDefaultAsync(ct);
        return (await appointments.CountAsync(ct), last);
    }

    public void Add(Appointment appointment) => db.Appointments.Add(appointment);
}

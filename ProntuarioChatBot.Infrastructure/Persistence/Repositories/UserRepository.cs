using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Infrastructure.Persistence.Repositories;

public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public async Task<PagedResult<UserListItem>> SearchAsync(UserQuery q, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().AsQueryable();
        if (q.Role is { } role) query = query.Where(u => u.Role == role);
        if (q.Active is { } active) query = query.Where(u => u.IsActive == active);

        var term = q.Search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(u => u.Name.ToLower().Contains(term) ||
                                     (u.Email != null && u.Email.Contains(term)) ||
                                     (u.JobTitle != null && u.JobTitle.ToLower().Contains(term)));

        query = (q.Sort?.ToLowerInvariant(), q.Desc) switch
        {
            ("email", false) => query.OrderBy(u => u.Email),
            ("email", true) => query.OrderByDescending(u => u.Email),
            ("role", false) => query.OrderBy(u => u.Role).ThenBy(u => u.Name),
            ("role", true) => query.OrderByDescending(u => u.Role).ThenBy(u => u.Name),
            ("created", false) => query.OrderBy(u => u.CreatedAt),
            ("created", true) => query.OrderByDescending(u => u.CreatedAt),
            ("status", false) => query.OrderBy(u => u.IsActive).ThenBy(u => u.Name),
            ("status", true) => query.OrderByDescending(u => u.IsActive).ThenBy(u => u.Name),
            ("name", true) => query.OrderByDescending(u => u.Name),
            _ => query.OrderBy(u => u.Name),
        };

        return await query
            .Select(u => new UserListItem(u.Id, u.Name, u.Email, u.Phone, u.Role, u.JobTitle, u.CreatedAt, u.IsActive))
            .ToPagedAsync(q, ct);
    }

    public Task<AppUser?> GetAsync(Guid id, CancellationToken ct) => db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
    public Task<AppUser?> FindForUpdateAsync(Guid id, CancellationToken ct) => db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
    public Task<AppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
    public Task<AppUser?> FindActiveByEmailAsync(string normalizedEmail, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail && u.IsActive, ct);
    public Task<bool> EmailInUseAsync(string email, Guid? exceptId, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Email == email && u.Id != exceptId, ct);
    public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => db.Users.AnyAsync(u => u.Id == id, ct);
    public Task<bool> HasAnotherActiveAdminAsync(Guid exceptId, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Id != exceptId && u.Role == UserRole.Administrator && u.IsActive, ct);
    public Task<bool> IsActiveAgentUserAsync(Guid id, CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.IsActive && u.CanUseAgent, ct);
    public Task<List<AppUser>> ListAllAsync(CancellationToken ct) => db.Users.AsNoTracking().OrderBy(u => u.Name).ToListAsync(ct);
    public Task<List<AppUser>> ListAgentUsersAsync(CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => u.IsActive && u.CanUseAgent).OrderBy(u => u.Name).ToListAsync(ct);

    public async Task<List<(Guid Id, string Name)>> ListAgentOptionsAsync(Guid? includeId, CancellationToken ct)
    {
        var rows = await db.Users.AsNoTracking()
            .Where(u => (u.IsActive && u.CanUseAgent) || u.Id == includeId)
            .OrderBy(u => u.Name).Select(u => new { u.Id, u.Name }).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.Name)).ToList();
    }

    public Task<UserSecuritySnapshot?> GetSecuritySnapshotAsync(Guid id, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => u.Id == id)
            .Select(u => new UserSecuritySnapshot(u.Name, u.Email, u.Role, u.Permissions, u.IsActive, u.SecurityStamp))
            .FirstOrDefaultAsync(ct);

    public void Add(AppUser user) => db.Users.Add(user);
}

public sealed class PasswordResetTokenRepository(AppDbContext db) : IPasswordResetTokenRepository
{
    public Task InvalidateOpenAsync(Guid userId, DateTime now, CancellationToken ct) =>
        db.PasswordResetTokens.Where(t => t.UserId == userId && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);

    public Task<PasswordResetToken?> FindUsableAsync(string tokenHash, DateTime now, CancellationToken ct) =>
        db.PasswordResetTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash && t.UsedAt == null && t.ExpiresAt > now, ct);

    public void Add(PasswordResetToken token) => db.PasswordResetTokens.Add(token);
}

public sealed class AuthorizedPhoneRepository(AppDbContext db) : IAuthorizedPhoneRepository
{
    public async Task<PagedResult<PhoneListItem>> SearchAsync(PhoneQuery q, CancellationToken ct)
    {
        var query = db.AuthorizedPhoneNumbers.AsNoTracking().AsQueryable();
        if (q.Active is { } active) query = query.Where(a => a.IsActive == active);
        var term = q.Search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term))
        {
            var digits = CpfValidator.Digits(term);
            query = query.Where(a => a.User.Name.ToLower().Contains(term) || (digits.Length >= 3 && a.PhoneNumber.Contains(digits)));
        }

        query = (q.Sort?.ToLowerInvariant(), q.Desc) switch
        {
            ("user", false) => query.OrderBy(a => a.User.Name),
            ("user", true) => query.OrderByDescending(a => a.User.Name),
            ("created", false) => query.OrderBy(a => a.CreatedAt),
            ("created", true) => query.OrderByDescending(a => a.CreatedAt),
            ("status", false) => query.OrderBy(a => a.IsActive).ThenBy(a => a.User.Name),
            ("status", true) => query.OrderByDescending(a => a.IsActive).ThenBy(a => a.User.Name),
            ("phone", true) => query.OrderByDescending(a => a.PhoneNumber),
            _ => query.OrderBy(a => a.PhoneNumber),
        };
        return await Project(query).ToPagedAsync(q, ct);
    }

    public Task<List<PhoneListItem>> ListAllAsync(CancellationToken ct) =>
        Project(db.AuthorizedPhoneNumbers.AsNoTracking().OrderBy(a => a.CreatedAt)).ToListAsync(ct);

    public Task<PhoneListItem?> GetListItemAsync(Guid id, CancellationToken ct) =>
        Project(db.AuthorizedPhoneNumbers.AsNoTracking().Where(a => a.Id == id)).FirstOrDefaultAsync(ct);

    public Task<AuthorizedPhoneNumber?> GetAsync(Guid id, CancellationToken ct) =>
        db.AuthorizedPhoneNumbers.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);

    public Task<AuthorizedPhoneNumber?> FindForUpdateAsync(Guid id, CancellationToken ct) =>
        db.AuthorizedPhoneNumbers.FirstOrDefaultAsync(a => a.Id == id, ct);

    public Task<bool> VariantInUseAsync(IReadOnlyCollection<string> variants, Guid? exceptId, CancellationToken ct) =>
        db.AuthorizedPhoneNumbers.AnyAsync(a => a.Id != exceptId && variants.Contains(a.PhoneNumber), ct);

    public Task<GateEntry?> FindForGateAsync(IReadOnlyCollection<string> variants, CancellationToken ct) =>
        db.AuthorizedPhoneNumbers.AsNoTracking()
            .Where(a => variants.Contains(a.PhoneNumber))
            .Select(a => new GateEntry(a.Id, a.UserId, a.IsActive, a.User.IsActive, a.User.CanUseAgent))
            .FirstOrDefaultAsync(ct);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        await db.AuthorizedPhoneNumbers.Where(a => a.Id == id).ExecuteDeleteAsync(ct) > 0;

    public void Add(AuthorizedPhoneNumber phone) => db.AuthorizedPhoneNumbers.Add(phone);

    private static IQueryable<PhoneListItem> Project(IQueryable<AuthorizedPhoneNumber> q) =>
        q.Select(a => new PhoneListItem(a.Id, a.PhoneNumber, a.UserId, a.User.Name, a.IsActive, a.CreatedAt, a.UpdatedAt));
}

public sealed class KnowledgeRepository(AppDbContext db) : IKnowledgeRepository
{
    public async Task<PagedResult<KnowledgeListItem>> SearchAsync(KnowledgeQuery q, CancellationToken ct)
    {
        var query = db.KnowledgeDocuments.AsNoTracking().AsQueryable();
        if (q.Active is { } active) query = query.Where(d => d.IsActive == active);
        var term = q.Search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(d => d.Title.ToLower().Contains(term) || (d.Category != null && d.Category.ToLower().Contains(term)) || d.Content.ToLower().Contains(term));

        query = (q.Sort?.ToLowerInvariant(), q.Desc) switch
        {
            ("category", false) => query.OrderBy(d => d.Category).ThenBy(d => d.Title),
            ("category", true) => query.OrderByDescending(d => d.Category).ThenBy(d => d.Title),
            ("updated", false) => query.OrderBy(d => d.UpdatedAt),
            ("updated", true) => query.OrderByDescending(d => d.UpdatedAt),
            ("status", false) => query.OrderBy(d => d.IsActive).ThenBy(d => d.Title),
            ("status", true) => query.OrderByDescending(d => d.IsActive).ThenBy(d => d.Title),
            ("title", true) => query.OrderByDescending(d => d.Title),
            _ => query.OrderBy(d => d.Title),
        };
        return await query.Select(d => new KnowledgeListItem(d.Id, d.Title, d.Category, d.Content.Length, d.IsActive, d.UpdatedAt)).ToPagedAsync(q, ct);
    }

    public Task<KnowledgeDocument?> GetAsync(Guid id, CancellationToken ct) =>
        db.KnowledgeDocuments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<KnowledgeDocument?> FindForUpdateAsync(Guid id, CancellationToken ct) =>
        db.KnowledgeDocuments.FirstOrDefaultAsync(d => d.Id == id, ct);

    public Task<List<KnowledgeDocument>> ListActiveAsync(CancellationToken ct) =>
        db.KnowledgeDocuments.AsNoTracking().Where(d => d.IsActive).ToListAsync(ct);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        await db.KnowledgeDocuments.Where(d => d.Id == id).ExecuteDeleteAsync(ct) > 0;

    public void Add(KnowledgeDocument document) => db.KnowledgeDocuments.Add(document);
}

public sealed class ActivityLogRepository(AppDbContext db) : IActivityLogRepository
{
    public void Add(ActivityLog log) => db.ActivityLogs.Add(log);
}

public sealed class DashboardRepository(AppDbContext db) : IDashboardRepository
{
    public async Task<SystemCounts> GetSystemCountsAsync(CancellationToken ct) =>
        new(await db.Users.CountAsync(ct),
            await db.AuthorizedPhoneNumbers.CountAsync(a => a.IsActive, ct),
            await db.KnowledgeDocuments.CountAsync(d => d.IsActive, ct),
            await db.AnamnesisForms.CountAsync(f => f.IsActive, ct));

    public async Task<DashboardData> GetAsync(DateTime now, DateTime since, DateTime monthStartLocal, CancellationToken ct)
    {
        var totalPatients = await db.Patients.CountAsync(ct);
        var newPatients = await db.Patients.CountAsync(p => p.CreatedAt >= since, ct);
        var totalAppointments = await db.Appointments.CountAsync(a => a.Status != AppointmentStatus.Cancelled, ct);
        var monthAppointments = await db.Appointments.CountAsync(a => a.ScheduledAt >= monthStartLocal && a.Status != AppointmentStatus.Cancelled, ct);
        var pending = await db.AnamnesisFillings.CountAsync(f => f.Status != FillingStatus.Completed, ct);
        var completed = await db.AnamnesisFillings.CountAsync(f => f.Status == FillingStatus.Completed, ct);

        var appointments = await (from a in db.Appointments.AsNoTracking()
                                  join p in db.Patients on a.PatientId equals p.Id
                                  join u in db.Users on a.ProfessionalUserId equals u.Id
                                  orderby a.ScheduledAt descending
                                  select new RecentAppointmentItem(a.Id, p.Id, p.FullName, u.Name, a.ScheduledAt, a.Status, a.Description))
            .Take(6).ToListAsync(ct);

        var activities = await (from l in db.ActivityLogs.AsNoTracking()
                                join u in db.Users on l.UserId equals u.Id into users
                                from u in users.DefaultIfEmpty()
                                orderby l.CreatedAt descending
                                select new RecentActivityItem(u == null ? "Sistema" : u.Name, l.Action, l.Description, l.CreatedAt))
            .Take(8).ToListAsync(ct);

        return new DashboardData(totalPatients, newPatients, totalAppointments, monthAppointments, pending, completed,
            appointments, activities);
    }
}

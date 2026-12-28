using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Infrastructure.Persistence.Repositories;

public sealed class AnamnesisRepository(AppDbContext db) : IAnamnesisRepository
{
    // ---- Formulários ----
    public async Task<IReadOnlyList<FormListItem>> ListFormSummariesAsync(CancellationToken ct)
    {
        var forms = await db.AnamnesisForms.AsNoTracking().OrderByDescending(f => f.IsActive).ThenBy(f => f.Name)
            .Select(f => new
            {
                f.Id, f.Name, f.Description, f.IsActive, f.UpdatedAt,
                Categories = f.Categories.Count,
                Questions = f.Categories.SelectMany(c => c.Questions).Count(q => q.IsActive),
            }).ToListAsync(ct);
        var fillings = await db.AnamnesisFillings.AsNoTracking().GroupBy(f => f.FormId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return forms.Select(f => new FormListItem(f.Id, f.Name, f.Description, f.IsActive, f.Categories, f.Questions,
            fillings.GetValueOrDefault(f.Id), f.UpdatedAt)).ToList();
    }

    public Task<List<AnamnesisForm>> ListActiveFormsAsync(CancellationToken ct) =>
        db.AnamnesisForms.AsNoTracking().Where(f => f.IsActive).OrderBy(f => f.Name).ToListAsync(ct);

    public async Task<AnamnesisForm?> GetFormTreeAsync(Guid id, bool onlyActiveQuestions, CancellationToken ct)
    {
        var form = await db.AnamnesisForms.AsNoTracking().AsSplitQuery()
            .Include(f => f.Categories).ThenInclude(c => c.Questions)
            .FirstOrDefaultAsync(f => f.Id == id, ct);
        if (form is null) return null;
        form.Categories = form.Categories.OrderBy(c => c.Order).ToList();
        foreach (var c in form.Categories)
            c.Questions = c.Questions.Where(q => !onlyActiveQuestions || q.IsActive).OrderBy(q => q.Order).ToList();
        return form;
    }

    public Task<AnamnesisForm?> GetFormAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisForms.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);

    public Task<AnamnesisForm?> FindFormAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisForms.FirstOrDefaultAsync(f => f.Id == id, ct);

    public Task<bool> FormExistsAsync(Guid id, CancellationToken ct) => db.AnamnesisForms.AnyAsync(f => f.Id == id, ct);

    public Task<bool> FormNameInUseAsync(string name, Guid? exceptId, CancellationToken ct) =>
        db.AnamnesisForms.AnyAsync(f => f.Name == name && f.Id != exceptId, ct);

    public Task<bool> AnyFormAsync(CancellationToken ct) => db.AnamnesisForms.AnyAsync(ct);

    public void AddForm(AnamnesisForm form) => db.AnamnesisForms.Add(form);

    public void RemoveForm(AnamnesisForm form) => db.AnamnesisForms.Remove(form);

    public async Task<bool> FormInUseAsync(Guid formId, CancellationToken ct) =>
        await db.AnamnesisFillings.AnyAsync(f => f.FormId == formId, ct)
        || await db.AnamnesisInvites.AnyAsync(i => i.FormId == formId, ct);

    // ---- Categorias ----
    public async Task<int> NextCategoryOrderAsync(Guid formId, CancellationToken ct) =>
        (await db.AnamnesisCategories.Where(c => c.FormId == formId).MaxAsync(c => (int?)c.Order, ct) ?? 0) + 1;

    public Task<AnamnesisCategory?> GetCategoryAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<AnamnesisCategory?> FindCategoryAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisCategories.FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<AnamnesisCategory?> FindCategoryWithQuestionsAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisCategories.Include(c => c.Questions).FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<List<AnamnesisCategory>> ListCategoriesOrderedAsync(Guid formId, CancellationToken ct) =>
        db.AnamnesisCategories.Where(c => c.FormId == formId).OrderBy(c => c.Order).ThenBy(c => c.Name).ToListAsync(ct);

    public Task<List<AnamnesisCategory>> ListCategoriesWithQuestionsAsync(Guid formId, CancellationToken ct) =>
        db.AnamnesisCategories.AsNoTracking().AsSplitQuery().Include(c => c.Questions)
            .Where(c => c.FormId == formId).OrderBy(c => c.Order).ToListAsync(ct);

    public Task<Guid?> GetCategoryFormIdAsync(Guid categoryId, CancellationToken ct) =>
        db.AnamnesisCategories.Where(c => c.Id == categoryId).Select(c => (Guid?)c.FormId).FirstOrDefaultAsync(ct);

    public void AddCategory(AnamnesisCategory category) => db.AnamnesisCategories.Add(category);
    public void RemoveCategory(AnamnesisCategory category) => db.AnamnesisCategories.Remove(category);

    // ---- Perguntas ----
    public async Task<int> NextQuestionOrderAsync(Guid categoryId, CancellationToken ct) =>
        (await db.AnamnesisQuestions.Where(x => x.CategoryId == categoryId).MaxAsync(x => (int?)x.Order, ct) ?? 0) + 1;

    public Task<AnamnesisQuestion?> GetQuestionAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisQuestions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<AnamnesisQuestion?> FindQuestionAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisQuestions.FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<List<AnamnesisQuestion>> ListQuestionsOrderedAsync(Guid categoryId, CancellationToken ct) =>
        db.AnamnesisQuestions.Where(x => x.CategoryId == categoryId).OrderBy(x => x.Order).ToListAsync(ct);

    public Task<List<AnamnesisQuestion>> ListActiveQuestionsOfFormAsync(Guid formId, CancellationToken ct) =>
        db.AnamnesisQuestions.AsNoTracking()
            .Where(q => q.IsActive && db.AnamnesisCategories.Any(c => c.Id == q.CategoryId && c.FormId == formId))
            .ToListAsync(ct);

    public Task<bool> AnyAnswerForQuestionsAsync(IReadOnlyCollection<Guid> questionIds, CancellationToken ct) =>
        db.AnamnesisAnswers.AnyAsync(a => questionIds.Contains(a.QuestionId), ct);

    public void AddQuestion(AnamnesisQuestion question) => db.AnamnesisQuestions.Add(question);
    public void RemoveQuestion(AnamnesisQuestion question) => db.AnamnesisQuestions.Remove(question);

    // ---- Preenchimentos ----
    public async Task<PagedResult<FillingListItem>> SearchFillingsAsync(FillingQuery q, CancellationToken ct)
    {
        var query = from f in db.AnamnesisFillings.AsNoTracking()
                    join p in db.Patients on f.PatientId equals p.Id
                    join form in db.AnamnesisForms on f.FormId equals form.Id
                    join u in db.Users on f.AuthorUserId equals u.Id
                    select new { f, Patient = p.FullName, Form = form.Name, Author = u.Name };
        if (q.PatientId is { } pid) query = query.Where(x => x.f.PatientId == pid);
        if (q.FormId is { } fid) query = query.Where(x => x.f.FormId == fid);
        if (q.Status is { } st) query = query.Where(x => x.f.Status == st);
        var term = q.Search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term)) query = query.Where(x => x.Patient.ToLower().Contains(term) || x.Form.ToLower().Contains(term));

        var ordered = (q.Sort?.ToLowerInvariant(), q.Desc) switch
        {
            ("patient", false) => query.OrderBy(x => x.Patient),
            ("patient", true) => query.OrderByDescending(x => x.Patient),
            ("status", false) => query.OrderBy(x => x.f.Status).ThenByDescending(x => x.f.UpdatedAt),
            ("status", true) => query.OrderByDescending(x => x.f.Status).ThenByDescending(x => x.f.UpdatedAt),
            ("date", false) => query.OrderBy(x => x.f.UpdatedAt),
            _ => query.OrderByDescending(x => x.f.UpdatedAt),
        };
        return await ordered.Select(x => new FillingListItem(x.f.Id, x.f.PatientId, x.Patient, x.f.FormId, x.Form, x.f.Status,
            x.Author, x.f.UpdatedAt, db.AnamnesisAnswers.Count(a => a.FillingId == x.f.Id && a.Value != ""))).ToPagedAsync(q, ct);
    }

    public async Task<FillingHeader?> GetFillingHeaderAsync(Guid id, CancellationToken ct)
    {
        var row = await (from f in db.AnamnesisFillings.AsNoTracking().Where(f => f.Id == id)
                         join p in db.Patients on f.PatientId equals p.Id
                         join form in db.AnamnesisForms on f.FormId equals form.Id
                         join u in db.Users on f.AuthorUserId equals u.Id
                         select new { f, Patient = p.FullName, Form = form.Name, Author = u.Name }).FirstOrDefaultAsync(ct);
        return row is null ? null : new FillingHeader(row.f, row.Patient, row.Form, row.Author);
    }

    public Task<Dictionary<Guid, string>> GetAnswersAsync(Guid fillingId, CancellationToken ct) =>
        db.AnamnesisAnswers.AsNoTracking().Where(a => a.FillingId == fillingId).ToDictionaryAsync(a => a.QuestionId, a => a.Value, ct);

    public Task<AnamnesisFilling?> FindFillingWithAnswersAsync(Guid id, CancellationToken ct) =>
        db.AnamnesisFillings.Include(f => f.Answers).FirstOrDefaultAsync(f => f.Id == id, ct);

    public Task<AnamnesisFilling?> FindOpenFillingWithAnswersAsync(Guid patientId, Guid formId, CancellationToken ct) =>
        db.AnamnesisFillings.Include(f => f.Answers)
            .Where(f => f.PatientId == patientId && f.FormId == formId && f.Status != FillingStatus.Completed)
            .OrderByDescending(f => f.UpdatedAt).FirstOrDefaultAsync(ct);

    public Task<AnamnesisFilling?> GetLatestFillingWithAnswersAsync(Guid patientId, CancellationToken ct) =>
        db.AnamnesisFillings.AsNoTracking().Include(f => f.Answers)
            .Where(f => f.PatientId == patientId).OrderByDescending(f => f.UpdatedAt).FirstOrDefaultAsync(ct);

    public Task<FillingStatus?> GetLatestFillingStatusAsync(Guid patientId, CancellationToken ct) =>
        db.AnamnesisFillings.AsNoTracking().Where(f => f.PatientId == patientId)
            .OrderByDescending(f => f.UpdatedAt).Select(f => (FillingStatus?)f.Status).FirstOrDefaultAsync(ct);

    public void AddFilling(AnamnesisFilling filling) => db.AnamnesisFillings.Add(filling);
    public void AddAnswer(AnamnesisAnswer answer) => db.AnamnesisAnswers.Add(answer);
}

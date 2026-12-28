using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;

namespace ProntuarioChatBot.Api.Rest;

public sealed record PatientApiDto(
    Guid Id, string FullName, string? Cpf, DateOnly? BirthDate, string? Phone, string? Email, PatientStatus Status,
    DateTime CreatedAt, DateTime UpdatedAt)
{
    public static PatientApiDto From(Patient p) =>
        new(p.Id, p.FullName, p.Cpf, p.BirthDate, p.Phone, p.Email, p.Status, p.CreatedAt, p.UpdatedAt);
}

public sealed record AppointmentApiDto(
    Guid Id, Guid PatientId, string PatientName, Guid ProfessionalUserId, string ProfessionalName, DateTime ScheduledAt,
    AppointmentStatus Status, string Description, string? ProfessionalNotes, string? Evolution, DateTime CreatedAt, DateTime UpdatedAt,
    string? Therapy, int? DiscomfortBefore, int? DiscomfortAfter, string? Complaints, string? Technique, int? SessionNumber);

public sealed record StatusRequest(PatientStatus Status);
public sealed record AppointmentStatusRequest(AppointmentStatus Status);

[Route("api/v1/dashboard")]
[RequirePermission(Permission.ViewPatients)]
public sealed class DashboardApiController(DashboardService dashboard) : ApiBase
{
    [HttpGet]
    public async Task<DashboardData> Get(CancellationToken ct) => await dashboard.GetAsync(ct);
}

[Route("api/v1/patients")]
[RequirePermission(Permission.ViewPatients)]
public sealed class PatientsApiController(PatientService patients) : ApiBase
{
    [HttpGet]
    public async Task<PagedResult<PatientListItem>> List([FromQuery] PatientQuery query, CancellationToken ct) =>
        await patients.SearchAsync(query, ct);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await patients.GetAsync(id, ct) is { } p ? Ok(PatientApiDto.From(p)) : NotFound();

    [HttpGet("{id:guid}/history")]
    public async Task<IActionResult> History(Guid id, CancellationToken ct) =>
        await patients.GetAsync(id, ct) is null ? NotFound() : Ok(await patients.HistoryAsync(id, ct));

    [HttpPost, RequirePermission(Permission.EditPatients)]
    public async Task<IActionResult> Create(PatientInput input, CancellationToken ct)
    {
        var result = await patients.CreateAsync(input, User.GetUserId(), ct);
        return result.Succeeded
            ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, PatientApiDto.From(result.Value))
            : Problem(result);
    }

    [HttpPut("{id:guid}"), RequirePermission(Permission.EditPatients)]
    public async Task<IActionResult> Update(Guid id, PatientInput input, CancellationToken ct)
    {
        var result = await patients.UpdateAsync(id, input, User.GetUserId(), ct);
        return result.Succeeded ? Ok(PatientApiDto.From(result.Value!)) : Problem(result);
    }

    [HttpPost("{id:guid}/status"), RequirePermission(Permission.EditPatients)]
    public async Task<IActionResult> SetStatus(Guid id, StatusRequest request, CancellationToken ct)
    {
        var result = await patients.SetStatusAsync(id, request.Status, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }
}

[Route("api/v1/appointments")]
[RequirePermission(Permission.ManageAppointments)]
public sealed class AppointmentsApiController(AppointmentService appointments) : ApiBase
{
    [HttpGet]
    public async Task<PagedResult<AppointmentListItem>> List([FromQuery] AppointmentQuery query, CancellationToken ct) =>
        await appointments.SearchAsync(query, ct);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var d = await appointments.GetAsync(id, ct);
        return d is null ? NotFound() : Ok(Map(d));
    }

    [HttpPost]
    public async Task<IActionResult> Create(AppointmentInput input, CancellationToken ct)
    {
        var result = await appointments.CreateAsync(input, User.GetUserId(), ct);
        if (!result.Succeeded) return Problem(result);
        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, Map((await appointments.GetAsync(result.Value.Id, ct))!));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, AppointmentInput input, CancellationToken ct)
    {
        var result = await appointments.UpdateAsync(id, input, User.GetUserId(), ct);
        return result.Succeeded ? Ok(Map((await appointments.GetAsync(id, ct))!)) : Problem(result);
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, AppointmentStatusRequest request, CancellationToken ct)
    {
        var result = await appointments.SetStatusAsync(id, request.Status, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }

    private static AppointmentApiDto Map(AppointmentDetails d) =>
        new(d.Appointment.Id, d.Appointment.PatientId, d.PatientName, d.Appointment.ProfessionalUserId, d.ProfessionalName,
            d.Appointment.ScheduledAt, d.Appointment.Status, d.Appointment.Description, d.Appointment.ProfessionalNotes,
            d.Appointment.Evolution, d.Appointment.CreatedAt, d.Appointment.UpdatedAt,
            d.Appointment.Therapy, d.Appointment.DiscomfortBefore, d.Appointment.DiscomfortAfter, d.Appointment.Complaints,
            d.Appointment.Technique, d.SessionNumber);
}

public sealed record AnswersRequest(Dictionary<Guid, List<string>>? Answers, bool Complete);
public sealed record StartFillingRequest(Guid PatientId, Guid FormId);

[Route("api/v1/anamnesis")]
[RequirePermission(Permission.ViewAnamnesis)]
public sealed class AnamnesisApiController(AnamnesisService anamnesis) : ApiBase
{
    [HttpGet("forms")]
    public async Task<IActionResult> Forms(CancellationToken ct) => Ok(await anamnesis.ListFormsAsync(ct));

    [HttpGet("forms/{id:guid}")]
    public async Task<IActionResult> Form(Guid id, CancellationToken ct)
    {
        var form = await anamnesis.GetFormAsync(id, ct: ct);
        return form is null ? NotFound() : Ok(new
        {
            form.Id, form.Name, form.Description, form.IsActive,
            categories = form.Categories.Select(c => new
            {
                c.Id, c.Name, c.Description, c.Order,
                questions = c.Questions.Select(q => new { q.Id, q.Text, q.HelpText, type = q.Type, options = AnamnesisRules.SplitOptions(q.Options), q.IsRequired, q.IsActive, q.Order }),
            }),
        });
    }

    [HttpPost("forms"), RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> CreateForm(FormInput input, CancellationToken ct)
    {
        var result = await anamnesis.SaveFormAsync(null, input, User.GetUserId(), ct);
        return result.Succeeded ? CreatedAtAction(nameof(Form), new { id = result.Value!.Id }, new { result.Value.Id }) : Problem(result);
    }

    [HttpPut("forms/{id:guid}"), RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> UpdateForm(Guid id, FormInput input, CancellationToken ct)
    {
        var result = await anamnesis.SaveFormAsync(id, input, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }

    [HttpPost("forms/{formId:guid}/categories"), RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> AddCategory(Guid formId, CategoryInput input, CancellationToken ct)
    {
        var result = await anamnesis.SaveCategoryAsync(formId, null, input, User.GetUserId(), ct);
        return result.Succeeded ? Ok(new { result.Value!.Id }) : Problem(result);
    }

    [HttpPost("categories/{categoryId:guid}/questions"), RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> AddQuestion(Guid categoryId, QuestionInput input, CancellationToken ct)
    {
        var result = await anamnesis.SaveQuestionAsync(categoryId, null, input, User.GetUserId(), ct);
        return result.Succeeded ? Ok(new { result.Value!.Id }) : Problem(result);
    }

    [HttpPut("questions/{id:guid}"), RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> UpdateQuestion(Guid id, QuestionInput input, CancellationToken ct)
    {
        var found = await anamnesis.GetQuestionAsync(id, ct);
        if (found is null) return NotFound();
        var result = await anamnesis.SaveQuestionAsync(found.Value.Category.Id, id, input, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }

    [HttpGet("fillings")]
    public async Task<PagedResult<FillingListItem>> Fillings([FromQuery] FillingQuery query, CancellationToken ct) =>
        await anamnesis.SearchFillingsAsync(query, ct);

    [HttpGet("fillings/{id:guid}")]
    public async Task<IActionResult> Filling(Guid id, CancellationToken ct)
    {
        var view = await anamnesis.GetFillingAsync(id, forEditing: false, ct);
        return view is null ? NotFound() : Ok(new
        {
            view.Filling.Id, view.Filling.PatientId, view.PatientName, view.Filling.FormId, view.FormName, view.AuthorName,
            status = view.Filling.Status, view.Filling.CreatedAt, view.Filling.UpdatedAt, view.Filling.CompletedAt,
            categories = view.Categories.Select(c => new
            {
                c.Category.Id, c.Category.Name,
                questions = c.Questions.Select(q => new { q.Question.Id, q.Question.Text, type = q.Question.Type, q.Question.IsRequired, values = q.Values }),
            }),
        });
    }

    [HttpPost("fillings"), RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> Start(StartFillingRequest request, CancellationToken ct)
    {
        var result = await anamnesis.StartAsync(request.PatientId, request.FormId, User.GetUserId(), ct);
        return result.Succeeded ? CreatedAtAction(nameof(Filling), new { id = result.Value!.Id }, new { result.Value.Id }) : Problem(result);
    }

    [HttpPut("fillings/{id:guid}/answers"), RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> SaveAnswers(Guid id, AnswersRequest request, CancellationToken ct)
    {
        var result = await anamnesis.SaveAnswersAsync(id, request.Answers ?? [], request.Complete, User.GetUserId(), ct);
        return result.Succeeded ? NoContent() : Problem(result);
    }
}

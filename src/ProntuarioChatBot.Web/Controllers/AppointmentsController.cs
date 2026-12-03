using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Web.ViewModels;

namespace ProntuarioChatBot.Web.Controllers;

[RequirePermission(Permission.ManageAppointments)]
public sealed class AppointmentsController(AppointmentService appointments, PatientService patients) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] AppointmentQuery query, CancellationToken ct)
    {
        var patient = query.PatientId is { } pid ? await patients.GetAsync(pid, ct) : null;
        return View(new AppointmentListViewModel(query, await appointments.SearchAsync(query, ct), patient?.FullName));
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var details = await appointments.GetAsync(id, ct);
        return details is null ? NotFound() : View(details);
    }

    [HttpGet]
    public async Task<IActionResult> Create(Guid? patientId, CancellationToken ct)
    {
        var input = new AppointmentInput
        {
            PatientId = patientId,
            ScheduledAt = AppTime.ToLocal(DateTime.UtcNow).AddSeconds(-AppTime.ToLocal(DateTime.UtcNow).Second),
            Status = AppointmentStatus.Completed,
        };
        return View("Form", new AppointmentFormViewModel(input, null, await appointments.PatientOptionsAsync(patientId, ct)));
    }

    [HttpPost]
    public async Task<IActionResult> Create(AppointmentInput input, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await appointments.CreateAsync(input, User.GetUserId(), ct);
            if (result.Succeeded)
            {
                TempData["Success"] = "Atendimento registrado.";
                return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
            }
            ModelState.AddErrors(result, "input");
        }
        return View("Form", new AppointmentFormViewModel(input, null, await appointments.PatientOptionsAsync(input.PatientId, ct)));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var details = await appointments.GetAsync(id, ct);
        if (details is null) return NotFound();
        return View("Form", new AppointmentFormViewModel(AppointmentInput.From(details.Appointment), id,
            await appointments.PatientOptionsAsync(details.Appointment.PatientId, ct)));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, AppointmentInput input, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await appointments.UpdateAsync(id, input, User.GetUserId(), ct);
            if (result.Succeeded)
            {
                TempData["Success"] = "Atendimento atualizado.";
                return RedirectToAction(nameof(Details), new { id });
            }
            if (result.FirstError == "Atendimento não encontrado.") return NotFound();
            ModelState.AddErrors(result, "input");
        }
        return View("Form", new AppointmentFormViewModel(input, id, await appointments.PatientOptionsAsync(input.PatientId, ct)));
    }

    [HttpPost]
    public async Task<IActionResult> SetStatus(Guid id, AppointmentStatus status, CancellationToken ct)
    {
        var result = await appointments.SetStatusAsync(id, status, User.GetUserId(), ct);
        if (!result.Succeeded) return NotFound();
        TempData["Success"] = "Situação do atendimento atualizada.";
        return RedirectToAction(nameof(Details), new { id });
    }
}

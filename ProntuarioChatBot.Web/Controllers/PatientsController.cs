using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Web.ViewModels;

namespace ProntuarioChatBot.Web.Controllers;

[RequirePermission(Permission.ViewPatients)]
public sealed class PatientsController(PatientService patients) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] PatientQuery query, CancellationToken ct) =>
        View(new PatientListViewModel(query, await patients.SearchAsync(query, ct)));

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var o = await patients.GetOverviewAsync(id, ct);
        if (o is null) return NotFound();
        return View(new PatientDetailsViewModel(o.Patient, o.AppointmentCount, o.AnamnesisCount, o.RecentAppointments, o.LatestAnamnesis));
    }

    [HttpGet]
    public async Task<IActionResult> History(Guid id, CancellationToken ct)
    {
        var patient = await patients.GetAsync(id, ct);
        if (patient is null) return NotFound();
        return View(new PatientHistoryViewModel(patient, await patients.HistoryAsync(id, ct)));
    }

    [HttpGet, RequirePermission(Permission.EditPatients)]
    public IActionResult Create() => View("Form", new PatientInput());

    [HttpPost, RequirePermission(Permission.EditPatients)]
    public async Task<IActionResult> Create(PatientInput input, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View("Form", input);
        var result = await patients.CreateAsync(input, User.GetUserId(), ct);
        if (!result.Succeeded)
        {
            ModelState.AddErrors(result);
            return View("Form", input);
        }
        TempData["Success"] = "Paciente cadastrado com sucesso.";
        return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
    }

    [HttpGet, RequirePermission(Permission.EditPatients)]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var patient = await patients.GetAsync(id, ct);
        if (patient is null) return NotFound();
        ViewData["PatientId"] = id;
        return View("Form", PatientInput.From(patient));
    }

    [HttpPost, RequirePermission(Permission.EditPatients)]
    public async Task<IActionResult> Edit(Guid id, PatientInput input, CancellationToken ct)
    {
        ViewData["PatientId"] = id;
        if (!ModelState.IsValid) return View("Form", input);
        var result = await patients.UpdateAsync(id, input, User.GetUserId(), ct);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey("") && result.FirstError == "Paciente não encontrado.") return NotFound();
            ModelState.AddErrors(result);
            return View("Form", input);
        }
        TempData["Success"] = "Cadastro atualizado.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, RequirePermission(Permission.EditPatients)]
    public async Task<IActionResult> SetStatus(Guid id, PatientStatus status, CancellationToken ct)
    {
        var result = await patients.SetStatusAsync(id, status, User.GetUserId(), ct);
        if (!result.Succeeded) return NotFound();
        TempData["Success"] = status == PatientStatus.Active ? "Paciente reativado." : "Paciente inativado.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // ---- Acesso do agente de IA ao paciente (14.4): somente administradores ----
    [HttpGet, RequirePermission(Permission.ManageUsers)]
    public async Task<IActionResult> Access(Guid id, CancellationToken ct)
    {
        var patient = await patients.GetAsync(id, ct);
        if (patient is null) return NotFound();
        return View(new PatientAccessViewModel(patient, await patients.GetAgentAccessAsync(id, ct)));
    }

    [HttpPost, RequirePermission(Permission.ManageUsers)]
    public async Task<IActionResult> Access(Guid id, Guid userId, bool canRead, bool canWrite, CancellationToken ct)
    {
        var result = await patients.SetAgentAccessAsync(id, userId, canRead, canWrite, User.GetUserId(), ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? "Acesso do agente atualizado." : result.FirstError;
        return RedirectToAction(nameof(Access), new { id });
    }
}

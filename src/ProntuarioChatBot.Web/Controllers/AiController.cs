using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;

namespace ProntuarioChatBot.Web.Controllers;

public sealed record SendMessageRequest(string? Text);
public sealed record DecideRequest(Guid ConfirmationId, bool Approve);

/// <summary>Interface do assistente de IA (15.7). O acesso a pacientes segue as concessões do assistente (14.4).</summary>
[RequirePermission(Permission.UseAI)]
public sealed class AiController(AiChatService chats) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(Guid? patientId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        ViewData["Patients"] = await chats.AccessiblePatientsAsync(userId, ct);
        ViewData["PatientId"] = patientId;
        return View(await chats.ListAsync(userId, null, null, 30, ct));
    }

    [HttpPost]
    public async Task<IActionResult> New(Guid? patientId, CancellationToken ct)
    {
        var result = await chats.CreateAsync(User.GetUserId(), patientId, ChatKind.Chat, ct);
        if (!result.Succeeded) { TempData["Error"] = result.FirstError; return RedirectToAction(nameof(Index)); }
        return RedirectToAction(nameof(Chat), new { id = result.Value!.Id });
    }

    [HttpPost]
    public async Task<IActionResult> StartAnalysis(Guid? patientId, CancellationToken ct)
    {
        if (patientId is null) { TempData["Error"] = "Selecione um paciente para iniciar a análise."; return RedirectToAction(nameof(Index)); }
        var result = await chats.StartAnalysisAsync(User.GetUserId(), patientId.Value, ct);
        if (!result.Succeeded) { TempData["Error"] = result.FirstError; return RedirectToAction(nameof(Index)); }
        return RedirectToAction(nameof(Chat), new { id = result.Value!.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Chat(Guid id, CancellationToken ct)
    {
        var view = await chats.GetAsync(id, User.GetUserId(), ct);
        return view is null ? NotFound() : View(view);
    }

    [HttpPost]
    public async Task<IActionResult> Send(Guid id, [FromBody] SendMessageRequest request, CancellationToken ct) =>
        ToJson(await chats.SendAsync(id, User.GetUserId(), request.Text, ct));

    [HttpPost]
    public async Task<IActionResult> Decide(Guid id, [FromBody] DecideRequest request, CancellationToken ct) =>
        ToJson(await chats.DecideAsync(id, User.GetUserId(), request.ConfirmationId, request.Approve, ct));

    [HttpPost]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await chats.DeleteAsync(id, User.GetUserId(), ct);
        if (!result.Succeeded) return NotFound();
        TempData["Success"] = "Conversa excluída.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> AddObservation(Guid id, Guid patientId, string? text, CancellationToken ct)
    {
        var result = await chats.AddObservationAsync(User.GetUserId(), patientId, text, ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? "Observação registrada no prontuário." : result.FirstError;
        return RedirectToAction(nameof(Chat), new { id });
    }

    private IActionResult ToJson(SendResult r) =>
        r.Ok ? Json(new { messages = r.Messages }) : BadRequest(new { error = r.Error });
}

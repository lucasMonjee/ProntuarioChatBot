using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;

namespace ProntuarioChatBot.Web.Controllers;

/// <summary>Números de WhatsApp autorizados a acionar o assistente. Restrito a administradores.</summary>
[RequirePermission(Permission.ManageWhatsApp)]
public sealed class WhatsAppController(WhatsAppService whatsapp) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] PhoneQuery query, CancellationToken ct) =>
        View((query, await whatsapp.SearchAsync(query, ct)));

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => await FormAsync(null, new PhoneInput(), ct);

    [HttpPost]
    public async Task<IActionResult> Create(PhoneInput input, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await whatsapp.SaveAsync(null, input, User.GetUserId(), ct);
            if (result.Succeeded) { TempData["Success"] = "Número autorizado."; return RedirectToAction(nameof(Index)); }
            ModelState.AddErrors(result);
        }
        return await FormAsync(null, input, ct);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var input = await whatsapp.GetInputAsync(id, ct);
        return input is null ? NotFound() : await FormAsync(id, input, ct);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, PhoneInput input, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await whatsapp.SaveAsync(id, input, User.GetUserId(), ct);
            if (result.Succeeded) { TempData["Success"] = "Número atualizado."; return RedirectToAction(nameof(Index)); }
            if (result.FirstError == "Número não encontrado.") return NotFound();
            ModelState.AddErrors(result);
        }
        return await FormAsync(id, input, ct);
    }

    [HttpPost]
    public async Task<IActionResult> SetActive(Guid id, bool active, CancellationToken ct)
    {
        var result = await whatsapp.SetActiveAsync(id, active, User.GetUserId(), ct);
        if (!result.Succeeded) return NotFound();
        TempData["Success"] = active ? "Número ativado." : "Número desativado: a conversa em andamento foi encerrada.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await whatsapp.DeleteAsync(id, User.GetUserId(), ct);
        if (!result.Succeeded) return NotFound();
        TempData["Success"] = "Número removido.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> FormAsync(Guid? id, PhoneInput input, CancellationToken ct)
    {
        ViewData["PhoneId"] = id;
        ViewData["Users"] = await whatsapp.UserOptionsAsync(input.UserId, ct);
        return View("Form", input);
    }
}

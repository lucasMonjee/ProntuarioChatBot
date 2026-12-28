using System.Text;
using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;

namespace ProntuarioChatBot.Web.Controllers;

[RequirePermission(Permission.ManageKnowledgeBase)]
public sealed class KnowledgeController(KnowledgeService knowledge) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] KnowledgeQuery query, CancellationToken ct) =>
        View((query, await knowledge.SearchAsync(query, ct)));

    [HttpGet]
    public IActionResult Create() => Form(null, new KnowledgeInput());

    [HttpPost]
    public async Task<IActionResult> Create(KnowledgeInput input, IFormFile? file, CancellationToken ct)
    {
        if (!await ApplyFileAsync(input, file, ct)) return Form(null, input);
        if (ModelState.IsValid)
        {
            var result = await knowledge.SaveAsync(null, input, User.GetUserId(), ct);
            if (result.Succeeded) { TempData["Success"] = "Documento adicionado à base de conhecimento."; return RedirectToAction(nameof(Index)); }
            ModelState.AddErrors(result);
        }
        return Form(null, input);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var input = await knowledge.GetInputAsync(id, ct);
        return input is null ? NotFound() : Form(id, input);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, KnowledgeInput input, IFormFile? file, CancellationToken ct)
    {
        if (!await ApplyFileAsync(input, file, ct)) return Form(id, input);
        if (ModelState.IsValid)
        {
            var result = await knowledge.SaveAsync(id, input, User.GetUserId(), ct);
            if (result.Succeeded) { TempData["Success"] = "Documento atualizado."; return RedirectToAction(nameof(Index)); }
            if (result.FirstError == "Documento não encontrado.") return NotFound();
            ModelState.AddErrors(result);
        }
        return Form(id, input);
    }

    [HttpPost]
    public async Task<IActionResult> SetActive(Guid id, bool active, CancellationToken ct)
    {
        var result = await knowledge.SetActiveAsync(id, active, User.GetUserId(), ct);
        if (!result.Succeeded) return NotFound();
        TempData["Success"] = active ? "Documento ativado." : "Documento desativado.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await knowledge.DeleteAsync(id, User.GetUserId(), ct);
        if (!result.Succeeded) return NotFound();
        TempData["Success"] = "Documento removido.";
        return RedirectToAction(nameof(Index));
    }

    private IActionResult Form(Guid? id, KnowledgeInput input)
    {
        ViewData["DocId"] = id;
        return View("Form", input);
    }

    /// <summary>Se um arquivo .txt/.md foi enviado, o texto dele passa a ser o conteúdo.</summary>
    private async Task<bool> ApplyFileAsync(KnowledgeInput input, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return true;
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".txt" or ".md"))
        {
            ModelState.AddModelError("", "Envie um arquivo de texto (.txt ou .md) ou digite o conteúdo.");
            return false;
        }
        if (file.Length > KnowledgeService.MaxFileBytes)
        {
            ModelState.AddModelError("", "O arquivo é grande demais (máximo de 1 MB).");
            return false;
        }
        using var reader = new StreamReader(file.OpenReadStream(), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        input.Content = await reader.ReadToEndAsync(ct);
        if (string.IsNullOrWhiteSpace(input.Title)) input.Title = Path.GetFileNameWithoutExtension(file.FileName);
        ModelState.Remove(nameof(KnowledgeInput.Content));
        ModelState.Remove(nameof(KnowledgeInput.Title));
        return true;
    }
}

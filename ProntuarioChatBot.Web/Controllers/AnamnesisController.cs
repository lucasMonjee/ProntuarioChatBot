using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Web.ViewModels;

namespace ProntuarioChatBot.Web.Controllers;

/// <summary>Anamneses: preenchimentos por paciente (ViewAnamnesis/EditAnamnesis) e configuração dos formulários (ConfigureForms).</summary>
[RequirePermission(Permission.ViewAnamnesis)]
public sealed class AnamnesisController(AnamnesisService anamnesis, AnamnesisInviteService invites, PatientService patients, AppointmentService lookup) : Controller
{
    // ======================= Preenchimentos =======================
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] FillingQuery query, CancellationToken ct)
    {
        var patient = query.PatientId is { } pid ? await patients.GetAsync(pid, ct) : null;
        return View(new FillingListViewModel(query, await anamnesis.SearchFillingsAsync(query, ct),
            await anamnesis.ListFormsAsync(ct), patient?.FullName));
    }

    [HttpGet]
    public async Task<IActionResult> Filling(Guid id, CancellationToken ct)
    {
        var view = await anamnesis.GetFillingAsync(id, forEditing: false, ct);
        return view is null ? NotFound() : View(view);
    }

    [HttpGet, RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> Start(Guid? patientId, CancellationToken ct) =>
        View(await StartModelAsync(patientId, null, ct));

    [HttpPost, RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> Start(Guid? patientId, Guid? formId, CancellationToken ct)
    {
        if (patientId is null || formId is null)
        {
            ModelState.AddModelError("", "Selecione o paciente e o formulário.");
            return View(await StartModelAsync(patientId, formId, ct));
        }
        var result = await anamnesis.StartAsync(patientId.Value, formId.Value, User.GetUserId(), ct);
        if (!result.Succeeded)
        {
            ModelState.AddErrors(result);
            return View(await StartModelAsync(patientId, formId, ct));
        }
        return RedirectToAction(nameof(Fill), new { id = result.Value!.Id });
    }

    [HttpGet, RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> Fill(Guid id, CancellationToken ct)
    {
        var view = await anamnesis.GetFillingAsync(id, forEditing: true, ct);
        return view is null ? NotFound() : View(view);
    }

    [HttpPost, RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> Fill(Guid id, string? intent, CancellationToken ct)
    {
        var submitted = AnamnesisFormData.Read(Request.Form);

        var complete = intent == "complete";
        var result = await anamnesis.SaveAnswersAsync(id, submitted, complete, User.GetUserId(), ct);
        if (result.Succeeded)
        {
            TempData["Success"] = complete ? "Anamnese concluída." : "Rascunho salvo.";
            return complete ? RedirectToAction(nameof(Filling), new { id }) : RedirectToAction(nameof(Fill), new { id });
        }
        if (result.FirstError == "Anamnese não encontrada.") return NotFound();

        ModelState.AddErrors(result);
        var view = await anamnesis.GetFillingAsync(id, forEditing: true, ct);
        if (view is null) return NotFound();
        // Mantém o que a pessoa digitou ao reexibir o formulário com os erros.
        return View(view with { Categories = AnamnesisFormData.Overlay(view.Categories, submitted) });
    }

    // ======================= Link para o paciente responder =======================
    private const string InviteLinkKey = "InviteLink";

    [HttpGet, RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> Invite(Guid? patientId, CancellationToken ct) =>
        View(await InviteModelAsync(patientId, null, ct));

    [HttpPost, RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> Invite(Guid? patientId, Guid? formId, CancellationToken ct)
    {
        if (patientId is null || formId is null)
        {
            ModelState.AddModelError("", "Selecione o paciente e o formulário.");
            return View(await InviteModelAsync(patientId, formId, ct));
        }
        var result = await invites.CreateAsync(patientId.Value, formId.Value, User.GetUserId(), ct);
        if (!result.Succeeded)
        {
            ModelState.AddErrors(result);
            return View(await InviteModelAsync(patientId, formId, ct));
        }
        // O banco só guarda o hash: o link aparece uma única vez (TempData é um cookie cifrado).
        TempData[InviteLinkKey] = Url.RouteUrl(PatientFormController.RouteName, new { token = result.Value }, Request.Scheme);
        return RedirectToAction(nameof(Invite), new { patientId });
    }

    [HttpPost, RequirePermission(Permission.EditAnamnesis)]
    public async Task<IActionResult> InviteCancel(Guid id, Guid patientId, CancellationToken ct)
    {
        var result = await invites.RevokeAsync(id, User.GetUserId(), ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? "Link cancelado." : result.FirstError;
        return RedirectToAction(nameof(Invite), new { patientId });
    }

    // ======================= Formulários (configuração) =======================
    [HttpGet, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> Forms(CancellationToken ct) => View(await anamnesis.ListFormsAsync(ct));

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> CreateStandard(CancellationToken ct)
    {
        var result = await anamnesis.CreateStandardAsync(User.GetUserId(), ct);
        if (!result.Succeeded) { TempData["Error"] = result.FirstError; return RedirectToAction(nameof(Forms)); }
        TempData["Success"] = "Ficha adicionada. Se quiser, ajuste as categorias e perguntas.";
        return RedirectToAction(nameof(Design), new { id = result.Value!.Id });
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> FormDelete(Guid id, CancellationToken ct)
    {
        var result = await anamnesis.DeleteFormAsync(id, User.GetUserId(), ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? "Ficha excluída." : result.FirstError;
        return RedirectToAction(nameof(Forms));
    }

    [HttpGet, RequirePermission(Permission.ConfigureForms)]
    public IActionResult FormCreate() => View("FormEdit", new FormInput());

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> FormCreate(FormInput input, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View("FormEdit", input);
        var result = await anamnesis.SaveFormAsync(null, input, User.GetUserId(), ct);
        if (!result.Succeeded) { ModelState.AddErrors(result); return View("FormEdit", input); }
        TempData["Success"] = "Formulário criado. Agora adicione categorias e perguntas.";
        return RedirectToAction(nameof(Design), new { id = result.Value!.Id });
    }

    [HttpGet, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> FormEdit(Guid id, CancellationToken ct)
    {
        var form = await anamnesis.GetFormAsync(id, ct: ct);
        if (form is null) return NotFound();
        ViewData["FormId"] = id;
        return View("FormEdit", FormInput.From(form));
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> FormEdit(Guid id, FormInput input, CancellationToken ct)
    {
        ViewData["FormId"] = id;
        if (!ModelState.IsValid) return View("FormEdit", input);
        var result = await anamnesis.SaveFormAsync(id, input, User.GetUserId(), ct);
        if (!result.Succeeded)
        {
            if (result.FirstError == "Formulário não encontrado.") return NotFound();
            ModelState.AddErrors(result);
            return View("FormEdit", input);
        }
        TempData["Success"] = "Formulário atualizado.";
        return RedirectToAction(nameof(Design), new { id });
    }

    [HttpGet, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> Design(Guid id, CancellationToken ct)
    {
        var form = await anamnesis.GetFormAsync(id, ct: ct);
        return form is null ? NotFound() : View(form);
    }

    // ---- Categorias ----
    [HttpGet, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> CategoryCreate(Guid formId, CancellationToken ct)
    {
        var form = await anamnesis.GetFormAsync(formId, ct: ct);
        return form is null ? NotFound() : View("CategoryForm", new CategoryFormViewModel(formId, form.Name, null, new CategoryInput()));
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> CategoryCreate(Guid formId, CategoryInput input, CancellationToken ct) =>
        await SaveCategory(formId, null, input, ct);

    [HttpGet, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> CategoryEdit(Guid id, CancellationToken ct)
    {
        var cat = await anamnesis.GetCategoryAsync(id, ct);
        if (cat is null) return NotFound();
        var form = await anamnesis.GetFormAsync(cat.FormId, ct: ct);
        return View("CategoryForm", new CategoryFormViewModel(cat.FormId, form!.Name, id, CategoryInput.From(cat)));
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> CategoryEdit(Guid id, CategoryInput input, CancellationToken ct)
    {
        var cat = await anamnesis.GetCategoryAsync(id, ct);
        return cat is null ? NotFound() : await SaveCategory(cat.FormId, id, input, ct);
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> CategoryDelete(Guid id, CancellationToken ct)
    {
        var cat = await anamnesis.GetCategoryAsync(id, ct);
        if (cat is null) return NotFound();
        var result = await anamnesis.DeleteCategoryAsync(id, User.GetUserId(), ct);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? "Categoria excluída." : result.FirstError;
        return RedirectToAction(nameof(Design), new { id = cat.FormId });
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> CategoryMove(Guid id, int direction, CancellationToken ct)
    {
        var formId = await anamnesis.MoveCategoryAsync(id, direction, ct);
        return formId is null ? NotFound() : RedirectToAction(nameof(Design), new { id = formId });
    }

    // ---- Perguntas ----
    [HttpGet, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> QuestionCreate(Guid categoryId, CancellationToken ct)
    {
        var cat = await anamnesis.GetCategoryAsync(categoryId, ct);
        if (cat is null) return NotFound();
        var form = await anamnesis.GetFormAsync(cat.FormId, ct: ct);
        return View("QuestionForm", new QuestionFormViewModel(cat.FormId, form!.Name, categoryId, cat.Name, null, new QuestionInput()));
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> QuestionCreate(Guid categoryId, QuestionInput input, CancellationToken ct) =>
        await SaveQuestion(categoryId, null, input, ct);

    [HttpGet, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> QuestionEdit(Guid id, CancellationToken ct)
    {
        var found = await anamnesis.GetQuestionAsync(id, ct);
        if (found is null) return NotFound();
        var (cat, q) = found.Value;
        var form = await anamnesis.GetFormAsync(cat.FormId, ct: ct);
        return View("QuestionForm", new QuestionFormViewModel(cat.FormId, form!.Name, cat.Id, cat.Name, id, QuestionInput.From(q)));
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> QuestionEdit(Guid id, QuestionInput input, CancellationToken ct)
    {
        var found = await anamnesis.GetQuestionAsync(id, ct);
        return found is null ? NotFound() : await SaveQuestion(found.Value.Category.Id, id, input, ct);
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> QuestionDelete(Guid id, CancellationToken ct)
    {
        var (result, formId, deactivated) = await anamnesis.DeleteQuestionAsync(id, User.GetUserId(), ct);
        if (!result.Succeeded) return NotFound();
        TempData["Success"] = deactivated
            ? "A pergunta já tem respostas e foi desativada (o histórico dos pacientes foi preservado)."
            : "Pergunta excluída.";
        return RedirectToAction(nameof(Design), new { id = formId });
    }

    [HttpPost, RequirePermission(Permission.ConfigureForms)]
    public async Task<IActionResult> QuestionMove(Guid id, int direction, CancellationToken ct)
    {
        var formId = await anamnesis.MoveQuestionAsync(id, direction, ct);
        return formId is null ? NotFound() : RedirectToAction(nameof(Design), new { id = formId });
    }

    // ======================= helpers =======================
    private async Task<IActionResult> SaveCategory(Guid formId, Guid? categoryId, CategoryInput input, CancellationToken ct)
    {
        var form = await anamnesis.GetFormAsync(formId, ct: ct);
        if (form is null) return NotFound();
        if (ModelState.IsValid)
        {
            var result = await anamnesis.SaveCategoryAsync(formId, categoryId, input, User.GetUserId(), ct);
            if (result.Succeeded)
            {
                TempData["Success"] = "Categoria salva.";
                return RedirectToAction(nameof(Design), new { id = formId });
            }
            ModelState.AddErrors(result);
        }
        return View("CategoryForm", new CategoryFormViewModel(formId, form.Name, categoryId, input));
    }

    private async Task<IActionResult> SaveQuestion(Guid categoryId, Guid? questionId, QuestionInput input, CancellationToken ct)
    {
        var cat = await anamnesis.GetCategoryAsync(categoryId, ct);
        if (cat is null) return NotFound();
        var form = await anamnesis.GetFormAsync(cat.FormId, ct: ct);
        if (ModelState.IsValid)
        {
            var result = await anamnesis.SaveQuestionAsync(categoryId, questionId, input, User.GetUserId(), ct);
            if (result.Succeeded)
            {
                TempData["Success"] = "Pergunta salva.";
                return RedirectToAction(nameof(Design), new { id = cat.FormId });
            }
            ModelState.AddErrors(result);
        }
        return View("QuestionForm", new QuestionFormViewModel(cat.FormId, form!.Name, categoryId, cat.Name, questionId, input));
    }

    private async Task<InviteAnamnesisViewModel> InviteModelAsync(Guid? patientId, Guid? formId, CancellationToken ct) =>
        new(patientId, formId, await lookup.PatientOptionsAsync(patientId, ct), await anamnesis.ActiveFormsAsync(ct),
            patientId is { } pid ? await invites.ListAsync(pid, ct) : [], TempData[InviteLinkKey] as string);

    private async Task<StartAnamnesisViewModel> StartModelAsync(Guid? patientId, Guid? formId, CancellationToken ct) =>
        new(patientId, formId, await lookup.PatientOptionsAsync(patientId, ct), await anamnesis.ActiveFormsAsync(ct));
}

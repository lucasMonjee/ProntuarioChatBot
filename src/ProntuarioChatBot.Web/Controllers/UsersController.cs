using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Web.ViewModels;

namespace ProntuarioChatBot.Web.Controllers;

/// <summary>Gestão de usuários internos: restrita a quem tem permissão administrativa (ManageUsers).</summary>
[RequirePermission(Permission.ManageUsers)]
public sealed class UsersController(UserService users) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] UserQuery query, CancellationToken ct) =>
        View(new UserListViewModel(query, await users.SearchAsync(query, ct)));

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var user = await users.GetAsync(id, ct);
        if (user is null) return NotFound();
        var perms = Enum.GetValues<Permission>()
            .Where(p => p != Permission.None && RolePermissions.Effective(user.Role, user.Permissions).HasFlag(p)).ToList();
        return View(new UserDetailsViewModel(user, perms, user.Id == User.GetUserId()));
    }

    [HttpGet]
    public IActionResult Create() => View("Form", new UserInput { PermissionNames = DefaultNames(UserRole.Professional) });

    [HttpPost]
    public async Task<IActionResult> Create(UserInput input, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View("Form", input);
        var result = await users.CreateAsync(input, User.GetUserId(), ct);
        if (!result.Succeeded)
        {
            ModelState.AddErrors(result);
            return View("Form", input);
        }
        TempData["Success"] = "Usuário cadastrado com sucesso.";
        return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var user = await users.GetAsync(id, ct);
        if (user is null) return NotFound();
        ViewData["UserId"] = id;
        return View("Form", UserInput.From(user));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, UserInput input, CancellationToken ct)
    {
        ViewData["UserId"] = id;
        if (!ModelState.IsValid) return View("Form", input);
        var result = await users.UpdateAsync(id, input, User.GetUserId(), ct);
        if (!result.Succeeded)
        {
            if (result.FirstError == "Usuário não encontrado.") return NotFound();
            ModelState.AddErrors(result);
            return View("Form", input);
        }
        TempData["Success"] = "Usuário atualizado.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> SetActive(Guid id, bool active, CancellationToken ct)
    {
        var result = await users.SetActiveAsync(id, active, User.GetUserId(), ct);
        if (result.Succeeded) TempData["Success"] = active ? "Usuário ativado." : "Usuário desativado.";
        else TempData["Error"] = result.FirstError;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> SendResetLink(Guid id, CancellationToken ct)
    {
        var result = await users.SendResetLinkAsync(id,
            token => Url.Action("ResetPassword", "Account", new { token }, Request.Scheme)!, User.GetUserId(), ct);
        if (result.Succeeded) TempData["Success"] = "Se o e-mail estiver configurado no servidor, o link de redefinição foi enviado.";
        else TempData["Error"] = result.FirstError;
        return RedirectToAction(nameof(Details), new { id });
    }

    private static List<string> DefaultNames(UserRole role) =>
        Enum.GetValues<Permission>().Where(p => p != Permission.None && RolePermissions.DefaultsFor(role).HasFlag(p))
            .Select(p => p.ToString()).ToList();
}

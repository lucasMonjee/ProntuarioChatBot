using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Web.ViewModels;

namespace ProntuarioChatBot.Web.Controllers;

[AllowAnonymous]
public sealed class AccountController(AuthService auth, ILogger<AccountController> log) : Controller
{
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(model);

        var result = await auth.LoginAsync(model.Email, model.Password, ct);
        switch (result.Status)
        {
            case LoginStatus.Success:
                var u = result.User!;
                await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                    AppClaims.Create(u.Id, u.Name, u.Email, u.Role, u.Permissions, u.SecurityStamp),
                    new AuthenticationProperties { IsPersistent = false });
                return !string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl)
                    ? LocalRedirect(model.ReturnUrl)
                    : RedirectToAction("Index", "Home");
            case LoginStatus.LockedOut:
                ModelState.AddModelError("", "Muitas tentativas incorretas. Aguarde alguns minutos e tente novamente.");
                break;
            case LoginStatus.Inactive:
                ModelState.AddModelError("", "Sua conta está desativada. Procure o administrador.");
                break;
            default:
                ModelState.AddModelError("", "E-mail ou senha inválidos.");
                break;
        }
        model.Password = null;
        return View(model);
    }

    [HttpPost] // a classe é [AllowAnonymous]: sair sem sessão é inofensivo
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Info"] = "Você saiu do sistema.";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

    [HttpPost]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(model);

        try
        {
            await auth.RequestPasswordResetAsync(model.Email,
                token => Url.Action(nameof(ResetPassword), "Account", new { token }, Request.Scheme)!, ct);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Falha ao solicitar redefinição de senha.");
        }
        // Mesma resposta exista ou não a conta (não permite descobrir quem tem cadastro).
        model.Sent = true;
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> ResetPassword(string? token, CancellationToken ct)
    {
        if (!await auth.IsResetTokenValidAsync(token, ct)) return View("ResetInvalid");
        return View(new ResetPasswordViewModel { Token = token });
    }

    [HttpPost]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(model);

        var result = await auth.ResetPasswordAsync(model.Token, model.Password, ct);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors.Values.SelectMany(v => v)) ModelState.AddModelError("", error);
            return View(model);
        }
        TempData["Success"] = "Senha redefinida com sucesso. Entre com a nova senha.";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult AccessDenied() { Response.StatusCode = StatusCodes.Status403Forbidden; return View(); }

    [HttpGet]
    public async Task<IActionResult> SessionExpired(string? returnUrl = null)
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        ViewData["ReturnUrl"] = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        return View();
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Security;

namespace ProntuarioChatBot.Infrastructure.Security;

/// <summary>
/// A cada requisição relê o usuário no banco: desativação, troca de senha/perfil e mudança de permissões
/// valem imediatamente (sem esperar o cookie expirar).
/// </summary>
public sealed class AppCookieEvents(IUserRepository users) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var id = principal?.GetUserId() ?? Guid.Empty;
        var stamp = principal?.FindFirstValue(AppPrincipalExtensions.StampClaim);

        var user = id == Guid.Empty ? null : await users.GetSecuritySnapshotAsync(id, context.HttpContext.RequestAborted);

        if (user is null || !user.IsActive || user.SecurityStamp != stamp)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.ReplacePrincipal(AppClaims.Create(id, user.Name, user.Email, user.Role, user.Permissions, user.SecurityStamp));
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (IsApiRequest(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        // Cookie presente mas inválido/expirado => tela de "sessão expirada"; sem cookie => login.
        var hadCookie = context.Request.Cookies.ContainsKey(context.Options.Cookie.Name!);
        var returnUrl = Uri.EscapeDataString(context.Request.Path + context.Request.QueryString);
        context.Response.Redirect(hadCookie
            ? $"/Account/SessionExpired?returnUrl={returnUrl}"
            : $"{context.Options.LoginPath}?returnUrl={returnUrl}");
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (IsApiRequest(context.Request))
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        else
            context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    }

    private static bool IsApiRequest(HttpRequest request) =>
        request.Path.StartsWithSegments("/api") ||
        request.Headers.XRequestedWith == "XMLHttpRequest" ||
        request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
}

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Api.Rest;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Application.Services;

namespace ProntuarioChatBot.Api.Auth;

public sealed record LoginRequest(string? Email, string? Password);

/// <summary>Login por cookie para clientes da API (mesma sessão, bloqueio por tentativas e revalidação das telas).</summary>
[Route("api/v1/auth")]
public sealed class AuthApiController(AuthService auth) : ApiBase
{
    [HttpPost("login"), AllowAnonymous, IgnoreAntiforgeryToken]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var result = await auth.LoginAsync(request.Email, request.Password, ct);
        switch (result.Status)
        {
            case LoginStatus.Success:
                var u = result.User!;
                await HttpContext.SignInAsync(AppClaims.Scheme,
                    AppClaims.Create(u.Id, u.Name, u.Email, u.Role, u.Permissions, u.SecurityStamp));
                return Ok(new { u.Id, u.Name, u.Email, role = u.Role });
            case LoginStatus.LockedOut:
                return StatusCode(StatusCodes.Status429TooManyRequests, new { error = "Muitas tentativas. Tente novamente em alguns minutos." });
            default: // credenciais inválidas e conta inativa respondem igual: não revela se o e-mail existe
                return Unauthorized(new { error = "E-mail ou senha incorretos." });
        }
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(AppClaims.Scheme);
        return NoContent();
    }

    [HttpGet("me")]
    public IActionResult Me() => Ok(new
    {
        id = User.GetUserId(), name = User.DisplayName(), administrator = User.IsAdministrator(),
        permissions = User.Claims.Where(c => c.Type == AppPrincipalExtensions.PermissionClaim).Select(c => c.Value).Order(),
    });
}

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Common;

namespace ProntuarioChatBot.Api.Rest;

/// <summary>
/// API REST autenticada (cookie de sessão + permissões), em /api/v1. Operações de escrita exigem o cabeçalho
/// <c>RequestVerificationToken</c> (obtido em GET /api/v1/csrf), igual às telas. Nunca devolve hashes nem segredos.
/// </summary>
[ApiController]
public abstract class ApiBase : ControllerBase
{
    /// <summary>Converte um resultado de negócio em 404 (não encontrado) ou 400 com erros por campo.</summary>
    protected IActionResult Problem(OpResult result)
    {
        if (result.FirstError?.Contains("não encontrad", StringComparison.OrdinalIgnoreCase) == true)
            return NotFound(new { error = result.FirstError });

        var errors = result.Errors.ToDictionary(
            e => string.IsNullOrEmpty(e.Key) ? "_" : char.ToLowerInvariant(e.Key[0]) + e.Key[1..],
            e => e.Value.ToArray());
        return ValidationProblem(new ValidationProblemDetails(errors));
    }
}

[Route("api/v1/csrf")]
public sealed class CsrfApiController(IAntiforgery antiforgery) : ApiBase
{
    /// <summary>Token para as chamadas de escrita desta API (enviar no cabeçalho indicado).</summary>
    [HttpGet]
    public IActionResult Get()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { headerName = tokens.HeaderName, token = tokens.RequestToken });
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Web.ViewModels;

namespace ProntuarioChatBot.Web.Controllers;

/// <summary>
/// Ficha pública (<c>/f/{token}</c>): o paciente responde sem login. A autorização é o token do link, que não vem de
/// cookie; por isso não há o que um ataque CSRF aproveitar, e a página funciona sem gravar cookies no celular.
/// </summary>
[AllowAnonymous, IgnoreAntiforgeryToken, EnableRateLimiting(RateLimitPolicy)]
[Route("f/{token}")]
public sealed class PatientFormController(AnamnesisInviteService invites) : Controller
{
    public const string RouteName = "PatientForm";
    public const string RateLimitPolicy = "patient-form";

    [HttpGet("", Name = RouteName)]
    public async Task<IActionResult> Index(string token, CancellationToken ct)
    {
        var form = await invites.OpenAsync(token, ct);
        return form is null ? InvalidLink() : View(new PatientFormViewModel(form, false));
    }

    [HttpPost(""), RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> Index(string token, bool consent, CancellationToken ct)
    {
        var submitted = AnamnesisFormData.Read(Request.Form);
        var result = await invites.SubmitAsync(token, submitted, consent, ct);
        if (result.Status == SubmitStatus.Accepted) return View("Done");

        var form = result.Status == SubmitStatus.InvalidAnswers ? await invites.OpenAsync(token, ct) : null;
        if (form is null) return InvalidLink();
        ModelState.AddErrors(result.Errors);
        return View(new PatientFormViewModel(form with { Categories = AnamnesisFormData.Overlay(form.Categories, submitted) }, consent));
    }

    /// <summary>Mesma resposta para link inexistente, usado, cancelado ou vencido.</summary>
    private ViewResult InvalidLink()
    {
        Response.StatusCode = StatusCodes.Status404NotFound;
        return View("Invalid");
    }
}

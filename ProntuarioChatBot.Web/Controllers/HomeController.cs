using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Web.ViewModels;

namespace ProntuarioChatBot.Web.Controllers;

public sealed class HomeController(DashboardService dashboard, UserService users) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        ViewData["AutoTour"] = (await users.GetAsync(User.GetUserId(), ct))?.TourSeenAt is null;
        return View(new DashboardViewModel
        {
            Data = await dashboard.GetAsync(ct),
            ShowPatients = User.HasPermission(Permission.ViewPatients),
            ShowAppointments = User.HasPermission(Permission.ManageAppointments),
            ShowAnamnesis = User.HasPermission(Permission.ViewAnamnesis),
        });
    }

    /// <summary>O tour já foi visto (ou pulado): não abre mais sozinho para este usuário.</summary>
    [HttpPost]
    public async Task<IActionResult> TourSeen(CancellationToken ct)
    {
        await users.MarkTourSeenAsync(User.GetUserId(), ct);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpGet, HttpPost]
    public IActionResult Error() => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });

    [AllowAnonymous]
    [HttpGet, HttpPost]
    public new IActionResult StatusCode(int code)
    {
        Response.StatusCode = code;
        var model = code switch
        {
            404 => new ErrorViewModel { Title = "Página não encontrada", Message = "O endereço acessado não existe ou foi movido." },
            403 => new ErrorViewModel { Title = "Acesso negado", Message = "Você não tem permissão para acessar este recurso." },
            429 => new ErrorViewModel { Title = "Muitas tentativas", Message = "Aguarde um minuto e tente de novo." },
            _ => new ErrorViewModel { Title = "Algo deu errado", Message = "Não foi possível concluir a operação." },
        };
        model.RequestId = HttpContext.TraceIdentifier;
        return View("Error", model);
    }
}

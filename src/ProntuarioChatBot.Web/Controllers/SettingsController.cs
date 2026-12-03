using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Application.Agent;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Configuration;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Web.ViewModels;

namespace ProntuarioChatBot.Web.Controllers;

/// <summary>Configurações da plataforma (15.9). Segredos nunca são exibidos: campo em branco = manter o atual.</summary>
[RequirePermission(Permission.ManageSettings)]
public sealed class SettingsController(
    ISettingsAdmin admin, IRuntimeSettings runtime, IOllamaClient ollama, DashboardService dashboard,
    IActivityLogger activity, IConfiguration config, ILogger<SettingsController> log) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var ollamaCfg = await runtime.GetOllamaAsync(ct);
        var (evo, evoSecrets) = await admin.LoadMaskedAsync<EvolutionOptions>("Evolution", ct);
        var (smtp, smtpSecrets) = await admin.LoadMaskedAsync<SmtpOptions>("Smtp", ct);
        var counts = await dashboard.GetSystemCountsAsync(ct);
        var vm = new SettingsIndexViewModel
        {
            Ollama = ollamaCfg,
            Evolution = evo,
            EvolutionKeySet = evoSecrets.Contains(nameof(EvolutionOptions.ApiKey)),
            Smtp = smtp,
            SmtpPasswordSet = smtpSecrets.Contains(nameof(SmtpOptions.Password)),
            Professional = await runtime.GetProfessionalAsync(ct),
            Platform = await runtime.GetPlatformAsync(ct),
            WebhookSecretSet = !string.IsNullOrWhiteSpace(config["Webhook:Secret"]),
            WebhookUrl = $"{Request.Scheme}://{Request.Host}/webhooks/evolution",
            Users = counts.Users,
            ActivePhones = counts.ActivePhones,
            KnowledgeDocuments = counts.KnowledgeDocuments,
            Forms = counts.Forms,
        };
        return View(vm);
    }

    // ---- Profissional ----
    [HttpGet]
    public async Task<IActionResult> Professional(CancellationToken ct) => View(await runtime.GetProfessionalAsync(ct));

    [HttpPost]
    public async Task<IActionResult> Professional(ProfessionalInfo input, CancellationToken ct) =>
        await SaveAsync("Professional", input, SettingsValidation.Professional(input), "Dados do profissional salvos.", "settings-professional", View(input), ct);

    // ---- Plataforma ----
    [HttpGet]
    public async Task<IActionResult> Platform(CancellationToken ct) => View(await runtime.GetPlatformAsync(ct));

    [HttpPost]
    public async Task<IActionResult> Platform(PlatformInfo input, CancellationToken ct)
    {
        input.TimeZone = input.TimeZone?.Trim() ?? "";
        var response = await SaveAsync("Platform", input, SettingsValidation.Platform(input), "Dados da plataforma salvos.", "settings-platform", View(input), ct);
        if (response is RedirectToActionResult) AppTime.Configure(input.TimeZone);
        return response;
    }

    // ---- IA (Ollama) ----
    [HttpGet]
    public async Task<IActionResult> Ollama(CancellationToken ct) => View(await runtime.GetOllamaAsync(ct));

    [HttpPost]
    public async Task<IActionResult> Ollama(OllamaOptions input, CancellationToken ct)
    {
        input.BaseUrl = input.BaseUrl?.Trim() ?? "";
        input.Model = input.Model?.Trim() ?? "";
        return await SaveAsync("Ollama", input, SettingsValidation.Ollama(input), "Configuração da IA salva.", "settings-ollama", View(input), ct);
    }

    /// <summary>Testa a conexão com o servidor informado (mesmo antes de salvar) e lista os modelos instalados.</summary>
    [HttpPost]
    public async Task<IActionResult> OllamaTest(OllamaOptions input, CancellationToken ct)
    {
        input.BaseUrl = input.BaseUrl?.Trim() ?? "";
        if (!SettingsValidation.IsHttpUrl(input.BaseUrl))
        {
            ModelState.AddModelError(nameof(OllamaOptions.BaseUrl), "Informe um endereço http:// ou https:// válido para testar.");
            return View("Ollama", input);
        }
        try
        {
            var models = await ollama.ListModelsAsync(ct, input.BaseUrl);
            ViewData["Models"] = models;
            ViewData["TestOk"] = true;
            ViewData["TestMessage"] = models.Count == 0
                ? "Conexão estabelecida, mas nenhum modelo está instalado no servidor."
                : $"Conexão estabelecida. {models.Count} modelo(s) disponível(is).";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            log.LogWarning(ex, "Teste de conexão com o Ollama falhou.");
            ViewData["TestOk"] = false;
            ViewData["TestMessage"] = "Não foi possível conectar ao servidor informado. Confira o endereço e se o Ollama está em execução.";
        }
        return View("Ollama", input);
    }

    // ---- WhatsApp / Evolution ----
    [HttpGet]
    public async Task<IActionResult> Evolution(CancellationToken ct) => await EvolutionViewAsync(null, ct);

    [HttpPost]
    public async Task<IActionResult> Evolution(EvolutionOptions input, CancellationToken ct)
    {
        input.BaseUrl = input.BaseUrl?.Trim() ?? "";
        input.InstanceName = input.InstanceName?.Trim() ?? "";
        input.ApiKey = input.ApiKey?.Trim() ?? "";
        var check = SettingsValidation.Evolution(input);
        if (!check.Succeeded)
        {
            ModelState.AddErrors(check);
            return await EvolutionViewAsync(input, ct);
        }
        return await SaveAsync("Evolution", input, check, "Integração com o WhatsApp salva.", "settings-evolution", await EvolutionViewAsync(input, ct), ct);
    }

    [HttpPost]
    public async Task<IActionResult> ClearEvolutionKey(CancellationToken ct)
    {
        await admin.ClearSecretAsync("Evolution", nameof(EvolutionOptions.ApiKey), ct);
        await activity.LogAsync(User.GetUserId(), "settings-evolution", "Settings", null, "Removeu a chave da Evolution API", ct);
        TempData["Success"] = "Chave da Evolution API removida.";
        return RedirectToAction(nameof(Evolution));
    }

    // ---- E-mail (SMTP) ----
    [HttpGet]
    public async Task<IActionResult> Smtp(CancellationToken ct) => await SmtpViewAsync(null, ct);

    [HttpPost]
    public async Task<IActionResult> Smtp(SmtpOptions input, CancellationToken ct)
    {
        input.Host = input.Host?.Trim() ?? "";
        input.User = input.User?.Trim() ?? "";
        input.From = input.From?.Trim() ?? "";
        input.Password = input.Password ?? "";
        var check = SettingsValidation.Smtp(input);
        if (!check.Succeeded)
        {
            ModelState.AddErrors(check);
            return await SmtpViewAsync(input, ct);
        }
        return await SaveAsync("Smtp", input, check, "Configuração de e-mail salva.", "settings-smtp", await SmtpViewAsync(input, ct), ct);
    }

    [HttpPost]
    public async Task<IActionResult> ClearSmtpPassword(CancellationToken ct)
    {
        await admin.ClearSecretAsync("Smtp", nameof(SmtpOptions.Password), ct);
        await activity.LogAsync(User.GetUserId(), "settings-smtp", "Settings", null, "Removeu a senha do servidor de e-mail", ct);
        TempData["Success"] = "Senha do servidor de e-mail removida.";
        return RedirectToAction(nameof(Smtp));
    }

    // ---- helpers ----
    private async Task<IActionResult> SaveAsync<T>(
        string section, T input, OpResult check, string success, string action, IActionResult invalidView, CancellationToken ct)
        where T : class
    {
        if (!check.Succeeded) ModelState.AddErrors(check);
        if (!ModelState.IsValid) return invalidView;
        await admin.SaveAsync(section, input, ct);
        await activity.LogAsync(User.GetUserId(), action, "Settings", null, $"Atualizou as configurações ({section})", ct);
        TempData["Success"] = success;
        return RedirectToAction(section);
    }

    private async Task<IActionResult> EvolutionViewAsync(EvolutionOptions? posted, CancellationToken ct)
    {
        var (current, secrets) = await admin.LoadMaskedAsync<EvolutionOptions>("Evolution", ct);
        ViewData["KeySet"] = secrets.Contains(nameof(EvolutionOptions.ApiKey));
        ViewData["WebhookUrl"] = $"{Request.Scheme}://{Request.Host}/webhooks/evolution";
        ViewData["WebhookSecretSet"] = !string.IsNullOrWhiteSpace(config["Webhook:Secret"]);
        return View("Evolution", posted ?? current);
    }

    private async Task<IActionResult> SmtpViewAsync(SmtpOptions? posted, CancellationToken ct)
    {
        var (current, secrets) = await admin.LoadMaskedAsync<SmtpOptions>("Smtp", ct);
        ViewData["PasswordSet"] = secrets.Contains(nameof(SmtpOptions.Password));
        return View("Smtp", posted ?? current);
    }
}

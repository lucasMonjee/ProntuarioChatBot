using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Application.Services;

/// <summary>Validação das telas de configuração (regras de negócio; os campos são exibidos com os mesmos nomes).</summary>
public static class SettingsValidation
{
    public static OpResult Ollama(OllamaOptions o)
    {
        var r = new OpResult();
        if (!IsHttpUrl(o.BaseUrl)) r.Add(nameof(OllamaOptions.BaseUrl), "Informe um endereço http:// ou https:// válido.");
        if (string.IsNullOrWhiteSpace(o.Model)) r.Add(nameof(OllamaOptions.Model), "Informe o modelo.");
        else if (o.Model.Length > 120) r.Add(nameof(OllamaOptions.Model), "Nome de modelo grande demais.");
        if (o.TimeoutSeconds is < 5 or > 600) r.Add(nameof(OllamaOptions.TimeoutSeconds), "Use entre 5 e 600 segundos.");
        if (o.Temperature is < 0 or > 2) r.Add(nameof(OllamaOptions.Temperature), "Use um valor entre 0 e 2.");
        if (o.MaxToolIterations is < 1 or > 10) r.Add(nameof(OllamaOptions.MaxToolIterations), "Use entre 1 e 10 rodadas.");
        if (o.HistoryMessages is < 2 or > 100) r.Add(nameof(OllamaOptions.HistoryMessages), "Use entre 2 e 100 mensagens.");
        if (string.IsNullOrWhiteSpace(o.SystemPrompt)) r.Add(nameof(OllamaOptions.SystemPrompt), "Informe as instruções do assistente.");
        else if (o.SystemPrompt.Length > 8000) r.Add(nameof(OllamaOptions.SystemPrompt), "Instruções longas demais (máximo de 8.000 caracteres).");
        if (string.IsNullOrWhiteSpace(o.ErrorReply)) r.Add(nameof(OllamaOptions.ErrorReply), "Informe a mensagem de erro padrão.");
        return r;
    }

    public static OpResult Evolution(EvolutionOptions o)
    {
        var r = new OpResult();
        if (!IsHttpUrl(o.BaseUrl)) r.Add(nameof(EvolutionOptions.BaseUrl), "Informe um endereço http:// ou https:// válido.");
        if (string.IsNullOrWhiteSpace(o.InstanceName)) r.Add(nameof(EvolutionOptions.InstanceName), "Informe o nome da instância.");
        if (o.TimeoutSeconds is < 5 or > 300) r.Add(nameof(EvolutionOptions.TimeoutSeconds), "Use entre 5 e 300 segundos.");
        return r;
    }

    public static OpResult Smtp(SmtpOptions o)
    {
        var r = new OpResult();
        var any = !string.IsNullOrWhiteSpace(o.Host) || !string.IsNullOrWhiteSpace(o.From);
        if (any && string.IsNullOrWhiteSpace(o.Host)) r.Add(nameof(SmtpOptions.Host), "Informe o servidor SMTP.");
        if (any && EmailAddress.Normalize(o.From) is null) r.Add(nameof(SmtpOptions.From), "Informe um e-mail remetente válido.");
        if (o.Port is < 1 or > 65535) r.Add(nameof(SmtpOptions.Port), "Porta inválida.");
        return r;
    }

    public static OpResult Professional(ProfessionalInfo p)
    {
        var r = new OpResult();
        if (string.IsNullOrWhiteSpace(p.Name)) r.Add(nameof(ProfessionalInfo.Name), "Informe o nome do profissional.");
        if (!string.IsNullOrWhiteSpace(p.Email) && EmailAddress.Normalize(p.Email) is null) r.Add(nameof(ProfessionalInfo.Email), "E-mail inválido.");
        if (!string.IsNullOrWhiteSpace(p.Phone) && PhoneNumberNormalizer.Normalize(p.Phone) is null) r.Add(nameof(ProfessionalInfo.Phone), "Telefone inválido.");
        foreach (var (value, name) in new[] { (p.Name, nameof(p.Name)), (p.Registration, nameof(p.Registration)), (p.Specialty, nameof(p.Specialty)) })
            if (value?.Length > 200) r.Add(name, "Máximo de 200 caracteres.");
        return r;
    }

    public static OpResult Platform(PlatformInfo p)
    {
        var r = new OpResult();
        if (string.IsNullOrWhiteSpace(p.ClinicName)) r.Add(nameof(PlatformInfo.ClinicName), "Informe o nome da clínica.");
        else if (p.ClinicName.Length > 200) r.Add(nameof(PlatformInfo.ClinicName), "Máximo de 200 caracteres.");
        if (!string.IsNullOrWhiteSpace(p.ContactEmail) && EmailAddress.Normalize(p.ContactEmail) is null) r.Add(nameof(PlatformInfo.ContactEmail), "E-mail inválido.");
        if (!IsKnownZone(p.TimeZone)) r.Add(nameof(PlatformInfo.TimeZone), "Fuso horário desconhecido. Exemplo: America/Sao_Paulo.");
        return r;
    }

    public static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host);

    private static bool IsKnownZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        try { TimeZoneInfo.FindSystemTimeZoneById(id.Trim()); return true; }
        catch (TimeZoneNotFoundException) { return false; }
        catch (InvalidTimeZoneException) { return false; }
    }
}

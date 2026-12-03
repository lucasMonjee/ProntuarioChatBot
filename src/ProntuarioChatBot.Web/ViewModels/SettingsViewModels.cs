using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Web.ViewModels;

public sealed class SettingsIndexViewModel
{
    public required OllamaOptions Ollama { get; init; }
    public required EvolutionOptions Evolution { get; init; }
    public bool EvolutionKeySet { get; init; }
    public required SmtpOptions Smtp { get; init; }
    public bool SmtpPasswordSet { get; init; }
    public required ProfessionalInfo Professional { get; init; }
    public required PlatformInfo Platform { get; init; }
    public bool WebhookSecretSet { get; init; }
    public string WebhookUrl { get; init; } = "";
    public int Users { get; init; }
    public int ActivePhones { get; init; }
    public int KnowledgeDocuments { get; init; }
    public int Forms { get; init; }
}

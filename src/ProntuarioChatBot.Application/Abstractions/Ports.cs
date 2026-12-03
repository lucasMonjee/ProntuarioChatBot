using System.Text.Json;
using System.Text.Json.Nodes;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Application.Abstractions;

/// <summary>Configurações lidas em tempo de execução: valores do banco sobrepõem os do appsettings.</summary>
public interface IRuntimeSettings
{
    Task<OllamaOptions> GetOllamaAsync(CancellationToken ct = default);
    Task<EvolutionOptions> GetEvolutionAsync(CancellationToken ct = default);
    Task<SmtpOptions> GetSmtpAsync(CancellationToken ct = default);
    Task<ProfessionalInfo> GetProfessionalAsync(CancellationToken ct = default);
    Task<PlatformInfo> GetPlatformAsync(CancellationToken ct = default);
}

public interface ISettingsAdmin
{
    /// <summary>Carrega para edição: segredos vêm em branco; <c>SecretsSet</c> diz quais já estão definidos.</summary>
    Task<(T Value, HashSet<string> SecretsSet)> LoadMaskedAsync<T>(string section, CancellationToken ct = default)
        where T : class, new();

    /// <summary>Grava. Segredo vazio = mantém o atual.</summary>
    Task SaveAsync<T>(string section, T value, CancellationToken ct = default) where T : class;

    Task ClearSecretAsync(string section, string property, CancellationToken ct = default);
}

public interface IEmailSender
{
    /// <summary>Retorna false quando não foi possível enviar (SMTP ausente ou falha).</summary>
    Task<bool> SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default);
}

public sealed record OllamaToolCall(string Name, JsonElement Arguments);

/// <param name="RawMessage">Mensagem do assistente como veio do Ollama (para devolver ao contexto junto com os resultados).</param>
public sealed record OllamaReply(string Content, IReadOnlyList<OllamaToolCall> ToolCalls, JsonObject RawMessage);

public interface IOllamaClient
{
    Task<OllamaReply> ChatAsync(IReadOnlyList<JsonObject> messages, IReadOnlyList<JsonObject> tools, CancellationToken ct);

    /// <summary>Modelos instalados no servidor Ollama (GET /api/tags). Sem <paramref name="baseUrl"/>, usa o configurado.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct, string? baseUrl = null) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}

public interface IWhatsAppSender
{
    /// <summary>Envia texto para um número E.164. O destino vem do remetente já autorizado, nunca do modelo.</summary>
    Task SendTextAsync(string phoneE164, string text, CancellationToken ct);
}

public enum PasswordVerification { Failed, Success, SuccessRehashNeeded }

/// <summary>Hash de senhas (a implementação usa o PasswordHasher do ASP.NET Identity).</summary>
public interface IPasswordHasher
{
    string Hash(AppUser user, string password);
    PasswordVerification Verify(AppUser user, string hash, string password);
}

public interface IActivityLogger
{
    /// <summary>Registra uma atividade. A descrição não pode conter dados clínicos.</summary>
    Task LogAsync(Guid? userId, string action, string entityType, Guid? entityId, string description,
        CancellationToken ct = default);
}

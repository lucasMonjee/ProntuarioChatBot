using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Api.Webhook;

/// <summary>Valida a autenticidade do webhook (14.2 passo 1) por segredo compartilhado em cabeçalho.</summary>
public sealed class WebhookAuthenticator(IOptions<WebhookOptions> options, ILogger<WebhookAuthenticator> log)
{
    public bool IsAuthentic(HttpRequest request)
    {
        var o = options.Value;
        if (string.IsNullOrEmpty(o.Secret))
        {
            log.LogError("Webhook:Secret não configurado; todos os webhooks serão rejeitados.");
            return false;
        }

        if (!request.Headers.TryGetValue(o.SecretHeaderName, out var provided) || provided.Count != 1)
            return false;

        // Compara hashes de tamanho fixo em tempo constante (não vaza tamanho nem prefixo do segredo).
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(provided.ToString()));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(o.Secret));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}

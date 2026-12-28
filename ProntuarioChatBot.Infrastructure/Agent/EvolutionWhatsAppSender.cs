using System.Net.Http.Json;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Infrastructure.Agent;

/// <summary>Envio pela Evolution API (POST /message/sendText/{instância}), com as configurações atuais.</summary>
public sealed class EvolutionWhatsAppSender(HttpClient http, IRuntimeSettings settings) : IWhatsAppSender
{
    private const int MaxChunk = 3500; // WhatsApp aceita ~4096; folga para segurança

    public async Task SendTextAsync(string phoneE164, string text, CancellationToken ct)
    {
        var o = await settings.GetEvolutionAsync(ct);
        if (string.IsNullOrWhiteSpace(o.InstanceName) || string.IsNullOrWhiteSpace(o.ApiKey))
            throw new InvalidOperationException("A instância e a chave da Evolution API precisam estar configuradas.");

        var number = phoneE164.TrimStart('+');
        var url = new Uri($"{o.BaseUrl.TrimEnd('/')}/message/sendText/{Uri.EscapeDataString(o.InstanceName)}", UriKind.Absolute);
        foreach (var chunk in Split(text))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, o.TimeoutSeconds)));
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(new { number, text = chunk }),
            };
            request.Headers.Add("apikey", o.ApiKey);
            using var response = await http.SendAsync(request, timeout.Token);
            response.EnsureSuccessStatusCode();
        }
    }

    private static IEnumerable<string> Split(string text)
    {
        if (text.Length <= MaxChunk) { yield return text; yield break; }
        for (var i = 0; i < text.Length; i += MaxChunk)
            yield return text.Substring(i, Math.Min(MaxChunk, text.Length - i));
    }
}

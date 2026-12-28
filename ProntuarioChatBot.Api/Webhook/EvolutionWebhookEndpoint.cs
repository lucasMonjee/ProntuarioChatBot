using System.Text.Json;
using ProntuarioChatBot.Application.Webhook;

namespace ProntuarioChatBot.Api.Webhook;

public static class EvolutionWebhookEndpoint
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapEvolutionWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost("/webhooks/evolution", async (
            HttpRequest request,
            WebhookAuthenticator authenticator,
            IncomingMessageHandler handler,
            ILogger<IncomingMessageHandler> log,
            CancellationToken ct) =>
        {
            // 1. Autenticidade. Sem segredo válido: 401 e nada é lido nem processado.
            if (!authenticator.IsAuthentic(request)) return Results.Unauthorized();

            EvolutionWebhookPayload? payload;
            try
            {
                payload = await JsonSerializer.DeserializeAsync<EvolutionWebhookPayload>(
                    request.Body, JsonOptions, ct);
            }
            catch (JsonException)
            {
                return Results.Ok(); // payload ilegível: ignora (não adianta a Evolution reenviar).
            }

            if (payload is null) return Results.Ok();

            // A resposta é sempre 200 vazio, qualquer que seja o resultado: não revela à Evolution
            // (nem a quem quer que consiga forjar uma chamada) se um número está autorizado.
            var outcome = await handler.HandleAsync(payload, ct);
            log.LogInformation("Webhook processado: {Outcome}.", outcome);
            return Results.Ok();
        }).AllowAnonymous(); // autenticado por segredo compartilhado (WebhookAuthenticator), não por cookie
    }
}

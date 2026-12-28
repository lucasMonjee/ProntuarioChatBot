using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Infrastructure.Agent;

/// <summary>
/// Cliente mínimo do Ollama (sem streaming), com tool calling. Endereço, modelo e limites vêm das
/// configurações em tempo de execução, então mudar na tela de Configurações vale sem reiniciar.
/// </summary>
public sealed class OllamaClient(HttpClient http, IRuntimeSettings settings) : IOllamaClient
{
    public async Task<OllamaReply> ChatAsync(
        IReadOnlyList<JsonObject> messages, IReadOnlyList<JsonObject> tools, CancellationToken ct)
    {
        var o = await settings.GetOllamaAsync(ct);
        var body = new JsonObject
        {
            ["model"] = o.Model,
            ["stream"] = false,
            ["messages"] = new JsonArray(messages.Select(m => (JsonNode)m.DeepClone()).ToArray()),
            ["options"] = new JsonObject { ["temperature"] = o.Temperature, ["num_ctx"] = Math.Max(2048, o.ContextLength) },
        };
        if (tools.Count > 0)
            body["tools"] = new JsonArray(tools.Select(t => (JsonNode)t.DeepClone()).ToArray());

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, o.TimeoutSeconds)));

        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(Url(o, "api/chat"), content, timeout.Token);
        response.EnsureSuccessStatusCode();

        var root = JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token))
                   ?? throw new InvalidOperationException("Resposta vazia do Ollama.");
        var message = root["message"] as JsonObject
                      ?? throw new InvalidOperationException("Resposta do Ollama sem 'message'.");

        var calls = new List<OllamaToolCall>();
        if (message["tool_calls"] is JsonArray array)
        {
            foreach (var item in array)
            {
                var fn = item?["function"];
                var name = fn?["name"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(name)) continue;
                calls.Add(new OllamaToolCall(name, ParseArguments(fn?["arguments"])));
            }
        }

        return new OllamaReply(message["content"]?.GetValue<string>() ?? "", calls, (JsonObject)message.DeepClone());
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct, string? baseUrl = null)
    {
        var o = await settings.GetOllamaAsync(ct);
        if (!string.IsNullOrWhiteSpace(baseUrl)) o.BaseUrl = baseUrl;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var response = await http.GetAsync(Url(o, "api/tags"), timeout.Token);
        response.EnsureSuccessStatusCode();
        var root = JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        return (root?["models"] as JsonArray ?? [])
            .Select(m => m?["name"]?.GetValue<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static Uri Url(OllamaOptions o, string path) =>
        new(o.BaseUrl.TrimEnd('/') + "/" + path, UriKind.Absolute);

    /// <summary>Alguns modelos devolvem os argumentos como objeto, outros como string JSON.</summary>
    private static JsonElement ParseArguments(JsonNode? node)
    {
        var json = node switch
        {
            JsonObject obj => obj.ToJsonString(),
            JsonValue v when v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) => s,
            _ => "{}",
        };
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : EmptyObject();
        }
        catch (JsonException)
        {
            return EmptyObject();
        }
    }

    private static JsonElement EmptyObject()
    {
        using var doc = JsonDocument.Parse("{}");
        return doc.RootElement.Clone();
    }
}

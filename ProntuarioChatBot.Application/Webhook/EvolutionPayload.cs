using System.Text.Json.Serialization;

namespace ProntuarioChatBot.Application.Webhook;

// Subconjunto do evento "messages.upsert" da Evolution API (v2) que o backend precisa.
public sealed class EvolutionWebhookPayload
{
    [JsonPropertyName("event")] public string? Event { get; set; }
    [JsonPropertyName("instance")] public string? Instance { get; set; }

    /// <summary>JID do número conectado à instância (dono da conexão).</summary>
    [JsonPropertyName("sender")] public string? Sender { get; set; }

    [JsonPropertyName("data")] public EvolutionMessageData? Data { get; set; }
}

public sealed class EvolutionMessageData
{
    [JsonPropertyName("key")] public EvolutionMessageKey? Key { get; set; }
    [JsonPropertyName("pushName")] public string? PushName { get; set; }
    [JsonPropertyName("message")] public EvolutionMessageContent? Message { get; set; }
}

public sealed class EvolutionMessageKey
{
    [JsonPropertyName("remoteJid")] public string? RemoteJid { get; set; }
    [JsonPropertyName("fromMe")] public bool FromMe { get; set; }
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("participant")] public string? Participant { get; set; }

    // Quando o remoteJid vem como @lid, a Evolution informa o número real nestes campos.
    [JsonPropertyName("remoteJidAlt")] public string? RemoteJidAlt { get; set; }
    [JsonPropertyName("senderPn")] public string? SenderPn { get; set; }
}

public sealed class EvolutionMessageContent
{
    [JsonPropertyName("conversation")] public string? Conversation { get; set; }
    [JsonPropertyName("extendedTextMessage")] public EvolutionExtendedText? ExtendedTextMessage { get; set; }
}

public sealed class EvolutionExtendedText
{
    [JsonPropertyName("text")] public string? Text { get; set; }
}

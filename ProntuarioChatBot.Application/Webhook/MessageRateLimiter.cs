using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Configuration;

namespace ProntuarioChatBot.Application.Webhook;

public interface IMessageRateLimiter
{
    /// <summary>Registra uma mensagem para a chave; false se o limite por minuto foi excedido.</summary>
    bool TryAcquire(Guid key);
}

/// <summary>Janela deslizante em memória. Barra rajadas e loops de mensagens de um mesmo número.</summary>
public sealed class SlidingWindowRateLimiter(IOptions<WebhookOptions> options, TimeProvider time) : IMessageRateLimiter
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<Guid, Queue<DateTime>> _hits = new();

    public bool TryAcquire(Guid key)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var limit = options.Value.MaxMessagesPerMinute;
        var queue = _hits.GetOrAdd(key, _ => new Queue<DateTime>());

        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= Window) queue.Dequeue();
            if (queue.Count >= limit) return false;
            queue.Enqueue(now);
            return true;
        }
    }
}

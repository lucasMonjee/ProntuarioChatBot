using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Application.Common;

namespace ProntuarioChatBot.Infrastructure.Persistence;

public static class PagingExtensions
{
    /// <summary>Total + página corrigida (nunca além da última) + itens, em duas consultas.</summary>
    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, PageQuery q, CancellationToken ct = default)
    {
        var total = await query.CountAsync(ct);
        var size = q.SafePageSize;
        var page = Math.Min(q.SafePage, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        var items = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<T>(items, page, size, total);
    }
}

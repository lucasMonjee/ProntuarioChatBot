namespace ProntuarioChatBot.Application.Common;

/// <summary>Resultado de uma operação de negócio, com erros por campo (chave vazia = erro geral).</summary>
public class OpResult
{
    public Dictionary<string, List<string>> Errors { get; } = new();
    public bool Succeeded => Errors.Count == 0;
    public string? FirstError => Errors.Values.SelectMany(v => v).FirstOrDefault();

    public OpResult Add(string key, string message)
    {
        if (!Errors.TryGetValue(key, out var list)) Errors[key] = list = new List<string>();
        list.Add(message);
        return this;
    }

    public static OpResult Ok() => new();
    public static OpResult Fail(string message, string key = "") => new OpResult().Add(key, message);
}

public sealed class OpResult<T> : OpResult
{
    public T? Value { get; init; }
    public static OpResult<T> Ok(T value) => new() { Value = value };
    /// <summary>Converte um resultado sem valor (erros de validação) para o tipo genérico.</summary>
    public static OpResult<T> From(OpResult source)
    {
        var r = new OpResult<T>();
        foreach (var (k, v) in source.Errors) foreach (var m in v) r.Add(k, m);
        return r;
    }

    public static new OpResult<T> Fail(string message, string key = "")
    {
        var r = new OpResult<T>();
        r.Add(key, message);
        return r;
    }
}

public interface IPaged
{
    int Page { get; }
    int PageSize { get; }
    int Total { get; }
    int TotalPages { get; }
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total) : IPaged
{
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

/// <summary>Parâmetros comuns de listagem (busca, ordenação, paginação).</summary>
public class PageQuery
{
    public string? Search { get; set; }
    public string? Sort { get; set; }
    public string Dir { get; set; } = "asc";
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;

    public bool Desc => string.Equals(Dir, "desc", StringComparison.OrdinalIgnoreCase);
    public int SafePage => Math.Max(1, Page);
    public int SafePageSize => Math.Clamp(PageSize, 5, 50);
}

/// <summary>Política de senha como resultado de operação (erros no campo informado).</summary>
public static class PasswordCheck
{
    public static OpResult Run(string? password, string key = "Password")
    {
        var result = new OpResult();
        foreach (var message in PasswordPolicy.Validate(password)) result.Add(key, message);
        return result;
    }
}

namespace ProntuarioChatBot.Domain;

/// <summary>
/// Pergunta do tipo tabela. Nas opções, a 1ª linha traz as colunas separadas por "|" e as demais, uma linha da tabela cada.
/// Coluna terminada em "?" é respondida com Sim/Não. Resposta guardada: uma linha por linha preenchida, células separadas
/// por tabulação, começando pelo rótulo (assim, mudar a ordem das linhas não troca as respostas de lugar).
/// </summary>
public sealed record AnamnesisTable(IReadOnlyList<string> Columns, IReadOnlyList<string> Rows)
{
    public const int MaxCell = 200;
    private const char Separator = '\t';

    public int CellCount => Columns.Count * Rows.Count;

    public static AnamnesisTable Parse(string? options)
    {
        var lines = AnamnesisRules.SplitOptions(options);
        var columns = lines.Count == 0 ? []
            : lines[0].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new AnamnesisTable(columns, lines.Skip(1).ToList());
    }

    public static bool IsYesNo(string column) => column.EndsWith('?');

    /// <summary>Junta as células recebidas (linha a linha) no formato guardado; linhas em branco são omitidas.</summary>
    public IReadOnlyList<string> Pack(IReadOnlyList<string> cells)
    {
        var packed = new List<string>();
        for (var r = 0; r < Rows.Count; r++)
        {
            var row = Enumerable.Range(r * Columns.Count, Columns.Count).Select(i => i < cells.Count ? Clean(cells[i]) : "").ToList();
            if (row.Any(c => c.Length > 0)) packed.Add(Rows[r] + Separator + string.Join(Separator, row));
        }
        return packed;
    }

    public string Cell(IReadOnlyList<string> stored, string row, int column)
    {
        var parts = stored.Select(l => l.Split(Separator)).FirstOrDefault(p => p[0] == row);
        return parts is not null && column + 1 < parts.Length ? parts[column + 1] : "";
    }

    /// <summary>Uma linha legível por linha preenchida: "Pai — Nome: João; Idade: 60".</summary>
    public string Display(IReadOnlyList<string> stored) => string.Join("\n", stored.Select(line =>
    {
        var parts = line.Split(Separator);
        return parts[0] + " — " + string.Join("; ", parts.Skip(1).Select((value, i) => (value, i))
            .Where(x => x.value.Length > 0).Select(x => $"{(x.i < Columns.Count ? Columns[x.i].TrimEnd('?') : "Outro")}: {x.value}"));
    }));

    private static string Clean(string? s) =>
        string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

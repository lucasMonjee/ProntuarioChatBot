namespace ProntuarioChatBot.Domain;

/// <summary>Regras e rótulos da anamnese: opções, tipos de pergunta e situação do preenchimento.</summary>
public static class AnamnesisRules
{
    public static IReadOnlyList<string> SplitOptions(string? options) =>
        (options ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static bool UsesOptions(QuestionType t) => t is QuestionType.SingleChoice or QuestionType.MultipleChoice or QuestionType.Table;

    public static string TypeLabel(QuestionType t) => t switch
    {
        QuestionType.ShortText => "Texto curto", QuestionType.LongText => "Texto longo", QuestionType.YesNo => "Sim ou não",
        QuestionType.SingleChoice => "Escolha única", QuestionType.MultipleChoice => "Múltipla escolha",
        QuestionType.Number => "Número", QuestionType.Date => "Data",
        QuestionType.Scale => "Escala de 0 a 10", QuestionType.Table => "Tabela", _ => t.ToString(),
    };

    public static string StatusLabel(FillingStatus s) => s switch
    {
        FillingStatus.Completed => "Concluída", FillingStatus.InProgress => "Em andamento",
        FillingStatus.Submitted => "Respondida pelo paciente", _ => "Pendente",
    };

    public static string StatusTone(FillingStatus s) => s switch
    {
        FillingStatus.Completed => "success", FillingStatus.InProgress => "warning", FillingStatus.Submitted => "info", _ => "neutral",
    };

    public static string Join(IEnumerable<string> values) => string.Join("\n", values);

    public static string[] Split(string? stored) =>
        string.IsNullOrEmpty(stored) ? [] : stored.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}

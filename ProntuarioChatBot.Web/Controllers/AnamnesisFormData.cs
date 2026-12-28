using ProntuarioChatBot.Application.Dtos;
using ProntuarioChatBot.Domain;

namespace ProntuarioChatBot.Web.Controllers;

/// <summary>Leitura das respostas enviadas pelos campos <c>q_{id}</c> de <c>_Questions.cshtml</c>.</summary>
internal static class AnamnesisFormData
{
    public static Dictionary<Guid, List<string>> Read(IFormCollection form)
    {
        var submitted = new Dictionary<Guid, List<string>>();
        foreach (var key in form.Keys.Where(k => k.StartsWith("q_", StringComparison.Ordinal)))
            if (Guid.TryParse(key.AsSpan(2), out var qid)) submitted[qid] = form[key].Select(v => v ?? "").ToList();
        return submitted;
    }

    /// <summary>Mantém o que a pessoa digitou ao reexibir o formulário com erros.</summary>
    public static List<CategoryView> Overlay(IReadOnlyList<CategoryView> categories, Dictionary<Guid, List<string>> submitted) =>
        categories.Select(c => new CategoryView(c.Category, c.Questions
            .Select(q => submitted.TryGetValue(q.Question.Id, out var v) ? q with { Values = Typed(q.Question, v) } : q)
            .ToList())).ToList();

    private static IReadOnlyList<string> Typed(AnamnesisQuestion q, List<string> values) =>
        q.Type == QuestionType.Table ? AnamnesisTable.Parse(q.Options).Pack(values)
            : values.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
}

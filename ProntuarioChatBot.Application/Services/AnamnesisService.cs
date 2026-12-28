using System.Globalization;

namespace ProntuarioChatBot.Application.Services;

/// <summary>Formulários de anamnese configuráveis (categorias e perguntas) e o preenchimento por paciente.</summary>
public sealed class AnamnesisService(
    IAnamnesisRepository repo, IAnamnesisInviteRepository invites, IPatientRepository patients, IUnitOfWork uow, TimeProvider time, IActivityLogger activity)
{
    // ======================= Formulários =======================
    public Task<IReadOnlyList<FormListItem>> ListFormsAsync(CancellationToken ct = default) => repo.ListFormSummariesAsync(ct);

    public Task<List<AnamnesisForm>> ActiveFormsAsync(CancellationToken ct = default) => repo.ListActiveFormsAsync(ct);

    public Task<AnamnesisForm?> GetFormAsync(Guid id, bool onlyActiveQuestions = false, CancellationToken ct = default) =>
        repo.GetFormTreeAsync(id, onlyActiveQuestions, ct);

    public async Task<OpResult<AnamnesisForm>> SaveFormAsync(Guid? id, FormInput input, Guid userId, CancellationToken ct = default)
    {
        var name = input.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return OpResult<AnamnesisForm>.Fail("Informe o nome do formulário.", nameof(FormInput.Name));
        if (await repo.FormNameInUseAsync(name, id, ct))
            return OpResult<AnamnesisForm>.Fail("Já existe um formulário com este nome.", nameof(FormInput.Name));

        var now = time.GetUtcNow().UtcDateTime;
        AnamnesisForm form;
        if (id is null) { form = new AnamnesisForm { CreatedAt = now }; repo.AddForm(form); }
        else
        {
            var existing = await repo.FindFormAsync(id.Value, ct);
            if (existing is null) return OpResult<AnamnesisForm>.Fail("Formulário não encontrado.");
            form = existing;
        }
        form.Name = name;
        form.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        form.IsActive = input.IsActive;
        form.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, id is null ? "anamnesis-form-created" : "anamnesis-form-updated",
            "AnamnesisForm", form.Id, id is null ? "Criou um formulário de anamnese" : "Atualizou um formulário de anamnese", ct);
        return OpResult<AnamnesisForm>.Ok(form);
    }

    /// <summary>Cria a ficha padrão da clínica (se ainda não existir um formulário com este nome).</summary>
    public async Task<OpResult<AnamnesisForm>> CreateStandardAsync(Guid? userId, CancellationToken ct = default)
    {
        if (await repo.FormNameInUseAsync(AnamnesisTemplates.IntegrativeTherapiesName, null, ct))
            return OpResult<AnamnesisForm>.Fail("A ficha padrão já foi criada.");

        var form = AnamnesisTemplates.IntegrativeTherapies(time.GetUtcNow().UtcDateTime);
        repo.AddForm(form);
        await uow.SaveChangesAsync(ct);
        if (userId is not null)
            await activity.LogAsync(userId, "anamnesis-form-created", "AnamnesisForm", form.Id, "Criou a ficha de anamnese padrão", ct);
        return OpResult<AnamnesisForm>.Ok(form);
    }

    /// <summary>Exclui uma ficha nunca usada (categorias e perguntas saem em cascata). As usadas só podem ser desativadas.</summary>
    public async Task<OpResult> DeleteFormAsync(Guid formId, Guid userId, CancellationToken ct = default)
    {
        var form = await repo.FindFormAsync(formId, ct);
        if (form is null) return OpResult.Fail("Formulário não encontrado.");
        if (await repo.FormInUseAsync(formId, ct))
            return OpResult.Fail("Esta ficha já foi usada com pacientes e não pode ser excluída. Você pode desativá-la.");
        repo.RemoveForm(form);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "anamnesis-form-deleted", "AnamnesisForm", formId, "Excluiu um formulário de anamnese", ct);
        return OpResult.Ok();
    }

    // ======================= Categorias =======================
    public async Task<OpResult<AnamnesisCategory>> SaveCategoryAsync(
        Guid formId, Guid? categoryId, CategoryInput input, Guid userId, CancellationToken ct = default)
    {
        var form = await repo.FindFormAsync(formId, ct);
        if (form is null) return OpResult<AnamnesisCategory>.Fail("Formulário não encontrado.");
        var name = input.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return OpResult<AnamnesisCategory>.Fail("Informe o nome da categoria.", nameof(CategoryInput.Name));

        AnamnesisCategory cat;
        if (categoryId is null)
        {
            cat = new AnamnesisCategory { FormId = formId, Order = await repo.NextCategoryOrderAsync(formId, ct) };
            repo.AddCategory(cat);
        }
        else
        {
            var existing = await repo.FindCategoryAsync(categoryId.Value, ct);
            if (existing is null || existing.FormId != formId) return OpResult<AnamnesisCategory>.Fail("Categoria não encontrada.");
            cat = existing;
        }
        cat.Name = name;
        cat.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        cat.StaffOnly = input.StaffOnly;
        form.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "anamnesis-form-updated", "AnamnesisForm", formId, "Alterou as categorias de um formulário de anamnese", ct);
        return OpResult<AnamnesisCategory>.Ok(cat);
    }

    public async Task<OpResult> DeleteCategoryAsync(Guid categoryId, Guid userId, CancellationToken ct = default)
    {
        var cat = await repo.FindCategoryWithQuestionsAsync(categoryId, ct);
        if (cat is null) return OpResult.Fail("Categoria não encontrada.");
        var ids = cat.Questions.Select(q => q.Id).ToList();
        if (ids.Count > 0 && await repo.AnyAnswerForQuestionsAsync(ids, ct))
            return OpResult.Fail("Esta categoria tem perguntas já respondidas. Desative as perguntas em vez de excluir a categoria.");
        repo.RemoveCategory(cat); // perguntas sem respostas saem em cascata
        await TouchFormAsync(cat.FormId, ct);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "anamnesis-form-updated", "AnamnesisForm", cat.FormId, "Removeu uma categoria de um formulário de anamnese", ct);
        return OpResult.Ok();
    }

    public async Task<Guid?> MoveCategoryAsync(Guid categoryId, int direction, CancellationToken ct = default)
    {
        var cat = await repo.FindCategoryAsync(categoryId, ct);
        if (cat is null) return null;
        var siblings = await repo.ListCategoriesOrderedAsync(cat.FormId, ct);
        Reorder(siblings, cat, direction, (c, o) => c.Order = o);
        await uow.SaveChangesAsync(ct);
        return cat.FormId;
    }

    // ======================= Perguntas =======================
    public async Task<OpResult<AnamnesisQuestion>> SaveQuestionAsync(
        Guid categoryId, Guid? questionId, QuestionInput input, Guid userId, CancellationToken ct = default)
    {
        var cat = await repo.GetCategoryAsync(categoryId, ct);
        if (cat is null) return OpResult<AnamnesisQuestion>.Fail("Categoria não encontrada.");

        var result = new OpResult<AnamnesisQuestion>();
        var text = input.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text)) result.Add(nameof(QuestionInput.Text), "Informe o texto da pergunta.");
        if (!Enum.IsDefined(input.Type)) result.Add(nameof(QuestionInput.Type), "Tipo inválido.");
        var options = AnamnesisRules.SplitOptions(input.Options);
        if (AnamnesisRules.UsesOptions(input.Type) && options.Count < 2)
            result.Add(nameof(QuestionInput.Options), input.Type == QuestionType.Table
                ? "Informe as colunas na 1ª linha (separadas por |) e ao menos uma linha da tabela."
                : "Informe ao menos duas opções, uma por linha.");
        if (!result.Succeeded) return result;

        AnamnesisQuestion q;
        if (questionId is null)
        {
            q = new AnamnesisQuestion { CategoryId = categoryId, Order = await repo.NextQuestionOrderAsync(categoryId, ct) };
            repo.AddQuestion(q);
        }
        else
        {
            var existing = await repo.FindQuestionAsync(questionId.Value, ct);
            if (existing is null || existing.CategoryId != categoryId) return OpResult<AnamnesisQuestion>.Fail("Pergunta não encontrada.");
            q = existing;
        }
        q.Text = text!;
        q.HelpText = string.IsNullOrWhiteSpace(input.HelpText) ? null : input.HelpText.Trim();
        q.Type = input.Type;
        q.Options = AnamnesisRules.UsesOptions(input.Type) ? string.Join("\n", options) : null;
        q.IsRequired = input.IsRequired;
        q.IsActive = input.IsActive;
        await TouchFormAsync(cat.FormId, ct);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "anamnesis-form-updated", "AnamnesisForm", cat.FormId, "Alterou as perguntas de um formulário de anamnese", ct);
        return OpResult<AnamnesisQuestion>.Ok(q);
    }

    /// <summary>Exclui a pergunta; se já houver respostas, apenas a desativa (preserva o histórico).</summary>
    public async Task<(OpResult Result, Guid? FormId, bool Deactivated)> DeleteQuestionAsync(Guid questionId, Guid userId, CancellationToken ct = default)
    {
        var q = await repo.FindQuestionAsync(questionId, ct);
        if (q is null) return (OpResult.Fail("Pergunta não encontrada."), null, false);
        var formId = await repo.GetCategoryFormIdAsync(q.CategoryId, ct) ?? Guid.Empty;
        var deactivated = await repo.AnyAnswerForQuestionsAsync([questionId], ct);
        if (deactivated) q.IsActive = false; else repo.RemoveQuestion(q);
        await TouchFormAsync(formId, ct);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "anamnesis-form-updated", "AnamnesisForm", formId, "Removeu uma pergunta de um formulário de anamnese", ct);
        return (OpResult.Ok(), formId, deactivated);
    }

    public async Task<Guid?> MoveQuestionAsync(Guid questionId, int direction, CancellationToken ct = default)
    {
        var q = await repo.FindQuestionAsync(questionId, ct);
        if (q is null) return null;
        var siblings = await repo.ListQuestionsOrderedAsync(q.CategoryId, ct);
        Reorder(siblings, q, direction, (x, o) => x.Order = o);
        await uow.SaveChangesAsync(ct);
        return await repo.GetCategoryFormIdAsync(q.CategoryId, ct);
    }

    public async Task<(AnamnesisCategory Category, AnamnesisQuestion Question)?> GetQuestionAsync(Guid questionId, CancellationToken ct = default)
    {
        var q = await repo.GetQuestionAsync(questionId, ct);
        if (q is null) return null;
        var c = await repo.GetCategoryAsync(q.CategoryId, ct);
        return c is null ? null : (c, q);
    }

    public Task<AnamnesisCategory?> GetCategoryAsync(Guid categoryId, CancellationToken ct = default) =>
        repo.GetCategoryAsync(categoryId, ct);

    // ======================= Preenchimentos =======================
    public Task<PagedResult<FillingListItem>> SearchFillingsAsync(FillingQuery q, CancellationToken ct = default) =>
        repo.SearchFillingsAsync(q, ct);

    public async Task<OpResult<AnamnesisFilling>> StartAsync(Guid patientId, Guid formId, Guid userId, CancellationToken ct = default)
    {
        var status = await patients.GetStatusAsync(patientId, ct);
        if (status is null) return OpResult<AnamnesisFilling>.Fail("Paciente não encontrado.", "patientId");
        if (status != PatientStatus.Active) return OpResult<AnamnesisFilling>.Fail("Este paciente está inativo.", "patientId");
        var form = await repo.GetFormAsync(formId, ct);
        if (form is null || !form.IsActive) return OpResult<AnamnesisFilling>.Fail("Selecione um formulário ativo.", "formId");

        var now = time.GetUtcNow().UtcDateTime;
        var filling = new AnamnesisFilling { PatientId = patientId, FormId = formId, AuthorUserId = userId, Status = FillingStatus.Pending, CreatedAt = now, UpdatedAt = now };
        repo.AddFilling(filling);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "anamnesis-started", "AnamnesisFilling", filling.Id, "Iniciou uma anamnese", ct);
        return OpResult<AnamnesisFilling>.Ok(filling);
    }

    /// <summary>Visão do preenchimento. Para edição mostra só perguntas ativas; para leitura, também as inativas já respondidas.</summary>
    public async Task<FillingView?> GetFillingAsync(Guid id, bool forEditing, CancellationToken ct = default)
    {
        var header = await repo.GetFillingHeaderAsync(id, ct);
        if (header is null) return null;

        var answers = await repo.GetAnswersAsync(id, ct);
        var categories = await repo.ListCategoriesWithQuestionsAsync(header.Filling.FormId, ct);
        return new FillingView(header.Filling, header.PatientName, header.FormName, header.AuthorName,
            BuildViews(categories, answers, includeAnsweredInactive: !forEditing), await invites.GetSubmissionAsync(id, ct));
    }

    internal static List<CategoryView> BuildViews(
        IEnumerable<AnamnesisCategory> categories, IReadOnlyDictionary<Guid, string> answers, bool includeAnsweredInactive) =>
        categories.Select(c => new CategoryView(c, c.Questions
                .Where(q => q.IsActive || (includeAnsweredInactive && answers.ContainsKey(q.Id)))
                .OrderBy(q => q.Order)
                .Select(q => new QuestionView(q, AnamnesisRules.Split(answers.GetValueOrDefault(q.Id)))).ToList()))
            .Where(c => c.Questions.Count > 0).ToList();

    public async Task<OpResult> SaveAnswersAsync(
        Guid fillingId, IReadOnlyDictionary<Guid, List<string>> submitted, bool complete, Guid userId, CancellationToken ct = default)
    {
        var filling = await repo.FindFillingWithAnswersAsync(fillingId, ct);
        if (filling is null) return OpResult.Fail("Anamnese não encontrada.");

        var questions = await repo.ListActiveQuestionsOfFormAsync(filling.FormId, ct);

        var (result, cleaned) = Validate(questions, submitted, complete);
        if (!result.Succeeded) return result;

        foreach (var (qid, value) in cleaned)
        {
            var existing = filling.Answers.FirstOrDefault(a => a.QuestionId == qid);
            if (existing is not null) existing.Value = value;
            else if (value.Length > 0)
                repo.AddAnswer(new AnamnesisAnswer { FillingId = fillingId, QuestionId = qid, Value = value });
        }
        var hasAny = cleaned.Values.Any(v => v.Length > 0) ||
                     filling.Answers.Any(a => a.Value.Length > 0 && !cleaned.ContainsKey(a.QuestionId));
        filling.UpdateProgress(hasAny, complete, time.GetUtcNow().UtcDateTime);
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, complete ? "anamnesis-completed" : "anamnesis-saved", "AnamnesisFilling", fillingId,
            complete ? "Concluiu uma anamnese" : "Salvou o rascunho de uma anamnese", ct);
        return OpResult.Ok();
    }

    /// <summary>
    /// Grava UMA resposta (usado pelo agente de IA, após confirmação). Usa a anamnese em andamento mais recente do
    /// paciente para o formulário da pergunta; se não houver (ou estiver concluída), abre uma nova.
    /// </summary>
    public async Task<OpResult> SetAnswerAsync(Guid patientId, Guid questionId, string? value, Guid userId, CancellationToken ct = default)
    {
        var question = await repo.GetQuestionAsync(questionId, ct);
        if (question is null || !question.IsActive) return OpResult.Fail("Pergunta não encontrada ou inativa.");
        var formId = await repo.GetCategoryFormIdAsync(question.CategoryId, ct) ?? Guid.Empty;
        var (clean, error) = Normalize(question, [value ?? ""]);
        if (error is not null) return OpResult.Fail($"Resposta inválida: {error}");
        if (clean.Length == 0) return OpResult.Fail("Resposta vazia.");

        if (await patients.GetStatusAsync(patientId, ct) != PatientStatus.Active) return OpResult.Fail("Paciente não encontrado ou inativo.");

        var filling = await repo.FindOpenFillingWithAnswersAsync(patientId, formId, ct);
        var now = time.GetUtcNow().UtcDateTime;
        if (filling is null)
        {
            filling = new AnamnesisFilling { PatientId = patientId, FormId = formId, AuthorUserId = userId, CreatedAt = now };
            repo.AddFilling(filling);
        }
        var existing = filling.Answers.FirstOrDefault(a => a.QuestionId == questionId);
        if (existing is not null) existing.Value = clean;
        else repo.AddAnswer(new AnamnesisAnswer { FillingId = filling.Id, QuestionId = questionId, Value = clean });
        // Ficha enviada pelo paciente continua marcada para revisão.
        if (filling.Status != FillingStatus.Submitted) filling.Status = FillingStatus.InProgress;
        filling.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        await activity.LogAsync(userId, "anamnesis-saved", "AnamnesisFilling", filling.Id, "Registrou uma resposta de anamnese (assistente de IA)", ct);
        return OpResult.Ok();
    }

    // ======================= Regras =======================
    internal static (OpResult Result, Dictionary<Guid, string> Cleaned) Validate(
        IEnumerable<AnamnesisQuestion> questions, IReadOnlyDictionary<Guid, List<string>> submitted, bool complete)
    {
        var result = new OpResult();
        var cleaned = new Dictionary<Guid, string>();
        foreach (var q in questions)
        {
            var raw = submitted.TryGetValue(q.Id, out var v) ? v : [];
            var (value, error) = Normalize(q, raw);
            if (error is not null) result.Add($"q_{q.Id}", $"{Short(q.Text)}: {error}");
            else if (complete && q.IsRequired && value.Length == 0) result.Add($"q_{q.Id}", $"{Short(q.Text)}: resposta obrigatória.");
            else cleaned[q.Id] = value;
        }
        return (result, cleaned);
    }

    internal static (string Value, string? Error) Normalize(AnamnesisQuestion q, IReadOnlyList<string> raw)
    {
        if (q.Type == QuestionType.Table) return NormalizeTable(q, raw);
        var values = raw.Select(v => v?.Trim() ?? "").Where(v => v.Length > 0).ToList();
        if (values.Count == 0) return ("", null);
        switch (q.Type)
        {
            case QuestionType.ShortText:
            case QuestionType.LongText:
            {
                var text = string.Join(" ", values).Replace("\r\n", "\n");
                var max = q.Type == QuestionType.ShortText ? 500 : 4000; // limite da coluna AnamnesisAnswers.Value
                return text.Length > max ? ("", $"máximo de {max} caracteres.") : (text, null);
            }
            case QuestionType.YesNo:
                return values[0] is "Sim" or "Não" ? (values[0], null) : ("", "escolha Sim ou Não.");
            case QuestionType.SingleChoice:
            {
                var opts = AnamnesisRules.SplitOptions(q.Options);
                var match = opts.FirstOrDefault(o => string.Equals(o, values[0], StringComparison.OrdinalIgnoreCase));
                return match is null ? ("", "opção inválida.") : (match, null);
            }
            case QuestionType.MultipleChoice:
            {
                var opts = AnamnesisRules.SplitOptions(q.Options);
                var picked = new List<string>();
                foreach (var v in values)
                {
                    var match = opts.FirstOrDefault(o => string.Equals(o, v, StringComparison.OrdinalIgnoreCase));
                    if (match is null) return ("", "opção inválida.");
                    if (!picked.Contains(match)) picked.Add(match);
                }
                return (AnamnesisRules.Join(picked), null);
            }
            case QuestionType.Number:
            {
                var s = values[0].Replace(',', '.');
                return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
                    ? (n.ToString(CultureInfo.InvariantCulture), null) : ("", "informe um número válido.");
            }
            case QuestionType.Scale:
                return int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var level) && level <= 10
                    ? (level.ToString(CultureInfo.InvariantCulture), null) : ("", "escolha um número de 0 a 10.");
            case QuestionType.Date:
                return DateOnly.TryParseExact(values[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    ? (d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null) : ("", "informe uma data válida.");
            default:
                return ("", "tipo de pergunta inválido.");
        }
    }

    /// <summary>As células vêm todas (inclusive as vazias), linha a linha, na ordem da tabela.</summary>
    private static (string Value, string? Error) NormalizeTable(AnamnesisQuestion q, IReadOnlyList<string> raw)
    {
        if (raw.All(string.IsNullOrWhiteSpace)) return ("", null);
        var table = AnamnesisTable.Parse(q.Options);
        if (raw.Count != table.CellCount) return ("", "preencha a tabela pela tela da ficha.");
        for (var i = 0; i < raw.Count; i++)
        {
            var cell = raw[i]?.Trim() ?? "";
            if (cell.Length > AnamnesisTable.MaxCell) return ("", $"máximo de {AnamnesisTable.MaxCell} caracteres em cada campo.");
            if (cell.Length > 0 && AnamnesisTable.IsYesNo(table.Columns[i % table.Columns.Count]) && cell is not ("Sim" or "Não"))
                return ("", "escolha Sim ou Não.");
        }
        var value = AnamnesisRules.Join(table.Pack(raw));
        return value.Length > 4000 ? ("", "textos longos demais; resuma um pouco.") : (value, null);
    }

    /// <summary>Texto legível da resposta (datas em dd/MM/yyyy; múltiplas escolhas separadas por vírgula).</summary>
    public static string Display(AnamnesisQuestion q, IReadOnlyList<string> values)
    {
        if (values.Count == 0) return "";
        return q.Type switch
        {
            QuestionType.Date when DateOnly.TryParseExact(values[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d.ToString("dd/MM/yyyy"),
            QuestionType.Number when decimal.TryParse(values[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var n) => n.ToString("0.##", new CultureInfo("pt-BR")),
            QuestionType.Table => AnamnesisTable.Parse(q.Options).Display(values),
            QuestionType.MultipleChoice => string.Join(", ", values),
            _ => values[0],
        };
    }

    private static string Short(string t) => t.Length > 60 ? t[..57] + "…" : t;

    private static void Reorder<T>(List<T> siblings, T item, int direction, Action<T, int> setOrder) where T : class
    {
        var index = siblings.IndexOf(item);
        var target = index + (direction < 0 ? -1 : 1);
        if (index < 0 || target < 0 || target >= siblings.Count) return;
        siblings.RemoveAt(index);
        siblings.Insert(target, item);
        for (var i = 0; i < siblings.Count; i++) setOrder(siblings[i], i + 1);
    }
    private async Task TouchFormAsync(Guid formId, CancellationToken ct)
    {
        var form = await repo.FindFormAsync(formId, ct);
        if (form is not null) form.UpdatedAt = time.GetUtcNow().UtcDateTime;
    }
}

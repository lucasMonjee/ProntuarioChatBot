using ProntuarioChatBot.Application.Security;

namespace ProntuarioChatBot.Application.Services;

/// <summary>
/// Link para o paciente responder a anamnese sem login. Quem tem o link só consegue enviar respostas, uma única vez:
/// nada do prontuário é mostrado. O preenchimento nasce no envio, como <see cref="FillingStatus.Submitted"/>.
/// </summary>
public sealed class AnamnesisInviteService(
    IAnamnesisInviteRepository invites, IAnamnesisRepository forms, IPatientRepository patients, IUnitOfWork uow,
    TimeProvider time, IActivityLogger activity)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>
    /// Versão do termo mostrado em <c>Views/PatientForm/_Consent.cshtml</c>. Mude sempre que o texto mudar:
    /// ela fica gravada no aceite de cada paciente.
    /// </summary>
    public const string ConsentVersion = "2026-12-b";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ======================= Equipe =======================
    public Task<List<InviteListItem>> ListAsync(Guid patientId, CancellationToken ct = default) =>
        invites.ListForPatientAsync(patientId, Now, ct);

    /// <summary>Gera o token do link. Um link anterior ainda aberto, do mesmo paciente e formulário, é cancelado.</summary>
    public async Task<OpResult<string>> CreateAsync(Guid patientId, Guid formId, Guid userId, CancellationToken ct = default)
    {
        var status = await patients.GetStatusAsync(patientId, ct);
        if (status is null) return OpResult<string>.Fail("Paciente não encontrado.", "patientId");
        if (status != PatientStatus.Active) return OpResult<string>.Fail("Este paciente está inativo.", "patientId");
        var form = await forms.GetFormAsync(formId, ct);
        if (form is null || !form.IsActive) return OpResult<string>.Fail("Selecione um formulário ativo.", "formId");
        if ((await PatientSectionsAsync(formId, ct)).Count == 0)
            return OpResult<string>.Fail("Este formulário não tem perguntas ativas.", "formId");

        var now = Now;
        foreach (var open in await invites.FindOpenAsync(patientId, formId, now, ct)) open.Revoke(now);

        var token = SecretToken.New();
        var invite = new AnamnesisInvite
        {
            PatientId = patientId, FormId = formId, CreatedByUserId = userId,
            TokenHash = SecretToken.Hash(token), CreatedAt = now, ExpiresAt = now + Lifetime,
        };
        invites.Add(invite);
        try { await uow.SaveChangesAsync(ct); }
        catch (DataConflictException)
        {
            uow.DiscardChanges();
            return OpResult<string>.Fail("O paciente acabou de usar o link anterior. Confira as respostas antes de gerar outro.");
        }
        await activity.LogAsync(userId, "anamnesis-invite-created", "AnamnesisInvite", invite.Id, "Gerou um link de anamnese para o paciente", ct);
        return OpResult<string>.Ok(token);
    }

    public async Task<OpResult> RevokeAsync(Guid inviteId, Guid userId, CancellationToken ct = default)
    {
        const string closed = "Este link já foi usado, cancelado ou venceu.";
        var invite = await invites.FindAsync(inviteId, ct);
        if (invite is null || !invite.IsUsable(Now)) return OpResult.Fail(closed);
        invite.Revoke(Now);
        try { await uow.SaveChangesAsync(ct); }
        catch (DataConflictException)
        {
            uow.DiscardChanges();
            return OpResult.Fail(closed);
        }
        await activity.LogAsync(userId, "anamnesis-invite-revoked", "AnamnesisInvite", invite.Id, "Cancelou um link de anamnese", ct);
        return OpResult.Ok();
    }

    // ======================= Paciente (sem login) =======================
    /// <summary>Formulário em branco, ou <c>null</c> se o link não vale mais. Abrir não consome o link (prévia do WhatsApp).</summary>
    public async Task<PublicFormView?> OpenAsync(string? token, CancellationToken ct = default)
    {
        var usable = await FindUsableAsync(token, ct);
        if (usable is not var (_, form)) return null;
        return new PublicFormView(form.Name, await PatientSectionsAsync(form.Id, ct));
    }

    /// <summary>Seções e perguntas ativas que o paciente responde (sem as que são só da equipe).</summary>
    private async Task<List<CategoryView>> PatientSectionsAsync(Guid formId, CancellationToken ct)
    {
        var categories = await forms.ListCategoriesWithQuestionsAsync(formId, ct);
        return AnamnesisService.BuildViews(categories.Where(c => !c.StaffOnly), new Dictionary<Guid, string>(), includeAnsweredInactive: false);
    }

    public async Task<SubmitResult> SubmitAsync(
        string? token, IReadOnlyDictionary<Guid, List<string>> submitted, bool consent, CancellationToken ct = default)
    {
        var usable = await FindUsableAsync(token, ct);
        if (usable is not var (invite, form)) return new SubmitResult(SubmitStatus.InvalidLink, new OpResult());

        var questions = (await PatientSectionsAsync(form.Id, ct)).SelectMany(c => c.Questions).Select(q => q.Question);
        var (result, cleaned) = AnamnesisService.Validate(questions, submitted, complete: true);
        if (result.Succeeded && cleaned.Values.All(v => v.Length == 0)) result.Add("", "Responda pelo menos uma pergunta.");
        if (!consent) result.Add("consent", "Para enviar, é preciso aceitar o termo de consentimento.");
        if (!result.Succeeded) return new SubmitResult(SubmitStatus.InvalidAnswers, result);

        var now = Now;
        var filling = new AnamnesisFilling
        {
            PatientId = invite.PatientId, FormId = form.Id, AuthorUserId = invite.CreatedByUserId,
            Status = FillingStatus.Submitted, CreatedAt = now, UpdatedAt = now,
        };
        forms.AddFilling(filling);
        foreach (var (questionId, value) in cleaned.Where(a => a.Value.Length > 0))
            forms.AddAnswer(new AnamnesisAnswer { FillingId = filling.Id, QuestionId = questionId, Value = value });
        invite.MarkUsed(filling.Id, ConsentVersion, now);
        try { await uow.SaveChangesAsync(ct); } // tudo ou nada: respostas e uso do link na mesma transação
        catch (DataConflictException)
        {
            uow.DiscardChanges();
            return new SubmitResult(SubmitStatus.InvalidLink, new OpResult());
        }
        await activity.LogAsync(null, "anamnesis-submitted", "AnamnesisFilling", filling.Id, "Paciente respondeu uma anamnese pelo link", ct);
        return new SubmitResult(SubmitStatus.Accepted, result);
    }

    private async Task<(AnamnesisInvite Invite, AnamnesisForm Form)?> FindUsableAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var invite = await invites.FindByHashAsync(SecretToken.Hash(token), ct);
        if (invite is null || !invite.IsUsable(Now)) return null;
        if (await patients.GetStatusAsync(invite.PatientId, ct) != PatientStatus.Active) return null;
        var form = await forms.GetFormAsync(invite.FormId, ct);
        return form is { IsActive: true } ? (invite, form) : null;
    }
}

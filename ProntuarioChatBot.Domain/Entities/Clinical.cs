namespace ProntuarioChatBot.Domain;

/// <summary>Registro da sessão: terapia, incômodo do paciente (0 a 10) antes e depois, queixas e técnica.</summary>
public sealed record SessionRecord(
    string? Therapy, int? DiscomfortBefore, int? DiscomfortAfter, string? Complaints, string? Technique);

public class Appointment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PatientId { get; set; }
    public Guid ProfessionalUserId { get; set; }

    /// <summary>Data/hora local da clínica (sem fuso), coluna "timestamp without time zone".</summary>
    public DateTime ScheduledAt { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Completed;
    public string Description { get; set; } = "";
    public string? ProfessionalNotes { get; set; }
    public string? Evolution { get; set; }

    // Registro da sessão (ficha da clínica)
    public string? Therapy { get; set; }
    public int? DiscomfortBefore { get; set; }
    public int? DiscomfortAfter { get; set; }
    public string? Complaints { get; set; }
    public string? Technique { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public void Update(Guid patientId, DateTime scheduledAt, AppointmentStatus status, string description,
        string? professionalNotes, string? evolution, SessionRecord session, DateTime now)
    {
        PatientId = patientId;
        ScheduledAt = DateTime.SpecifyKind(scheduledAt, DateTimeKind.Unspecified);
        Status = status;
        Description = description;
        ProfessionalNotes = professionalNotes;
        Evolution = evolution;
        (Therapy, DiscomfortBefore, DiscomfortAfter, Complaints, Technique) = session;
        UpdatedAt = now;
    }

    public void SetStatus(AppointmentStatus status, DateTime now)
    {
        Status = status;
        UpdatedAt = now;
    }
}

/// <summary>Atividade recente / trilha de auditoria. Descrições NÃO podem conter dados clínicos.</summary>
public class ActivityLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? UserId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public Guid? EntityId { get; set; }
    public string Description { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public enum QuestionType { ShortText = 1, LongText = 2, YesNo = 3, SingleChoice = 4, MultipleChoice = 5, Number = 6, Date = 7, Scale = 8, Table = 9 }
/// <summary><c>Submitted</c>: respondida pelo próprio paciente (link), aguardando a revisão da equipe.</summary>
public enum FillingStatus { Pending = 1, InProgress = 2, Completed = 3, Submitted = 4 }

public class AnamnesisForm
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<AnamnesisCategory> Categories { get; set; } = new();
}

/// <summary>Categoria = seção do formulário.</summary>
public class AnamnesisCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FormId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public int Order { get; set; }

    /// <summary>Seção preenchida só pela equipe: não aparece (nem é aceita) no link do paciente.</summary>
    public bool StaffOnly { get; set; }
    public List<AnamnesisQuestion> Questions { get; set; } = new();
}

public class AnamnesisQuestion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CategoryId { get; set; }
    public string Text { get; set; } = "";
    public string? HelpText { get; set; }
    public QuestionType Type { get; set; } = QuestionType.ShortText;

    /// <summary>Opções (uma por linha) para escolha única/múltipla; em tabelas, ver <see cref="AnamnesisTable"/>.</summary>
    public string? Options { get; set; }
    public bool IsRequired { get; set; }
    public bool IsActive { get; set; } = true;
    public int Order { get; set; }
}

public class AnamnesisFilling
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PatientId { get; set; }
    public Guid FormId { get; set; }
    public Guid AuthorUserId { get; set; }
    public FillingStatus Status { get; set; } = FillingStatus.Pending;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public List<AnamnesisAnswer> Answers { get; set; } = new();

    /// <summary>Atualiza o andamento: concluída, em andamento (há alguma resposta) ou pendente.</summary>
    public void UpdateProgress(bool hasAnyAnswer, bool complete, DateTime now)
    {
        Status = complete ? FillingStatus.Completed : hasAnyAnswer ? FillingStatus.InProgress : FillingStatus.Pending;
        CompletedAt = complete ? now : null;
        UpdatedAt = now;
    }
}

/// <summary>
/// Convite para o paciente responder a anamnese por um link, sem login. O link só serve para ENVIAR respostas uma vez:
/// o preenchimento (<see cref="AnamnesisFilling"/>) nasce no envio. Só o hash do token é guardado.
/// </summary>
public class AnamnesisInvite
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PatientId { get; set; }
    public Guid FormId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    /// <summary>Preenchimento gerado pelo envio.</summary>
    public Guid? FillingId { get; set; }

    /// <summary>Versão do termo de uso dos dados aceito no envio (o momento do aceite é <see cref="UsedAt"/>).</summary>
    public string? ConsentVersion { get; set; }

    public bool IsUsable(DateTime now) => UsedAt is null && RevokedAt is null && ExpiresAt > now;

    public void MarkUsed(Guid fillingId, string consentVersion, DateTime now) =>
        (FillingId, ConsentVersion, UsedAt) = (fillingId, consentVersion, now);

    public void Revoke(DateTime now) => RevokedAt = now;
}

public class AnamnesisAnswer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FillingId { get; set; }
    public Guid QuestionId { get; set; }
    public string Value { get; set; } = "";
}

public enum ChatKind { Chat = 1, Analysis = 2 }

public class AiChat
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? PatientId { get; set; }
    public string Title { get; set; } = "";
    public ChatKind Kind { get; set; } = ChatKind.Chat;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<AiChatMessage> Messages { get; set; } = new();
}

public class AiChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ChatId { get; set; }
    public MessageRole Role { get; set; }
    public string Content { get; set; } = "";

    /// <summary>JSON array de strings: fontes usadas na resposta (ficha, atendimentos, base de conhecimento, ferramentas).</summary>
    public string? SourcesJson { get; set; }

    /// <summary>Quando a mensagem pede confirmação de uma operação sensível.</summary>
    public Guid? ConfirmationId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class KnowledgeDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string? Category { get; set; }
    public string Content { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public Guid? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public void Update(string title, string? category, string content, bool isActive, DateTime now)
    {
        Title = title;
        Category = string.IsNullOrWhiteSpace(category) ? null : category.Trim();
        Content = content;
        IsActive = isActive;
        UpdatedAt = now;
    }
}

/// <summary>Configuração editável em tempo de execução. Valores secretos ficam criptografados (Data Protection).</summary>
public class AppSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public bool IsSecret { get; set; }
    public DateTime UpdatedAt { get; set; }
}

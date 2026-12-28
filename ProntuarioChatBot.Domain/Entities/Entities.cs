namespace ProntuarioChatBot.Domain;

public enum UserRole { Administrator = 1, Professional = 2, Assistant = 3 }

/// <summary>Permissões granulares. Perfis (<see cref="UserRole"/>) definem o padrão; o administrador pode ajustá-las por usuário.</summary>
[Flags]
public enum Permission
{
    None = 0,
    ViewPatients = 1 << 0,
    EditPatients = 1 << 1,
    ViewAnamnesis = 1 << 2,
    EditAnamnesis = 1 << 3,
    ConfigureForms = 1 << 4,
    ManageAppointments = 1 << 5,
    UseAI = 1 << 6,
    ManageKnowledgeBase = 1 << 7,
    // Administrativas: só o perfil Administrador as possui.
    ManageUsers = 1 << 8,
    ManageWhatsApp = 1 << 9,
    ManageSettings = 1 << 10,
}

public enum PatientStatus { Active = 1, Inactive = 2 }
public enum AppointmentStatus { Scheduled = 1, Completed = 2, Cancelled = 3 }
public enum MessageRole { User, Assistant, System, Tool }

/// <summary>Usuário interno (profissionais, funcionários e administradores).</summary>
public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? JobTitle { get; set; }
    public UserRole Role { get; set; } = UserRole.Professional;
    public Permission Permissions { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Permissão explícita para utilizar o agente via WhatsApp (14.2 passo 7).</summary>
    public bool CanUseAgent { get; set; }

    public string? PasswordHash { get; set; }

    /// <summary>Muda ao trocar senha/perfil/status: invalida as sessões abertas.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEnd { get; set; }
    public DateTime? LastLoginAt { get; set; }

    /// <summary>Quando concluiu ou pulou o tour do sistema; null = abre sozinho no painel.</summary>
    public DateTime? TourSeenAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    // ---- Regras de domínio ----
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>Permissões efetivas: o administrador tem todas; os demais nunca têm as administrativas.</summary>
    public Permission EffectivePermissions => RolePermissions.Effective(Role, Permissions);

    public bool IsLockedOut(DateTime now) => LockoutEnd > now;

    /// <summary>Conta a falha; após <see cref="MaxFailedLogins"/> bloqueia por <see cref="LockoutDuration"/>. Devolve true se bloqueou.</summary>
    public bool RegisterFailedLogin(DateTime now)
    {
        FailedLoginCount++;
        if (FailedLoginCount < MaxFailedLogins) return false;
        LockoutEnd = now + LockoutDuration;
        FailedLoginCount = 0;
        return true;
    }

    public void RegisterSuccessfulLogin(DateTime now)
    {
        FailedLoginCount = 0;
        LockoutEnd = null;
        LastLoginAt = now;
    }

    /// <summary>Invalida as sessões abertas (cookies) deste usuário.</summary>
    public void RotateSecurityStamp() => SecurityStamp = Guid.NewGuid().ToString("N");

    public void ChangePasswordHash(string hash, DateTime now)
    {
        PasswordHash = hash;
        RotateSecurityStamp();
        FailedLoginCount = 0;
        LockoutEnd = null;
        UpdatedAt = now;
    }

    public void SetActive(bool active, DateTime now)
    {
        IsActive = active;
        RotateSecurityStamp();
        UpdatedAt = now;
    }

    /// <summary>Atualiza o cadastro. Vazio em <paramref name="permissions"/> = padrão do perfil; o agente de IA segue a permissão UseAI.</summary>
    public void UpdateProfile(string name, string email, string? phone, string? jobTitle, UserRole role, bool isActive,
        Permission permissions)
    {
        Name = name;
        Email = email;
        Phone = phone;
        JobTitle = string.IsNullOrWhiteSpace(jobTitle) ? null : jobTitle.Trim();
        Role = role;
        IsActive = isActive;
        Permissions = RolePermissions.Effective(role, permissions == Permission.None ? RolePermissions.DefaultsFor(role) : permissions);
        CanUseAgent = Permissions.HasFlag(Permission.UseAI);
    }
}

public class PasswordResetToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }

    public bool IsUsable(DateTime now) => UsedAt is null && ExpiresAt > now;
    public void MarkUsed(DateTime now) => UsedAt = now;
}

/// <summary>Número de WhatsApp autorizado a acionar o agente (14.1). PhoneNumber sempre em E.164.</summary>
public class AuthorizedPhoneNumber
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string PhoneNumber { get; set; } = "";
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>True quando a mudança deve derrubar a sessão em andamento (outro número/usuário ou desativação).</summary>
    public bool ChangeRevokesSession(string newPhone, Guid newUserId, bool newActive) =>
        PhoneNumber != newPhone || UserId != newUserId || (IsActive && !newActive);

    public void Update(string phoneNumber, Guid userId, bool isActive, DateTime now)
    {
        PhoneNumber = phoneNumber;
        UserId = userId;
        IsActive = isActive;
        UpdatedAt = now;
    }

    public void SetActive(bool active, DateTime now)
    {
        IsActive = active;
        UpdatedAt = now;
    }
}

/// <summary>Contexto de conversa independente por número autorizado (14.3).</summary>
public class ConversationSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AuthorizedPhoneNumberId { get; set; }
    public Guid UserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastActivityAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? EndedAt { get; set; }
    public string? EndReason { get; set; }
    public List<ConversationMessage> Messages { get; set; } = new();

    /// <summary>Motivo para encerrar a sessão (ou null se continua válida): troca de usuário, inatividade ou tempo máximo.</summary>
    public string? ExpiryReason(Guid currentUserId, DateTime now, TimeSpan idleTimeout, TimeSpan maxLifetime)
    {
        if (UserId != currentUserId) return "user-changed";
        if (now - LastActivityAt > idleTimeout) return "idle-timeout";
        if (now - CreatedAt > maxLifetime) return "max-lifetime";
        return null;
    }

    public void End(string reason, DateTime now)
    {
        IsActive = false;
        EndedAt = now;
        EndReason = reason;
    }

    public void Touch(DateTime now) => LastActivityAt = now;
}

public class ConversationMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public ConversationSession Session { get; set; } = null!;
    public MessageRole Role { get; set; }
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>Registro de idempotência: o id da mensagem do WhatsApp só pode ser processado uma vez (14.3).</summary>
public class ProcessedWebhookMessage
{
    public string MessageId { get; set; } = "";
    public Guid AuthorizedPhoneNumberId { get; set; }
    public DateTime ProcessedAt { get; set; }
}

/// <summary>Permissão do AGENTE de IA de um usuário sobre um paciente (14.4). Negado por padrão.</summary>
public class UserPatientAccess
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid PatientId { get; set; }
    public bool CanRead { get; set; }
    public bool CanWrite { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Confirmação adicional exigida para operações sensíveis (14.4), presa a contexto (sessão WhatsApp ou chat web) + usuário.</summary>
public class PendingConfirmation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Id da sessão do WhatsApp ou do chat web (ver <see cref="Channel"/>).</summary>
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public string Operation { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>Argumentos (JSON) da operação a executar quando o usuário confirmar.</summary>
    public string Payload { get; set; } = "";
    public string Code { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? ConsumedAt { get; set; }

    /// <summary>Uso único: só vale enquanto não foi consumida nem expirou.</summary>
    public bool IsUsable(DateTime now) => ConsumedAt is null && ExpiresAt > now;
}

public class Patient
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FullName { get; set; } = "";

    /// <summary>Somente dígitos; opcional ("quando coletado").</summary>
    public string? Cpf { get; set; }
    public DateOnly? BirthDate { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public PatientStatus Status { get; set; } = PatientStatus.Active;
    public Guid? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool IsActive => Status == PatientStatus.Active;

    public void UpdateProfile(string fullName, string? cpf, string? phone, string? email, DateOnly? birthDate,
        PatientStatus status, DateTime now)
    {
        FullName = fullName;
        Cpf = cpf;
        Phone = phone;
        Email = email;
        BirthDate = birthDate;
        Status = status;
        UpdatedAt = now;
    }

    public void SetStatus(PatientStatus status, DateTime now)
    {
        Status = status;
        UpdatedAt = now;
    }
}

/// <summary>Anotação/observação de prontuário, sempre atribuída ao usuário autor.</summary>
public class RecordEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PatientId { get; set; }
    public Guid AuthorUserId { get; set; }
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

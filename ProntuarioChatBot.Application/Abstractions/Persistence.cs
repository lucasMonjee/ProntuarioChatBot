using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Application.Abstractions;

/// <summary>Violação de unicidade ou concorrência detectada pelo banco (ex.: CPF ou e-mail duplicado).</summary>
public sealed class DataConflictException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Unidade de trabalho: grava de uma vez o que os repositórios alteraram.</summary>
public interface IUnitOfWork
{
    /// <exception cref="DataConflictException">Violação de unicidade/concorrência.</exception>
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Descarta as alterações pendentes (após um conflito).</summary>
    void DiscardChanges();
}

public interface IPatientRepository
{
    Task<PagedResult<PatientListItem>> SearchAsync(PatientQuery query, CancellationToken ct);
    Task<Patient?> GetAsync(Guid id, CancellationToken ct);
    Task<Patient?> FindForUpdateAsync(Guid id, CancellationToken ct);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct);
    Task<bool> CpfInUseAsync(string cpf, Guid? exceptId, CancellationToken ct);
    Task<PatientStatus?> GetStatusAsync(Guid id, CancellationToken ct);
    Task<string?> GetNameAsync(Guid id, CancellationToken ct);
    void Add(Patient patient);

    /// <summary>Pacientes ativos (mais <paramref name="includeId"/>, mesmo inativo) para seletores.</summary>
    Task<List<(Guid Id, string Name)>> ListOptionsAsync(Guid? includeId, CancellationToken ct);
    Task<List<(Guid Id, string Name)>> ListActiveByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);

    /// <summary>Busca entre os pacientes permitidos (ferramenta do agente).</summary>
    Task<List<Patient>> SearchAmongAsync(IReadOnlyCollection<Guid> allowedIds, string? nameTerm, int take, CancellationToken ct);

    Task<PatientTimelineData> GetTimelineDataAsync(Guid patientId, CancellationToken ct);
    Task<PatientOverview?> GetOverviewAsync(Guid id, CancellationToken ct);
}

/// <summary>Concessões de acesso do AGENTE de IA a pacientes (negado por padrão).</summary>
public interface IPatientAccessRepository
{
    Task<UserPatientAccess?> FindAsync(Guid patientId, Guid userId, CancellationToken ct);
    Task<List<UserPatientAccess>> ListForPatientAsync(Guid patientId, CancellationToken ct);
    Task<bool> HasGrantAsync(Guid userId, Guid patientId, bool requireWrite, CancellationToken ct);
    Task<IReadOnlyList<Guid>> GetPatientIdsAsync(Guid userId, bool requireWrite, CancellationToken ct);
    void Add(UserPatientAccess access);
    void Remove(UserPatientAccess access);
}

public interface IRecordEntryRepository
{
    void Add(RecordEntry entry);
    Task<List<RecordEntry>> ListForPatientAsync(Guid patientId, int take, CancellationToken ct);
}

public interface IAppointmentRepository
{
    Task<PagedResult<AppointmentListItem>> SearchAsync(AppointmentQuery query, CancellationToken ct);
    Task<AppointmentDetails?> GetDetailsAsync(Guid id, CancellationToken ct);
    Task<Appointment?> FindForUpdateAsync(Guid id, CancellationToken ct);
    Task<List<Appointment>> ListForPatientAsync(Guid patientId, int take, CancellationToken ct);
    Task<(int Count, DateTime? Last)> GetSummaryAsync(Guid patientId, CancellationToken ct);
    void Add(Appointment appointment);
}

public sealed record UserSecuritySnapshot(
    string Name, string? Email, UserRole Role, Permission Permissions, bool IsActive, string SecurityStamp);

public interface IUserRepository
{
    Task<PagedResult<UserListItem>> SearchAsync(UserQuery query, CancellationToken ct);
    Task<AppUser?> GetAsync(Guid id, CancellationToken ct);
    Task<AppUser?> FindForUpdateAsync(Guid id, CancellationToken ct);
    Task<AppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken ct);
    Task<AppUser?> FindActiveByEmailAsync(string normalizedEmail, CancellationToken ct);
    Task<bool> EmailInUseAsync(string email, Guid? exceptId, CancellationToken ct);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct);
    Task<bool> HasAnotherActiveAdminAsync(Guid exceptId, CancellationToken ct);
    Task<bool> IsActiveAgentUserAsync(Guid id, CancellationToken ct);
    Task<List<AppUser>> ListAllAsync(CancellationToken ct);
    Task<List<AppUser>> ListAgentUsersAsync(CancellationToken ct);
    Task<List<(Guid Id, string Name)>> ListAgentOptionsAsync(Guid? includeId, CancellationToken ct);
    Task<UserSecuritySnapshot?> GetSecuritySnapshotAsync(Guid id, CancellationToken ct);
    void Add(AppUser user);
}

public interface IPasswordResetTokenRepository
{
    Task InvalidateOpenAsync(Guid userId, DateTime now, CancellationToken ct);
    Task<PasswordResetToken?> FindUsableAsync(string tokenHash, DateTime now, CancellationToken ct);
    void Add(PasswordResetToken token);
}

public sealed record GateEntry(Guid Id, Guid UserId, bool IsActive, bool UserActive, bool CanUseAgent);

public interface IAuthorizedPhoneRepository
{
    Task<PagedResult<PhoneListItem>> SearchAsync(PhoneQuery query, CancellationToken ct);
    Task<List<PhoneListItem>> ListAllAsync(CancellationToken ct);
    Task<PhoneListItem?> GetListItemAsync(Guid id, CancellationToken ct);
    Task<AuthorizedPhoneNumber?> GetAsync(Guid id, CancellationToken ct);
    Task<AuthorizedPhoneNumber?> FindForUpdateAsync(Guid id, CancellationToken ct);
    Task<bool> VariantInUseAsync(IReadOnlyCollection<string> variants, Guid? exceptId, CancellationToken ct);
    Task<GateEntry?> FindForGateAsync(IReadOnlyCollection<string> variants, CancellationToken ct);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
    void Add(AuthorizedPhoneNumber phone);
}

public interface IKnowledgeRepository
{
    Task<PagedResult<KnowledgeListItem>> SearchAsync(KnowledgeQuery query, CancellationToken ct);
    Task<KnowledgeDocument?> GetAsync(Guid id, CancellationToken ct);
    Task<KnowledgeDocument?> FindForUpdateAsync(Guid id, CancellationToken ct);
    Task<List<KnowledgeDocument>> ListActiveAsync(CancellationToken ct);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
    void Add(KnowledgeDocument document);
}

public sealed record FillingHeader(AnamnesisFilling Filling, string PatientName, string FormName, string AuthorName);

public interface IAnamnesisRepository
{
    // Formulários
    Task<IReadOnlyList<FormListItem>> ListFormSummariesAsync(CancellationToken ct);
    Task<List<AnamnesisForm>> ListActiveFormsAsync(CancellationToken ct);
    Task<AnamnesisForm?> GetFormTreeAsync(Guid id, bool onlyActiveQuestions, CancellationToken ct);
    Task<AnamnesisForm?> GetFormAsync(Guid id, CancellationToken ct);
    Task<AnamnesisForm?> FindFormAsync(Guid id, CancellationToken ct);
    Task<bool> FormExistsAsync(Guid id, CancellationToken ct);
    Task<bool> FormNameInUseAsync(string name, Guid? exceptId, CancellationToken ct);
    Task<bool> AnyFormAsync(CancellationToken ct);
    void AddForm(AnamnesisForm form);
    void RemoveForm(AnamnesisForm form);

    /// <summary>Há preenchimento ou link (mesmo vencido) desta ficha?</summary>
    Task<bool> FormInUseAsync(Guid formId, CancellationToken ct);

    // Categorias
    Task<int> NextCategoryOrderAsync(Guid formId, CancellationToken ct);
    Task<AnamnesisCategory?> GetCategoryAsync(Guid id, CancellationToken ct);
    Task<AnamnesisCategory?> FindCategoryAsync(Guid id, CancellationToken ct);
    Task<AnamnesisCategory?> FindCategoryWithQuestionsAsync(Guid id, CancellationToken ct);
    Task<List<AnamnesisCategory>> ListCategoriesOrderedAsync(Guid formId, CancellationToken ct);
    Task<List<AnamnesisCategory>> ListCategoriesWithQuestionsAsync(Guid formId, CancellationToken ct);
    Task<Guid?> GetCategoryFormIdAsync(Guid categoryId, CancellationToken ct);
    void AddCategory(AnamnesisCategory category);
    void RemoveCategory(AnamnesisCategory category);

    // Perguntas
    Task<int> NextQuestionOrderAsync(Guid categoryId, CancellationToken ct);
    Task<AnamnesisQuestion?> GetQuestionAsync(Guid id, CancellationToken ct);
    Task<AnamnesisQuestion?> FindQuestionAsync(Guid id, CancellationToken ct);
    Task<List<AnamnesisQuestion>> ListQuestionsOrderedAsync(Guid categoryId, CancellationToken ct);
    Task<List<AnamnesisQuestion>> ListActiveQuestionsOfFormAsync(Guid formId, CancellationToken ct);
    Task<bool> AnyAnswerForQuestionsAsync(IReadOnlyCollection<Guid> questionIds, CancellationToken ct);
    void AddQuestion(AnamnesisQuestion question);
    void RemoveQuestion(AnamnesisQuestion question);

    // Preenchimentos
    Task<PagedResult<FillingListItem>> SearchFillingsAsync(FillingQuery query, CancellationToken ct);
    Task<FillingHeader?> GetFillingHeaderAsync(Guid id, CancellationToken ct);
    Task<Dictionary<Guid, string>> GetAnswersAsync(Guid fillingId, CancellationToken ct);
    Task<AnamnesisFilling?> FindFillingWithAnswersAsync(Guid id, CancellationToken ct);
    Task<AnamnesisFilling?> FindOpenFillingWithAnswersAsync(Guid patientId, Guid formId, CancellationToken ct);
    Task<AnamnesisFilling?> GetLatestFillingWithAnswersAsync(Guid patientId, CancellationToken ct);
    Task<FillingStatus?> GetLatestFillingStatusAsync(Guid patientId, CancellationToken ct);
    void AddFilling(AnamnesisFilling filling);
    void AddAnswer(AnamnesisAnswer answer);
}

public interface IAnamnesisInviteRepository
{
    /// <summary>Convite pelo hash do token, rastreado para alteração (usado, cancelado ou vencido também são devolvidos).</summary>
    Task<AnamnesisInvite?> FindByHashAsync(string tokenHash, CancellationToken ct);
    Task<AnamnesisInvite?> FindAsync(Guid id, CancellationToken ct);
    Task<List<AnamnesisInvite>> FindOpenAsync(Guid patientId, Guid formId, DateTime now, CancellationToken ct);
    Task<List<InviteListItem>> ListForPatientAsync(Guid patientId, DateTime now, CancellationToken ct);
    Task<PatientSubmission?> GetSubmissionAsync(Guid fillingId, CancellationToken ct);
    void Add(AnamnesisInvite invite);
}

public interface IChatRepository
{
    Task<IReadOnlyList<ChatListItem>> ListAsync(Guid userId, Guid? patientId, ChatKind? kind, int take, CancellationToken ct);
    Task<AiChat?> GetOwnedAsync(Guid chatId, Guid userId, CancellationToken ct);
    Task<AiChat?> FindOwnedAsync(Guid chatId, Guid userId, CancellationToken ct);
    Task<bool> IsOwnedAsync(Guid chatId, Guid userId, CancellationToken ct);
    Task<List<AiChatMessage>> ListMessagesAsync(Guid chatId, CancellationToken ct);

    /// <summary>Mensagens recentes (sem as de confirmação), da mais antiga para a mais nova.</summary>
    Task<List<AiChatMessage>> ListRecentMessagesAsync(Guid chatId, int take, CancellationToken ct);
    Task<bool> DeleteOwnedAsync(Guid chatId, Guid userId, CancellationToken ct);
    void Add(AiChat chat);
    void AddMessage(AiChatMessage message);
    void AddMessages(IEnumerable<AiChatMessage> messages);
}

public interface IConfirmationRepository
{
    Task<HashSet<Guid>> GetOpenIdsAsync(Guid sessionId, Guid userId, DateTime now, CancellationToken ct);

    /// <summary>Consome as confirmações abertas da sessão (a nova invalida as anteriores).</summary>
    Task ConsumeOpenAsync(Guid sessionId, DateTime now, CancellationToken ct);
    Task<PendingConfirmation?> FindUsableByIdAsync(Guid sessionId, Guid userId, Guid id, DateTime now, CancellationToken ct);
    Task<PendingConfirmation?> FindUsableByCodeAsync(Guid sessionId, Guid userId, string code, DateTime now, CancellationToken ct);

    /// <summary>Consumo atômico e de uso único: true só para quem consumiu de fato.</summary>
    Task<bool> TryConsumeAsync(Guid id, DateTime now, CancellationToken ct);
    Task<bool> CancelAsync(Guid sessionId, Guid userId, Guid id, DateTime now, CancellationToken ct);
    Task DeleteForSessionAsync(Guid sessionId, Guid userId, CancellationToken ct);
    void Add(PendingConfirmation confirmation);
}

public interface IConversationRepository
{
    Task<ConversationSession?> FindActiveByPhoneAsync(Guid phoneId, CancellationToken ct);
    Task<bool> IsOwnedActiveAsync(Guid sessionId, Guid userId, CancellationToken ct);

    /// <summary>Grava a nova sessão ativa; se outra requisição criou a do mesmo número primeiro, devolve a existente.</summary>
    Task<ConversationSession> AddActiveSessionAsync(ConversationSession session, CancellationToken ct);
    void AddMessage(ConversationMessage message);

    /// <summary>Últimas mensagens da sessão do usuário, da mais nova para a mais antiga.</summary>
    Task<List<ConversationMessage>> GetLatestMessagesAsync(Guid sessionId, Guid userId, int limit, CancellationToken ct);
    Task<int> EndActiveAsync(Guid phoneId, string reason, DateTime now, CancellationToken ct);

    /// <summary>Idempotência: false se a mensagem já foi processada; qualquer outra falha de banco é propagada.</summary>
    Task<bool> TryRegisterProcessedAsync(string messageId, Guid phoneId, DateTime now, CancellationToken ct);

    // Manutenção
    Task ExpireStaleAsync(DateTime idleCutoff, DateTime lifetimeCutoff, DateTime now, CancellationToken ct);
    Task DeleteEndedBeforeAsync(DateTime cutoff, CancellationToken ct);
    Task DeleteProcessedBeforeAsync(DateTime cutoff, CancellationToken ct);
}

public interface IActivityLogRepository
{
    void Add(ActivityLog log);
}

public interface IDashboardRepository
{
    Task<DashboardData> GetAsync(DateTime now, DateTime since, DateTime monthStartLocal, CancellationToken ct);
    Task<SystemCounts> GetSystemCountsAsync(CancellationToken ct);
}

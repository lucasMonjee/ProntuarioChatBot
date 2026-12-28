using System.ComponentModel.DataAnnotations;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;

namespace ProntuarioChatBot.Application.Dtos;

public sealed class PatientInput
{
    [Required(ErrorMessage = "Informe o nome completo."), StringLength(200, MinimumLength = 3, ErrorMessage = "O nome deve ter entre 3 e 200 caracteres.")]
    [Display(Name = "Nome completo")]
    public string? FullName { get; set; }

    [Display(Name = "CPF")] public string? Cpf { get; set; }
    [Display(Name = "Data de nascimento")] public DateOnly? BirthDate { get; set; }
    [Display(Name = "Telefone")] public string? Phone { get; set; }
    [EmailAddress(ErrorMessage = "E-mail inválido."), StringLength(320)] [Display(Name = "E-mail")] public string? Email { get; set; }
    [Display(Name = "Situação")] public PatientStatus Status { get; set; } = PatientStatus.Active;

    public static PatientInput From(Patient p) => new()
    {
        FullName = p.FullName, Cpf = p.Cpf is null ? null : Fmt.Cpf(p.Cpf), BirthDate = p.BirthDate,
        Phone = p.Phone, Email = p.Email, Status = p.Status,
    };
}

public sealed class PatientQuery : PageQuery
{
    public PatientStatus? Status { get; set; }
}

public sealed record PatientListItem(
    Guid Id, string FullName, string? Cpf, string? Phone, string? Email, DateTime CreatedAt, PatientStatus Status);

public sealed record HistoryItem(string Kind, DateTime When, string Title, string? Detail, Guid? EntityId, string? Status = null);

public sealed record AgentAccessRow(Guid UserId, string UserName, UserRole Role, bool CanRead, bool CanWrite);

public sealed record TimelineAppointment(
    Guid Id, DateTime ScheduledAt, string Description, string? Evolution, AppointmentStatus Status, string Professional);

public sealed record TimelineFilling(Guid Id, DateTime CreatedAt, string FormName, FillingStatus Status);

public sealed record TimelineNote(Guid Id, DateTime CreatedAt, string Content, string Author);

/// <summary>Dados brutos da linha do tempo do paciente (o serviço monta e ordena os itens).</summary>
public sealed record PatientTimelineData(
    Patient? Patient, IReadOnlyList<TimelineAppointment> Appointments, IReadOnlyList<TimelineFilling> Fillings,
    IReadOnlyList<TimelineNote> Notes);

public sealed record AppointmentSummary(Guid Id, DateTime ScheduledAt, string Description, AppointmentStatus Status);

public sealed record AnamnesisSummary(Guid Id, string FormName, FillingStatus Status, DateTime UpdatedAt);

/// <summary>Resumo do paciente para a tela de detalhes.</summary>
public sealed record PatientOverview(
    Patient Patient, int AppointmentCount, int AnamnesisCount,
    IReadOnlyList<AppointmentSummary> RecentAppointments, AnamnesisSummary? LatestAnamnesis);

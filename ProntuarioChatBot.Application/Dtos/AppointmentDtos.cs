using System.ComponentModel.DataAnnotations;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;

namespace ProntuarioChatBot.Application.Dtos;

public sealed class AppointmentInput
{
    [Required(ErrorMessage = "Selecione o paciente.")]
    [Display(Name = "Paciente")]
    public Guid? PatientId { get; set; }

    [Required(ErrorMessage = "Informe a data e a hora do atendimento.")]
    [Display(Name = "Data e hora")]
    public DateTime? ScheduledAt { get; set; }

    [Display(Name = "Situação")] public AppointmentStatus Status { get; set; } = AppointmentStatus.Scheduled;

    [Required(ErrorMessage = "Descreva o atendimento."), StringLength(500, ErrorMessage = "Máximo de 500 caracteres.")]
    [Display(Name = "Descrição")]
    public string? Description { get; set; }

    [StringLength(10000, ErrorMessage = "Máximo de 10.000 caracteres.")]
    [Display(Name = "Observações do profissional")]
    public string? ProfessionalNotes { get; set; }

    [StringLength(10000, ErrorMessage = "Máximo de 10.000 caracteres.")]
    [Display(Name = "Evolução do paciente")]
    public string? Evolution { get; set; }

    public static AppointmentInput From(Appointment a) => new()
    {
        PatientId = a.PatientId, ScheduledAt = a.ScheduledAt, Status = a.Status, Description = a.Description,
        ProfessionalNotes = a.ProfessionalNotes, Evolution = a.Evolution,
    };
}

public sealed class AppointmentQuery : PageQuery
{
    public Guid? PatientId { get; set; }
    public AppointmentStatus? Status { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}

public sealed record AppointmentListItem(
    Guid Id, Guid PatientId, string PatientName, string ProfessionalName, DateTime ScheduledAt,
    string Description, AppointmentStatus Status);

public sealed record AppointmentDetails(
    Appointment Appointment, string PatientName, string ProfessionalName);

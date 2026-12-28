using System.ComponentModel.DataAnnotations;
using ProntuarioChatBot.Application.Common;

namespace ProntuarioChatBot.Application.Dtos;

public sealed class PhoneInput
{
    [Required(ErrorMessage = "Informe o número do WhatsApp.")]
    [Display(Name = "Número do WhatsApp")]
    public string? PhoneNumber { get; set; }

    [Required(ErrorMessage = "Selecione o usuário responsável.")]
    [Display(Name = "Usuário")]
    public Guid? UserId { get; set; }

    [Display(Name = "Número ativo")] public bool IsActive { get; set; } = true;
}

public sealed class PhoneQuery : PageQuery
{
    public bool? Active { get; set; }
}

public sealed record PhoneListItem(
    Guid Id, string PhoneNumber, Guid UserId, string UserName, bool IsActive, DateTime CreatedAt, DateTime UpdatedAt);

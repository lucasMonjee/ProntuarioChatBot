using System.ComponentModel.DataAnnotations;
using ProntuarioChatBot.Application.Common;

namespace ProntuarioChatBot.Application.Dtos;

public static class KnowledgeLimits
{
    public const int MaxContent = 50_000;
    public const int MaxFileBytes = 1_000_000;
}

public sealed class KnowledgeInput
{
    [Required(ErrorMessage = "Informe o título."), StringLength(200, ErrorMessage = "Máximo de 200 caracteres.")]
    [Display(Name = "Título")]
    public string? Title { get; set; }

    [StringLength(80, ErrorMessage = "Máximo de 80 caracteres.")]
    [Display(Name = "Categoria")]
    public string? Category { get; set; }

    [StringLength(KnowledgeLimits.MaxContent, ErrorMessage = "Conteúdo grande demais (máximo de 50.000 caracteres).")]
    [Display(Name = "Conteúdo")]
    public string? Content { get; set; }

    [Display(Name = "Disponível para o assistente")] public bool IsActive { get; set; } = true;
}

public sealed class KnowledgeQuery : PageQuery
{
    public bool? Active { get; set; }
}

public sealed record KnowledgeListItem(Guid Id, string Title, string? Category, int Length, bool IsActive, DateTime UpdatedAt);

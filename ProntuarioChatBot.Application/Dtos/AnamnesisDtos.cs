using System.ComponentModel.DataAnnotations;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;

namespace ProntuarioChatBot.Application.Dtos;

public sealed class FormInput
{
    [Required(ErrorMessage = "Informe o nome do formulário."), StringLength(150, ErrorMessage = "Máximo de 150 caracteres.")]
    [Display(Name = "Nome do formulário")]
    public string? Name { get; set; }

    [StringLength(500, ErrorMessage = "Máximo de 500 caracteres.")]
    [Display(Name = "Descrição")]
    public string? Description { get; set; }

    [Display(Name = "Formulário ativo")] public bool IsActive { get; set; } = true;

    public static FormInput From(AnamnesisForm f) => new() { Name = f.Name, Description = f.Description, IsActive = f.IsActive };
}

public sealed class CategoryInput
{
    [Required(ErrorMessage = "Informe o nome da categoria."), StringLength(120, ErrorMessage = "Máximo de 120 caracteres.")]
    [Display(Name = "Nome da categoria")]
    public string? Name { get; set; }

    [StringLength(300, ErrorMessage = "Máximo de 300 caracteres.")]
    [Display(Name = "Descrição")]
    public string? Description { get; set; }

    [Display(Name = "Só a equipe preenche")] public bool StaffOnly { get; set; }

    public static CategoryInput From(AnamnesisCategory c) => new() { Name = c.Name, Description = c.Description, StaffOnly = c.StaffOnly };
}

public sealed class QuestionInput
{
    [Required(ErrorMessage = "Informe o texto da pergunta."), StringLength(500, ErrorMessage = "Máximo de 500 caracteres.")]
    [Display(Name = "Pergunta")]
    public string? Text { get; set; }

    [StringLength(300, ErrorMessage = "Máximo de 300 caracteres.")]
    [Display(Name = "Texto de apoio")]
    public string? HelpText { get; set; }

    [Display(Name = "Tipo de resposta")] public QuestionType Type { get; set; } = QuestionType.ShortText;

    [StringLength(2000, ErrorMessage = "Máximo de 2.000 caracteres.")]
    [Display(Name = "Opções (uma por linha)")]
    public string? Options { get; set; }

    [Display(Name = "Resposta obrigatória")] public bool IsRequired { get; set; }
    [Display(Name = "Pergunta ativa")] public bool IsActive { get; set; } = true;

    public static QuestionInput From(AnamnesisQuestion q) => new()
    {
        Text = q.Text, HelpText = q.HelpText, Type = q.Type, Options = q.Options, IsRequired = q.IsRequired, IsActive = q.IsActive,
    };
}

public sealed class FillingQuery : PageQuery
{
    public Guid? PatientId { get; set; }
    public Guid? FormId { get; set; }
    public FillingStatus? Status { get; set; }
}

public sealed record FormListItem(
    Guid Id, string Name, string? Description, bool IsActive, int Categories, int Questions, int Fillings, DateTime UpdatedAt);

public sealed record FillingListItem(
    Guid Id, Guid PatientId, string PatientName, Guid FormId, string FormName, FillingStatus Status,
    string AuthorName, DateTime UpdatedAt, int Answers);

public sealed record QuestionView(AnamnesisQuestion Question, IReadOnlyList<string> Values)
{
    public bool Answered => Values.Count > 0;
    public IReadOnlyList<string> OptionList => AnamnesisRules.SplitOptions(Question.Options);
}

public sealed record CategoryView(AnamnesisCategory Category, IReadOnlyList<QuestionView> Questions);

public sealed record FillingView(
    AnamnesisFilling Filling, string PatientName, string FormName, string AuthorName, IReadOnlyList<CategoryView> Categories,
    PatientSubmission? Submission = null);

/// <summary>Envio feito pelo paciente por link: quando, e a versão do termo aceita.</summary>
public sealed record PatientSubmission(DateTime SubmittedAt, string ConsentVersion);

public enum InviteState { Open, Used, Revoked, Expired }

public sealed record InviteListItem(
    Guid Id, string FormName, string CreatedByName, DateTime CreatedAt, DateTime ExpiresAt, InviteState State, Guid? FillingId);

/// <summary>O que o paciente vê ao abrir o link: só o formulário em branco, sem nenhum dado do prontuário.</summary>
public sealed record PublicFormView(string FormName, IReadOnlyList<CategoryView> Categories);

public enum SubmitStatus { Accepted, InvalidLink, InvalidAnswers }

public sealed record SubmitResult(SubmitStatus Status, OpResult Errors);

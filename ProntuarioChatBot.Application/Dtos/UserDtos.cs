using System.ComponentModel.DataAnnotations;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Security;

namespace ProntuarioChatBot.Application.Dtos;

public sealed class UserInput
{
    [Required(ErrorMessage = "Informe o nome completo."), StringLength(200, MinimumLength = 3, ErrorMessage = "O nome deve ter entre 3 e 200 caracteres.")]
    [Display(Name = "Nome completo")]
    public string? Name { get; set; }

    [Required(ErrorMessage = "Informe o e-mail."), EmailAddress(ErrorMessage = "E-mail inválido.")]
    [Display(Name = "E-mail")]
    public string? Email { get; set; }

    [Display(Name = "Telefone")] public string? Phone { get; set; }
    [StringLength(120)] [Display(Name = "Cargo ou função")] public string? JobTitle { get; set; }
    [Display(Name = "Perfil de acesso")] public UserRole Role { get; set; } = UserRole.Professional;

    [DataType(DataType.Password)] [Display(Name = "Senha")] public string? Password { get; set; }

    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "As senhas não conferem.")]
    [Display(Name = "Confirmar senha")]
    public string? ConfirmPassword { get; set; }

    [Display(Name = "Conta ativa")] public bool IsActive { get; set; } = true;

    /// <summary>Nomes das permissões marcadas. Vazio = padrão do perfil.</summary>
    public List<string> PermissionNames { get; set; } = new();

    public static UserInput From(AppUser u) => new()
    {
        Name = u.Name, Email = u.Email, Phone = u.Phone, JobTitle = u.JobTitle, Role = u.Role, IsActive = u.IsActive,
        PermissionNames = Enum.GetValues<Permission>()
            .Where(p => p != Permission.None && RolePermissions.Effective(u.Role, u.Permissions).HasFlag(p))
            .Select(p => p.ToString()).ToList(),
    };
}

public sealed class UserQuery : PageQuery
{
    public UserRole? Role { get; set; }
    public bool? Active { get; set; }
}

public sealed record UserListItem(
    Guid Id, string Name, string? Email, string? Phone, UserRole Role, string? JobTitle, DateTime CreatedAt, bool IsActive);

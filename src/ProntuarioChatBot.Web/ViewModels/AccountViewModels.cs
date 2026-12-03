using System.ComponentModel.DataAnnotations;

namespace ProntuarioChatBot.Web.ViewModels;

public sealed class LoginViewModel
{
    [Required(ErrorMessage = "Informe o e-mail."), EmailAddress(ErrorMessage = "E-mail inválido.")]
    [Display(Name = "E-mail")]
    public string? Email { get; set; }

    [Required(ErrorMessage = "Informe a senha."), DataType(DataType.Password)]
    [Display(Name = "Senha")]
    public string? Password { get; set; }

    public string? ReturnUrl { get; set; }
}

public sealed class ForgotPasswordViewModel
{
    [Required(ErrorMessage = "Informe o e-mail."), EmailAddress(ErrorMessage = "E-mail inválido.")]
    [Display(Name = "E-mail")]
    public string? Email { get; set; }

    public bool Sent { get; set; }
}

public sealed class ResetPasswordViewModel
{
    [Required] public string? Token { get; set; }

    [Required(ErrorMessage = "Informe a nova senha."), DataType(DataType.Password)]
    [Display(Name = "Nova senha")]
    public string? Password { get; set; }

    [Required(ErrorMessage = "Confirme a nova senha."), DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "As senhas não conferem.")]
    [Display(Name = "Confirmar senha")]
    public string? ConfirmPassword { get; set; }
}

public sealed class ErrorViewModel
{
    public string Title { get; set; } = "Algo deu errado";
    public string Message { get; set; } = "Não foi possível concluir a operação. Tente novamente.";
    public string? RequestId { get; set; }
}

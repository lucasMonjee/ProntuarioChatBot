using Microsoft.AspNetCore.Mvc.ModelBinding;
using ProntuarioChatBot.Application.Common;

namespace ProntuarioChatBot.Web.Common;

public static class ModelStateExtensions
{
    /// <summary>Copia os erros de um resultado de negócio para o ModelState (com prefixo opcional do formulário).</summary>
    public static void AddErrors(this ModelStateDictionary modelState, OpResult result, string? prefix = null)
    {
        foreach (var (key, messages) in result.Errors)
            foreach (var m in messages)
                modelState.AddModelError(string.IsNullOrEmpty(prefix) || key.Length == 0 ? key : $"{prefix}.{key}", m);
    }
}

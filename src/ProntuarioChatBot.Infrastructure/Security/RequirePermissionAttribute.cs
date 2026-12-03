using Microsoft.AspNetCore.Authorization;

namespace ProntuarioChatBot.Infrastructure.Security;

/// <summary>[RequirePermission(Permission.X)] — exige a permissão no usuário logado (política "perm:X").</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(Permission permission) : AuthorizeAttribute(PolicyName(permission))
{
    public static string PolicyName(Permission permission) => $"perm:{permission}";
}

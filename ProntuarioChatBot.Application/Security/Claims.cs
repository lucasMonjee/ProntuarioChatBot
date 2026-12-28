using System.Security.Claims;

namespace ProntuarioChatBot.Application.Security;

public static class AppPrincipalExtensions
{
    public const string PermissionClaim = "perm";
    public const string StampClaim = "stamp";

    public static Guid GetUserId(this ClaimsPrincipal p) =>
        Guid.TryParse(p.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : Guid.Empty;

    public static bool HasPermission(this ClaimsPrincipal p, Permission permission) =>
        p.HasClaim(PermissionClaim, permission.ToString());

    public static bool IsAdministrator(this ClaimsPrincipal p) => p.IsInRole(nameof(UserRole.Administrator));

    public static string DisplayName(this ClaimsPrincipal p) => p.FindFirst(ClaimTypes.Name)?.Value ?? "Usuário";
}

public static class AppClaims
{
    /// <summary>Esquema de autenticação por cookie usado pelas telas e pela API (mesmo valor de CookieAuthenticationDefaults).</summary>
    public const string Scheme = "Cookies";

    public static ClaimsPrincipal Create(Guid id, string name, string? email, UserRole role, Permission stored, string stamp)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, id.ToString()),
            new(ClaimTypes.Name, name),
            new(ClaimTypes.Role, role.ToString()),
            new(AppPrincipalExtensions.StampClaim, stamp),
        };
        if (!string.IsNullOrEmpty(email)) claims.Add(new Claim(ClaimTypes.Email, email));

        var effective = RolePermissions.Effective(role, stored);
        foreach (var p in Enum.GetValues<Permission>().Where(p => p != Permission.None && effective.HasFlag(p)))
            claims.Add(new Claim(AppPrincipalExtensions.PermissionClaim, p.ToString()));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme, ClaimTypes.Name, ClaimTypes.Role));
    }
}

namespace ProntuarioChatBot.Domain;

public static class RolePermissions
{
    /// <summary>Permissões administrativas: nunca concedidas a perfis que não sejam Administrador.</summary>
    public const Permission AdministrativeMask =
        Permission.ManageUsers | Permission.ManageWhatsApp | Permission.ManageSettings;

    public static readonly Permission All = Enum.GetValues<Permission>().Aggregate(Permission.None, (a, p) => a | p);

    public static Permission DefaultsFor(UserRole role) => role switch
    {
        UserRole.Administrator => All,
        UserRole.Professional => Permission.ViewPatients | Permission.EditPatients | Permission.ViewAnamnesis |
                                 Permission.EditAnamnesis | Permission.ConfigureForms | Permission.ManageAppointments |
                                 Permission.UseAI | Permission.ManageKnowledgeBase,
        _ => Permission.ViewPatients | Permission.EditPatients | Permission.ViewAnamnesis |
             Permission.ManageAppointments,
    };

    /// <summary>Permissões efetivas: o administrador tem todas; os demais nunca têm as administrativas.</summary>
    public static Permission Effective(UserRole role, Permission stored) =>
        role == UserRole.Administrator ? All : stored & ~AdministrativeMask;

    /// <summary>Converte nomes marcados em flags; vazio = padrão do perfil. Administrativas só valem para Administrador.</summary>
    public static Permission Parse(IEnumerable<string>? names, UserRole role)
    {
        var selected = Permission.None;
        foreach (var n in names ?? [])
            if (Enum.TryParse<Permission>(n, ignoreCase: true, out var p) && Enum.IsDefined(p) && p != Permission.None)
                selected |= p;
        if (selected == Permission.None) selected = DefaultsFor(role);
        return Effective(role, selected);
    }

    public static IReadOnlyDictionary<Permission, string> Labels { get; } = new Dictionary<Permission, string>
    {
        [Permission.ViewPatients] = "Visualizar pacientes",
        [Permission.EditPatients] = "Cadastrar e editar pacientes",
        [Permission.ViewAnamnesis] = "Consultar anamneses",
        [Permission.EditAnamnesis] = "Preencher anamneses",
        [Permission.ConfigureForms] = "Configurar formulários de anamnese",
        [Permission.ManageAppointments] = "Gerenciar atendimentos",
        [Permission.UseAI] = "Usar o assistente de IA",
        [Permission.ManageKnowledgeBase] = "Gerenciar base de conhecimento",
        [Permission.ManageUsers] = "Gerenciar usuários e permissões",
        [Permission.ManageWhatsApp] = "Administrar integração WhatsApp",
        [Permission.ManageSettings] = "Alterar configurações da plataforma",
    };

    public static string RoleLabel(UserRole role) => role switch
    {
        UserRole.Administrator => "Administrador",
        UserRole.Professional => "Profissional",
        _ => "Assistente",
    };
}

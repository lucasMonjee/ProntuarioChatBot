using Microsoft.Extensions.DependencyInjection;
using ProntuarioChatBot.Application.Agent;
using ProntuarioChatBot.Application.Agent.Tools;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Application.Sessions;
using ProntuarioChatBot.Application.Webhook;

namespace ProntuarioChatBot.Application;

public static class DependencyInjection
{
    /// <summary>Casos de uso, agente de IA e regras de acesso. Não depende de banco nem de HTTP: só das portas.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<IActivityLogger, ActivityLogger>();
        services.AddScoped<AuthService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<PatientService>();
        services.AddScoped<UserService>();
        services.AddScoped<AppointmentService>();
        services.AddScoped<AnamnesisService>();
        services.AddScoped<AnamnesisInviteService>();
        services.AddScoped<WhatsAppService>();
        services.AddScoped<KnowledgeService>();
        services.AddScoped<AiChatService>();
        services.AddScoped<DataSeeder>();

        // WhatsApp / controle de acesso
        services.AddSingleton<IMessageRateLimiter, SlidingWindowRateLimiter>();
        services.AddScoped<IncomingMessageGate>();
        services.AddScoped<IncomingMessageHandler>();
        services.AddScoped<ConversationSessionService>();
        services.AddScoped<SessionMaintenance>();
        services.AddScoped<IPatientAccessGuard, PatientAccessGuard>();
        services.AddScoped<SensitiveOperationConfirmationService>();

        // Agente de IA: o ToolExecutor aplica autorização e confirmação em código, nunca o modelo.
        services.AddScoped<ToolExecutor>();
        services.AddScoped<AgentRunner>();
        services.AddScoped<IAgentTool, SearchPatientsTool>();
        services.AddScoped<IAgentTool, GetPatientTool>();
        services.AddScoped<IAgentTool, GetPatientRecordsTool>();
        services.AddScoped<IAgentTool, AddRecordEntryTool>();
        services.AddScoped<IAgentTool, GetPatientAppointmentsTool>();
        services.AddScoped<IAgentTool, GetPatientAnamnesisTool>();
        services.AddScoped<IAgentTool, SaveAnamnesisAnswerTool>();
        services.AddScoped<IAgentTool, SearchKnowledgeBaseTool>();
        services.AddScoped<IAgentProcessor, OllamaAgentProcessor>();
        return services;
    }
}

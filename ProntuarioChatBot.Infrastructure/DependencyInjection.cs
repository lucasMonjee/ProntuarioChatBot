using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Configuration;
using ProntuarioChatBot.Application.Security;
using ProntuarioChatBot.Infrastructure.Agent;
using ProntuarioChatBot.Infrastructure.Persistence;
using ProntuarioChatBot.Infrastructure.Persistence.Repositories;
using ProntuarioChatBot.Infrastructure.Security;
using ProntuarioChatBot.Infrastructure.Services;

namespace ProntuarioChatBot.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Implementações das portas da Application: banco (EF/PostgreSQL), repositórios, Ollama, Evolution, SMTP e configurações.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<WebhookOptions>(config.GetSection("Webhook"));
        services.Configure<ConversationSessionOptions>(config.GetSection("Session"));
        services.Configure<SeedOptions>(config.GetSection("Seed"));
        services.Configure<OllamaOptions>(config.GetSection("Ollama"));
        services.Configure<EvolutionOptions>(config.GetSection("Evolution"));

        // Dados e proteção de dados (chaves persistidas no banco: segredos e cookies sobrevivem a reinícios).
        // PostgreSQL é o padrão; Database:Provider=Sqlite serve só para ver o sistema localmente (ver Startup).
        services.AddDbContext<AppDbContext>(o =>
        {
            var connection = config.GetConnectionString("Default");
            if (string.Equals(config["Database:Provider"], "Sqlite", StringComparison.OrdinalIgnoreCase)) o.UseSqlite(connection);
            else o.UseNpgsql(connection);
        });
        services.AddMemoryCache();
        services.AddDataProtection().SetApplicationName("ProntuarioChatBot").PersistKeysToDbContext<AppDbContext>();

        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<IPatientRepository, PatientRepository>();
        services.AddScoped<IPatientAccessRepository, PatientAccessRepository>();
        services.AddScoped<IRecordEntryRepository, RecordEntryRepository>();
        services.AddScoped<IAppointmentRepository, AppointmentRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();
        services.AddScoped<IAnamnesisInviteRepository, AnamnesisInviteRepository>();
        services.AddScoped<IAuthorizedPhoneRepository, AuthorizedPhoneRepository>();
        services.AddScoped<IKnowledgeRepository, KnowledgeRepository>();
        services.AddScoped<IAnamnesisRepository, AnamnesisRepository>();
        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddScoped<IConfirmationRepository, ConfirmationRepository>();
        services.AddScoped<IConversationRepository, ConversationRepository>();
        services.AddScoped<IActivityLogRepository, ActivityLogRepository>();
        services.AddScoped<IDashboardRepository, DashboardRepository>();

        services.AddSingleton<SettingsService>();
        services.AddSingleton<IRuntimeSettings>(sp => sp.GetRequiredService<SettingsService>());
        services.AddSingleton<ISettingsAdmin>(sp => sp.GetRequiredService<SettingsService>());
        services.AddSingleton<Application.Abstractions.IPasswordHasher, IdentityPasswordHasher>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();

        // Ollama e Evolution: endereços, modelo e chaves vêm das Configurações, em tempo de execução.
        services.AddHttpClient<IOllamaClient, OllamaClient>(http => http.Timeout = Timeout.InfiniteTimeSpan);
        services.AddHttpClient<IWhatsAppSender, EvolutionWhatsAppSender>(http => http.Timeout = Timeout.InfiniteTimeSpan);
        return services;
    }

    /// <summary>Autenticação por cookie (sessão de 30 min deslizantes, revalidada a cada requisição) e política por permissão.</summary>
    public static IServiceCollection AddAppSecurity(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        services.AddScoped<AppCookieEvents>();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "prontuario.auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromMinutes(config.GetValue("Auth:SessionMinutes", 30));
            o.SlidingExpiration = true;
            o.LoginPath = "/Account/Login";
            o.AccessDeniedPath = "/Account/AccessDenied";
            o.EventsType = typeof(AppCookieEvents);
        });
        services.AddAntiforgery(o =>
        {
            o.Cookie.Name = "prontuario.csrf";
            o.Cookie.SecurePolicy = env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.HeaderName = "RequestVerificationToken";
        });
        services.AddAuthorization(o =>
        {
            o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            foreach (var p in Enum.GetValues<Permission>().Where(p => p != Permission.None))
                o.AddPolicy(RequirePermissionAttribute.PolicyName(p), b => b.RequireClaim(AppPrincipalExtensions.PermissionClaim, p.ToString()));
        });
        return services;
    }
}

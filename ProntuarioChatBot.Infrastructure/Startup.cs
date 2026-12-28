using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Services;
using ProntuarioChatBot.Infrastructure.Persistence;

namespace ProntuarioChatBot.Infrastructure;

public static class Startup
{
    /// <summary>Com <c>Database:MigrateOnStartup=true</c> aplica as migrações e o seed; depois lê o fuso horário configurado.</summary>
    public static async Task InitializeAsync(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            using var scope = app.Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
            if (database.IsSqlite())
            {
                if (!app.Environment.IsDevelopment())
                    throw new InvalidOperationException("Database:Provider=Sqlite só é permitido em Development; use PostgreSQL.");
                await database.EnsureCreatedAsync(); // as migrações são específicas do PostgreSQL
            }
            else
            {
                await database.MigrateAsync();
            }
            await scope.ServiceProvider.GetRequiredService<DataSeeder>().SeedAsync(CancellationToken.None);
        }

        try
        {
            AppTime.Configure((await app.Services.GetRequiredService<IRuntimeSettings>().GetPlatformAsync()).TimeZone);
        }
        catch (Exception ex) // banco ainda sem esquema (primeira subida): usa o fuso padrão
        {
            app.Logger.LogWarning(ex, "Não foi possível ler o fuso horário configurado; usando o padrão.");
        }
    }

    /// <summary>Cabeçalhos de segurança; páginas HTML e JSON (com dados de pacientes) nunca ficam em cache.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Content-Security-Policy"] =
            "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'; form-action 'self'";
        ctx.Response.OnStarting(() =>
        {
            if (ctx.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true ||
                ctx.Response.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true)
                h.CacheControl = "no-store";
            return Task.CompletedTask;
        });
        await next();
    });
}

using Microsoft.AspNetCore.Mvc;
using ProntuarioChatBot.Api.Admin;
using ProntuarioChatBot.Api.Hosting;
using ProntuarioChatBot.Api.Webhook;
using ProntuarioChatBot.Application;
using ProntuarioChatBot.Application.Configuration;
using ProntuarioChatBot.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 10 * 1024 * 1024);

// Camadas: Application (casos de uso) + Infrastructure (banco, Ollama, Evolution, SMTP) + segurança (cookie/permissões).
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddAppSecurity(builder.Configuration, builder.Environment);
builder.Services.Configure<WebhookOptions>(builder.Configuration.GetSection("Webhook"));
builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection("Admin"));

builder.Services.AddSingleton<WebhookAuthenticator>();
builder.Services.AddHostedService<SessionMaintenanceService>();

System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.InvariantCulture;
builder.Services.AddControllersWithViews(o =>
{
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    o.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
}).AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

var app = builder.Build();

await app.InitializeAsync();

// Atrás do proxy (Caddy): respeita X-Forwarded-Proto/For para que o esquema seja https.
var forwarded = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
        | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
};
forwarded.KnownIPNetworks.Clear();
forwarded.KnownProxies.Clear(); // a porta 8080 só é alcançável pela rede interna do Docker
app.UseForwardedHeaders(forwarded);

if (!app.Environment.IsDevelopment()) app.UseHsts();

app.UseSecurityHeaders();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapEvolutionWebhook();
app.MapAdminEndpoints();
app.MapControllers();

app.Run();

namespace ProntuarioChatBot.Api
{
    /// <summary>Marcador do assembly (usado pelos testes de integração).</summary>
    public sealed class ApiMarker;
}

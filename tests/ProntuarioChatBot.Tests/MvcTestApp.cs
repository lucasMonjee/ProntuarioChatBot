using System.Net.Http.Json;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ProntuarioChatBot.Tests;

public sealed class CapturingEmailSender : IEmailSender
{
    public List<(string To, string Subject, string Body)> Sent { get; } = new();
    public Task<bool> SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        Sent.Add((to, subject, htmlBody));
        return Task.FromResult(true);
    }
}

/// <summary>
/// Host de teste com e-mail, agente e Ollama simulados (base do Web e da Api). O banco padrão é SQLite em memória;
/// subclasses trocam o provedor sobrescrevendo <see cref="UseDatabase"/> e <see cref="PrepareDatabase"/>.
/// </summary>
public abstract class AppFactory<TEntry> : WebApplicationFactory<TEntry> where TEntry : class
{
    public const string Password = "Senha1234";
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    public CapturingEmailSender Emails { get; } = new();
    public RecordingAgent Agent { get; } = new();
    public FakeOllama Ollama { get; } = new();

    /// <summary>Provedor do <see cref="AppDbContext"/> nos testes.</summary>
    protected virtual void UseDatabase(DbContextOptionsBuilder options)
    {
        if (_conn.State != System.Data.ConnectionState.Open) _conn.Open();
        options.UseSqlite(_conn);
    }

    /// <summary>Cria o esquema depois que o host sobe. SQLite: EnsureCreated (sem migrações).</summary>
    protected virtual void PrepareDatabase(IServiceProvider services) =>
        services.GetRequiredService<AppDbContext>().Database.EnsureCreated();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Webhook:Secret"] = "test-webhook-secret",
            ["Admin:ApiKey"] = "test-admin-key",
        }));
        builder.ConfigureServices(services =>
        {
            // EF Core 9+: a configuração do provedor (UseNpgsql) fica em IDbContextOptionsConfiguration; remover as duas.
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(UseDatabase);
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<IAgentProcessor>();
            services.AddSingleton<IAgentProcessor>(Agent);
            services.RemoveAll<IOllamaClient>();
            services.AddSingleton<IOllamaClient>(Ollama);
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        PrepareDatabase(scope.ServiceProvider);
        return host;
    }

    public T Run<T>(Func<AppDbContext, IServiceProvider, T> action)
    {
        using var scope = Services.CreateScope(); // Services sobe o host: o esquema já foi criado em CreateHost
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return action(db, scope.ServiceProvider);
    }

    /// <summary>Versão assíncrona de <see cref="Run{T}"/>: o escopo (e o DbContext) só é descartado depois do await.</summary>
    public async Task<T> RunAsync<T>(Func<AppDbContext, IServiceProvider, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await action(db, scope.ServiceProvider);
    }

    public AppUser CreateUser(UserRole role = UserRole.Administrator, string? email = null, bool active = true,
        Permission? permissions = null, string password = Password, string name = "Usuária Teste")
    {
        return Run((db, sp) =>
        {
            var user = new AppUser
            {
                Name = name,
                Email = email ?? $"{Guid.NewGuid():N}@example.test",
                Role = role,
                Permissions = permissions ?? RolePermissions.DefaultsFor(role),
                IsActive = active,
                CanUseAgent = role != UserRole.Assistant,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            };
            user.PasswordHash = sp.GetRequiredService<ProntuarioChatBot.Application.Abstractions.IPasswordHasher>().Hash(user, password);
            db.Users.Add(user);
            db.SaveChanges();
            return user;
        });
    }

    public HttpClient NewClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>Cliente já autenticado como um usuário novo do perfil informado.</summary>
    public async Task<(HttpClient Client, AppUser User)> LoginAsync(
        UserRole role = UserRole.Administrator, Permission? permissions = null)
    {
        var user = CreateUser(role, permissions: permissions);
        var client = NewClient();
        await SignInAsync(client, user.Email!, Password);
        return (client, user);
    }

    /// <summary>Cada host autentica pelo seu caminho: formulário (Web) ou JSON (Api).</summary>
    protected abstract Task SignInAsync(HttpClient client, string email, string password);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _conn.Dispose();
    }
}

/// <summary>Aplicação MVC (ProntuarioChatBot.Web).</summary>
public sealed class MvcFactory : AppFactory<ProntuarioChatBot.Web.WebMarker>
{
    protected override async Task SignInAsync(HttpClient client, string email, string password)
    {
        var response = await client.LoginAsync(email, password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
}

/// <summary>Host REST + webhook + admin (ProntuarioChatBot.Api).</summary>
public sealed class ApiFactory : AppFactory<ProntuarioChatBot.Api.ApiMarker>
{
    public const string WebhookSecret = "test-webhook-secret";
    public const string AdminKey = "test-admin-key";

    protected override async Task SignInAsync(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public void InScope(Action<AppDbContext> action) => Run((db, _) => { action(db); return 0; });

    public AuthorizedPhoneNumber Authorize(string phone = Harness.ProfessionalPhone)
    {
        AuthorizedPhoneNumber? entity = null;
        InScope(db =>
        {
            var user = new AppUser { Name = "Dra.", CanUseAgent = true, CreatedAt = DateTime.UtcNow };
            entity = new AuthorizedPhoneNumber
                { PhoneNumber = phone, User = user, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            db.AuthorizedPhoneNumbers.Add(entity);
            db.SaveChanges();
        });
        return entity!;
    }
}

public static partial class HttpExtensions
{
    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    public static async Task<string> GetHtmlAsync(this HttpClient client, string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"GET {url} => {(int)response.StatusCode} (esperado {(int)expected}). {Trim(html)}");
        return html;
    }

    public static async Task<string> TokenAsync(this HttpClient client, string pageUrl = "/Account/Login")
    {
        var html = await client.GetStringAsync(pageUrl);
        var match = TokenRegex().Match(html);
        Assert.True(match.Success, $"Token antifalsificação não encontrado em {pageUrl}.");
        return System.Net.WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    public static async Task<HttpResponseMessage> PostFormAsync(
        this HttpClient client, string url, IEnumerable<KeyValuePair<string, string>> data, string? tokenPage = "/")
    {
        var fields = data.ToList();
        if (tokenPage is not null) fields.Add(new("__RequestVerificationToken", await client.TokenAsync(tokenPage)));
        return await client.PostAsync(url, new FormUrlEncodedContent(fields));
    }

    public static Task<HttpResponseMessage> PostFormAsync(
        this HttpClient client, string url, object data, string? tokenPage = "/") =>
        client.PostFormAsync(url,
            data.GetType().GetProperties().Where(p => p.GetValue(data) is not null)
                .Select(p => new KeyValuePair<string, string>(p.Name, Convert.ToString(p.GetValue(data), System.Globalization.CultureInfo.InvariantCulture)!)),
            tokenPage);

    public static async Task<HttpResponseMessage> PostJsonAsync(
        this HttpClient client, string url, object body, string tokenPage)
    {
        var token = await client.TokenAsync(tokenPage);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = System.Net.Http.Json.JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", token);
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> LoginAsync(this HttpClient client, string email, string password) =>
        await client.PostFormAsync("/Account/Login", new { Email = email, Password = password }, "/Account/Login");

    private static string Trim(string html) => html.Length > 300 ? html[..300] : html;
}

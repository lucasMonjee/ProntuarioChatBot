using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace ProntuarioChatBot.Tests;

/// <summary>WhatsApp autorizados, base de conhecimento e configurações (15.8, 15.9).</summary>
public class AdminModulesMvcTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public AdminModulesMvcTests(MvcFactory f) => _f = f;

    [Theory]
    [InlineData("/WhatsApp")]
    [InlineData("/Settings")]
    [InlineData("/Settings/Ollama")]
    [InlineData("/Users")]
    public async Task Non_admin_is_denied_on_administrative_pages(string url)
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional, RolePermissions.All);
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Professional_can_manage_the_knowledge_base_but_not_whatsapp()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        await client.GetHtmlAsync("/Knowledge");
        Assert.Contains("/Account/AccessDenied", (await client.GetAsync("/WhatsApp")).Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Admin_authorizes_edits_deactivates_and_removes_a_whatsapp_number()
    {
        var (client, _) = await _f.LoginAsync();
        var user = _f.CreateUser(UserRole.Professional, name: "Dra. WhatsApp");

        var create = await client.PostFormAsync("/WhatsApp/Create",
            new { PhoneNumber = "(11) 98888-7777", UserId = user.Id, IsActive = "true" }, "/WhatsApp/Create");
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var phone = _f.Run((db, _) => db.AuthorizedPhoneNumbers.Single(a => a.UserId == user.Id));
        Assert.Equal("+5511988887777", phone.PhoneNumber);
        Assert.Contains("Dra. WhatsApp", await client.GetHtmlAsync("/WhatsApp"));

        var duplicate = await client.PostFormAsync("/WhatsApp/Create",
            new { PhoneNumber = "+55 11 98888-7777", UserId = user.Id, IsActive = "true" }, "/WhatsApp/Create");
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Contains("já está cadastrado", await duplicate.Content.ReadAsStringAsync());

        var invalid = await client.PostFormAsync("/WhatsApp/Create", new { PhoneNumber = "123", UserId = user.Id }, "/WhatsApp/Create");
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);

        var off = await client.PostFormAsync($"/WhatsApp/SetActive/{phone.Id}", new { active = "false" }, "/WhatsApp");
        Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        Assert.False(_f.Run((db, _) => db.AuthorizedPhoneNumbers.Single(a => a.Id == phone.Id).IsActive));

        var del = await client.PostFormAsync($"/WhatsApp/Delete/{phone.Id}", new { }, "/WhatsApp");
        Assert.Equal(HttpStatusCode.Redirect, del.StatusCode);
        Assert.Empty(_f.Run((db, _) => db.AuthorizedPhoneNumbers.Where(a => a.Id == phone.Id).ToList()));
    }

    [Fact]
    public async Task Knowledge_documents_are_created_listed_and_deactivated()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        var title = $"Protocolo {Guid.NewGuid():N}";

        var create = await client.PostFormAsync("/Knowledge/Create",
            new { Title = title, Category = "Protocolos", Content = "Passo a passo do acolhimento inicial.", IsActive = "true" }, "/Knowledge/Create");
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var doc = _f.Run((db, _) => db.KnowledgeDocuments.Single(d => d.Title == title));
        Assert.Contains(title, await client.GetHtmlAsync($"/Knowledge?search={title}"));

        var empty = await client.PostFormAsync("/Knowledge/Create", new { Title = "Sem texto" }, "/Knowledge/Create");
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Contains("Informe o conteúdo", await empty.Content.ReadAsStringAsync());

        await client.PostFormAsync($"/Knowledge/SetActive/{doc.Id}", new { active = "false" }, "/Knowledge");
        Assert.False(_f.Run((db, _) => db.KnowledgeDocuments.Single(d => d.Id == doc.Id).IsActive));
    }

    [Fact]
    public async Task Settings_pages_render_for_admin_and_secrets_are_never_echoed()
    {
        var (client, _) = await _f.LoginAsync();
        foreach (var url in new[] { "/Settings", "/Settings/Professional", "/Settings/Platform", "/Settings/Ollama", "/Settings/Evolution", "/Settings/Smtp" })
            await client.GetHtmlAsync(url);

        var secret = "chave-super-secreta-123";
        var save = await client.PostFormAsync("/Settings/Evolution", new
        {
            BaseUrl = "http://evolution.local:8080", InstanceName = "clinica", ApiKey = secret, TimeoutSeconds = 30,
        }, "/Settings/Evolution");
        Assert.Equal(HttpStatusCode.Redirect, save.StatusCode);

        var page = await client.GetHtmlAsync("/Settings/Evolution");
        Assert.DoesNotContain(secret, page);
        Assert.Contains("Uma chave já está definida", page);
        Assert.DoesNotContain(secret, await client.GetHtmlAsync("/Settings"));

        var stored = _f.Run((db, _) => db.AppSettings.Single(s => s.Key == "Evolution.ApiKey"));
        Assert.StartsWith("enc:v1:", stored.Value);
        Assert.DoesNotContain(secret, stored.Value);

        var effective = await _f.Services.GetRequiredService<IRuntimeSettings>().GetEvolutionAsync();
        Assert.Equal(secret, effective.ApiKey);
        Assert.Equal("clinica", effective.InstanceName);

        // Em branco mantém a chave.
        await client.PostFormAsync("/Settings/Evolution", new { BaseUrl = "http://evolution.local:8080", InstanceName = "clinica2", ApiKey = "", TimeoutSeconds = 30 }, "/Settings/Evolution");
        var kept = await _f.Services.GetRequiredService<IRuntimeSettings>().GetEvolutionAsync();
        Assert.Equal(secret, kept.ApiKey);
        Assert.Equal("clinica2", kept.InstanceName);
    }

    [Fact]
    public async Task Invalid_settings_are_rejected_without_saving()
    {
        var (client, _) = await _f.LoginAsync();
        var response = await client.PostFormAsync("/Settings/Ollama", new
        {
            Enabled = "true", BaseUrl = "ftp://nada", Model = "", Temperature = 9, TimeoutSeconds = 1, MaxToolIterations = 50,
            HistoryMessages = 20, SystemPrompt = "x", ErrorReply = "Erro",
        }, "/Settings/Ollama");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("http:// ou https://", html);
        Assert.Contains("Informe o modelo.", html);
        Assert.DoesNotContain(_f.Run((db, _) => db.AppSettings.Where(s => s.Key.StartsWith("Ollama.")).ToList()), s => s.Key == "Ollama.BaseUrl" && s.Value == "ftp://nada");

        var zone = await client.PostFormAsync("/Settings/Platform", new { ClinicName = "Clínica X", TimeZone = "Marte/Olympus" }, "/Settings/Platform");
        Assert.Equal(HttpStatusCode.OK, zone.StatusCode);
        Assert.Contains("Fuso horário desconhecido", await zone.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ollama_settings_save_and_test_connection_reports_failure_cleanly()
    {
        var (client, _) = await _f.LoginAsync();
        var form = new
        {
            Enabled = "true", BaseUrl = "http://127.0.0.1:1", Model = "llama3.1", Temperature = "0.3", TimeoutSeconds = 30,
            MaxToolIterations = 4, HistoryMessages = 10, SystemPrompt = "Seja objetivo.", ErrorReply = "Falha temporária.",
        };

        var save = await client.PostFormAsync("/Settings/Ollama", form, "/Settings/Ollama");
        Assert.True(save.StatusCode == HttpStatusCode.Redirect, await save.Content.ReadAsStringAsync());
        var o = await _f.Services.GetRequiredService<IRuntimeSettings>().GetOllamaAsync();
        Assert.Equal("llama3.1", o.Model);
        Assert.Equal(4, o.MaxToolIterations);

        _f.Ollama.ModelsUnavailable = true;
        var failed = await client.PostFormAsync("/Settings/OllamaTest", form, "/Settings/Ollama");
        Assert.Equal(HttpStatusCode.OK, failed.StatusCode);
        Assert.Contains("Não foi possível conectar", await failed.Content.ReadAsStringAsync());

        _f.Ollama.ModelsUnavailable = false;
        _f.Ollama.Models.AddRange(["llama3.1", "qwen2.5"]);
        var ok = await client.PostFormAsync("/Settings/OllamaTest", form, "/Settings/Ollama");
        var html = await ok.Content.ReadAsStringAsync();
        Assert.Contains("2 modelo(s) disponível(is)", html);
        Assert.Contains("<option value=\"qwen2.5\">", html);
        Assert.Equal("http://127.0.0.1:1", _f.Ollama.LastBaseUrl); // testa o endereço digitado, mesmo sem salvar
    }
}
